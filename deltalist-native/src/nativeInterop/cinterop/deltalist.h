/*
 * deltalist.h - the deltalist desktop C ABI (Qt on Linux, WinUI on Windows, macOS dev host).
 *
 * This header is the single definition of the ABI. The Kotlin/Native implementation lives in
 * deltalist-native and exports every function below with @CName.
 *
 * Rules:
 *  - One UI thread. Every dl_ function is called on it; every callback is made on it.
 *    Debug builds of the Kotlin binary abort with the function name on a call from another thread.
 *  - A function that returns a handle (dl_*_collect, dl_*_acquire, ...) transfers ownership. Release it
 *    exactly once with the matching dl_*_release. A second release is a no-op (logged in debug builds).
 *  - Releasing a subscription-like handle (dl_view, dl_sview) stops its callbacks before the call returns.
 *  - `void* ctx` is never dereferenced or freed by Kotlin. Keep it valid until the subscription is released.
 *  - No Kotlin exception crosses the boundary.
 *  - Values returned from Kotlin are owned by the caller; values passed in are borrowed for the call.
 *
 * Struct returns: Kotlin/Native exports a function that returns a Kotlin CValue as a Kotlin object reference,
 * not as a C struct, so no exported function returns dl_value by value. Every function that produces a dl_value
 * is exported as `<name>_into(..., dl_value* out)`, and the by-value `<name>` below is a static inline wrapper over
 * it. Callers see the by-value signature; the exported symbol is the _into one.
 */
#ifndef DELTALIST_H
#define DELTALIST_H

#include <stdbool.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/* ------------------------------------------------------------------------------------------------
 * Runtime
 * ---------------------------------------------------------------------------------------------- */

/* Queues run(arg) on the UI thread. Called from any thread. */
typedef void (*dl_post_fn)(void (*run)(void* arg), void* arg);

/* Records the calling thread as the UI thread and installs `post`. Call once, first. `reserved` must be NULL. */
void dl_runtime_init(dl_post_fn post, void* reserved);

/* ------------------------------------------------------------------------------------------------
 * Handles, values and errors
 * ---------------------------------------------------------------------------------------------- */

typedef struct dl_handle_s dl_handle;   /* a Kotlin object kept alive by the host (e.g. a list item) */
typedef struct dl_error_s dl_error;

typedef enum { DL_NULL, DL_BOOL, DL_INT, DL_DOUBLE, DL_STRING, DL_BYTES, DL_HANDLE } dl_kind;

typedef struct {
    dl_kind kind;
    union {
        bool b;
        int64_t i;
        double d;
        struct { const uint8_t* ptr; int64_t len; } bytes;  /* DL_STRING: UTF-8, not terminated */
        dl_handle* h;
    };
} dl_value;

/* Frees owned bytes, releases an owned handle, then sets the kind to DL_NULL. NULL and DL_NULL are no-ops. */
void dl_value_free(dl_value*);

/* Releases a handle. NULL and an already released handle are no-ops. */
void dl_handle_release(dl_handle*);

/* Values of dl_error_kind(). */
typedef enum {
    DL_ERROR_NONE = 0,              /* not an error */
    DL_ERROR_EXCEPTION = 1,         /* a Kotlin exception; the message is its description */
    DL_ERROR_INVALID_ARGUMENT = 2,  /* a released or foreign handle, or an index out of range */
    DL_ERROR_CANCELLED = 3,         /* the operation was cancelled */
    DL_ERROR_UNSUPPORTED = 4        /* the operation is not available on this source */
} dl_error_code;

/* Valid until dl_error_release. UTF-8, NUL terminated. */
const char* dl_error_message(dl_error*);
/* One of dl_error_code. */
int32_t     dl_error_kind(dl_error*);
void        dl_error_release(dl_error*);

/* ------------------------------------------------------------------------------------------------
 * Lists
 * ---------------------------------------------------------------------------------------------- */

typedef struct dl_list_s dl_list;     /* a source; not collected until dl_list_collect */
typedef struct dl_view_s dl_view;     /* one collection of a source */
typedef struct dl_lease_s dl_lease;

typedef struct {
    void (*begin)(void* ctx);                                   /* a delta starts */
    void (*reload)(void* ctx, int64_t count);
    void (*insert)(void* ctx, int64_t index, int64_t count);
    void (*remove)(void* ctx, int64_t index, int64_t count);
    void (*move)(void* ctx, int64_t from, int64_t to);          /* single item */
    void (*update)(void* ctx, int64_t index, int64_t count);
    void (*end)(void* ctx);                                     /* the delta is complete */
    void (*failed)(void* ctx, dl_error* error);                 /* source failed; owned by callee */
} dl_list_callbacks;

/* Starts collecting on the UI dispatcher. The first delivery is always a reload. */
dl_view*  dl_list_collect(dl_list*, const dl_list_callbacks*, void* ctx);
/* Cancels collection and releases every lease the view still tracks. */
void      dl_view_release(dl_view*);
void      dl_list_release(dl_list*);

typedef enum { DL_SLOT_LOADED, DL_SLOT_NOT_LOADED } dl_slot;

int64_t    dl_view_count(dl_view*);
dl_slot    dl_view_slot(dl_view*, int64_t index);        /* softGet; never pins or requests */
int32_t    dl_view_kind(dl_view*, int64_t index);        /* -1 when not loaded */
/* Stable nominal key: DL_INT or DL_STRING. Owned by the caller; free with dl_value_free.
 * Kotlin/Native cannot export a function that returns a struct by value (see "Struct returns" above), so the
 * exported symbol is dl_view_key_into and dl_view_key is a header-only wrapper over it. */
void       dl_view_key_into(dl_view*, int64_t index, dl_value* out);
static inline dl_value dl_view_key(dl_view* view, int64_t index) {
    dl_value out;
    dl_view_key_into(view, index, &out);
    return out;
}
dl_lease*  dl_view_acquire(dl_view*, int64_t index);     /* pins; NULL when not loaded */
dl_handle* dl_lease_item(dl_lease*);                     /* borrowed; valid while the lease is held */
void       dl_lease_release(dl_lease*);
void       dl_view_request(dl_view*, int64_t index);     /* SoftValue.NotLoaded.request() */
void       dl_view_visible_range(dl_view*, int64_t first, int64_t last);

/* ------------------------------------------------------------------------------------------------
 * Sectioned lists
 * ---------------------------------------------------------------------------------------------- */

typedef struct dl_slist_s dl_slist;   /* a sectioned source; not collected until dl_sectioned_collect */
typedef struct dl_sview_s dl_sview;   /* one collection of a sectioned source */

/* Values of the `op` argument of dl_sectioned_callbacks.items, with the meaning of its `a` and `b`. */
typedef enum {
    DL_ITEMS_INSERT = 0,   /* a = index, b = count */
    DL_ITEMS_REMOVE = 1,   /* a = index, b = count */
    DL_ITEMS_MOVE = 2,     /* a = from, b = to: a single item; remove at `from`, then insert at `to` */
    DL_ITEMS_UPDATE = 3    /* a = index, b = count */
} dl_items_op;

/*
 * Running coordinates, as for dl_list_callbacks. Between `begin` and `end` every index is relative to what the host
 * has applied so far:
 *  - sections_inserted / sections_removed / section_moved / section_updated: section indexes in the list of
 *    sections after the previous callback. A multi-section move is delivered as single moves.
 *  - items: `section` is the section's index in the list of sections as the host has it at that moment (a delta
 *    changes either the sections or the items of one section, never both, so it is the section's index in the
 *    current snapshot); a and b are item indexes in that section's list after the previous `items` callback.
 *    A multi-item move is delivered as single moves.
 * The host reads counts, kinds and keys of running positions right after a callback. Outside a delta, indexes are in
 * the current snapshot.
 *
 * A section shows its contiguous loaded prefix: dl_sview_item_count is the length of the run of loaded items from
 * position 0 (see SoftList), and `items` indexes are positions in it. Unloaded positions after the prefix are not
 * visible to the host; to page a section in, call dl_sview_request_item at index dl_sview_item_count.
 *
 * Delivery: the first delivery, a reload, a change that does not fit the previous emission (invalid history), and
 * a Sections change after which a surviving section would show a different number of rows, all arrive as `reload`.
 * An item change that cannot be described to the host in terms of its visible rows (for example, paging that
 * extends the loaded prefix) arrives as `section_updated(section)`: the host re-reads that section's header and all
 * of its rows. `section_updated` is also how a section's header update arrives.
 */
typedef struct {
    void (*begin)(void* ctx);                                   /* a delta starts */
    void (*reload)(void* ctx);                                  /* everything changed; re-read all sections */
    void (*sections_inserted)(void* ctx, int64_t index, int64_t count);
    void (*sections_removed)(void* ctx, int64_t index, int64_t count);
    void (*section_moved)(void* ctx, int64_t from, int64_t to); /* single section */
    void (*section_updated)(void* ctx, int64_t index);          /* header changed, or the section's rows must be re-read */
    void (*items)(void* ctx, int64_t section, int32_t op, int64_t a, int64_t b); /* op: dl_items_op */
    void (*end)(void* ctx);                                     /* the delta is complete */
    void (*failed)(void* ctx, dl_error* error);                 /* source failed; owned by callee */
} dl_sectioned_callbacks;

/* Starts collecting on the UI dispatcher. The first delivery is always a reload. */
dl_sview*  dl_sectioned_collect(dl_slist*, const dl_sectioned_callbacks*, void* ctx);
/* Cancels collection (stopping callbacks before returning) and releases every lease the view still tracks. */
void       dl_sview_release(dl_sview*);
void       dl_slist_release(dl_slist*);

int64_t    dl_sview_section_count(dl_sview*);
/* SectionedStableIds.sectionKey: DL_INT. A section keeps its key through moves and updates; after a reload it keeps
 * it when an equal header was present before. Same shape as dl_view_key: exported _into function plus inline wrapper. */
void       dl_sview_section_key_into(dl_sview*, int64_t section, dl_value* out);
static inline dl_value dl_sview_section_key(dl_sview* view, int64_t section) {
    dl_value out;
    dl_sview_section_key_into(view, section, &out);
    return out;
}
int32_t    dl_sview_header_kind(dl_sview*, int64_t section);   /* -1 when out of range */
/* The length of the section's contiguous loaded prefix: the rows the host shows. 0 when out of range. */
int64_t    dl_sview_item_count(dl_sview*, int64_t section);
dl_slot    dl_sview_item_slot(dl_sview*, int64_t section, int64_t index);   /* LOADED inside the prefix, else NOT_LOADED */
int32_t    dl_sview_item_kind(dl_sview*, int64_t section, int64_t index);   /* -1 when not loaded */
/* SectionedStableIds.itemId: DL_INT, DL_NULL when not loaded or out of range. Follows an item through item moves and
 * is new for an inserted item and, after a reload, for every item. */
void       dl_sview_item_key_into(dl_sview*, int64_t section, int64_t index, dl_value* out);
static inline dl_value dl_sview_item_key(dl_sview* view, int64_t section, int64_t index) {
    dl_value out;
    dl_sview_item_key_into(view, section, index, &out);
    return out;
}

/* Leases and requests, as for the flat list (read the item with dl_lease_item, release with dl_lease_release). */
dl_lease*  dl_sview_acquire_header(dl_sview*, int64_t section);                 /* the item is the header value; NULL when out of range */
dl_lease*  dl_sview_acquire_item(dl_sview*, int64_t section, int64_t index);    /* pins; NULL when not loaded */
void       dl_sview_request_item(dl_sview*, int64_t section, int64_t index);    /* requests an unloaded position (the next page) */
/* There is no sectioned visible-range function: the host shows only each section's loaded prefix, so it has no
 * unloaded rows on screen to report; it calls dl_sview_request_item(section, dl_sview_item_count(section)) when the
 * section's end is on screen. */

#ifdef __cplusplus
}
#endif

#endif /* DELTALIST_H */
