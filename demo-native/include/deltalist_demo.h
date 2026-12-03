/*
 * deltalist_demo.h - the demo and scriptable-test lists of libdeltalist_demo.
 *
 * SHARED BY THE QT AND WINUI ADAPTERS. Both adapters' test suites and demo apps use this one Kotlin/Native shared
 * library (deltalist-core + deltalist-native + demo-core, module :demo-native) through the C ABI only; nothing here is
 * specific to a UI toolkit. The library also exports every function of deltalist.h (dl_runtime_init, dl_list_collect,
 * ...), so a host links just this library.
 *
 * Rules (the same as deltalist.h):
 *  - Call dl_runtime_init first. Every function below is called on the UI thread; deltas reach a collection on a later
 *    turn of the host's loop (the host pumps its queue), never inside the call that caused them.
 *  - Every returned dl_list* / dl_slist* is owned by the caller (dl_list_release / dl_slist_release). Every returned
 *    dltest_ctl* is owned by the caller (dltest_ctl_release); releasing it does not release the list.
 *  - dltest_ functions that change a list return 0 when the change was applied and published as ONE delta
 *    (begin ... end), or -1 for an invalid argument or controller (nothing changed). Items are identified by their
 *    int64 (or string) key; every item also has a version, 0 at creation, that dltest_flat_update bumps, so an updated
 *    item is a different value with the same key.
 *  - Keys cross as DL_INT (int64 keys) or DL_STRING (string keys). Kind is 0 for every row except the empty-state row (1).
 *  - Section keys and item keys of a sectioned list are SectionedStableIds ids (see dl_sview_section_key), not the
 *    int64 keys given to the dltest_ functions.
 */
#ifndef DELTALIST_DEMO_H
#define DELTALIST_DEMO_H

#include <stdint.h>
#include "deltalist.h"

#ifdef __cplusplus
extern "C" {
#endif

/* A controller of a scripted list. Opaque; release with dltest_ctl_release. */
typedef struct dltest_ctl_s dltest_ctl;

/* ------------------------------------------------------------------------------------------------
 * Demo lists (the demo app). One shared session: the flat and empty-row lists show the same items.
 * ---------------------------------------------------------------------------------------------- */

/* Forgets the session: later demo_ calls start from fresh view models. Lists already handed out keep their old model. */
void demo_reset(void);

/* ListViewModel.items: key = the item's id (DL_STRING), kind 0. */
dl_list*  demo_flat_list(void);
/* ListViewModel.itemsWithEmptyState: items are kind 0, the empty-state row (shown after demo_flat_clear) is kind 1, key "empty-row". */
dl_list*  demo_empty_row_list(void);
/* PaginatedListViewModel.paginatedNumbers: 2000 soft slots, loaded on request; key = the number (DL_INT), kind 0. */
dl_list*  demo_paginated_list(void);
/* SectionedListViewModel.sections: header kind 0, item kind 0. */
dl_slist* demo_sectioned_list(void);

void demo_flat_add(void);                       /* appends one item */
void demo_flat_remove(int64_t index);           /* removes the item at index (ignored when out of range) */
void demo_flat_insert_before(int64_t index);
void demo_flat_insert_after(int64_t index);
void demo_flat_batch_add(void);                 /* appends 5 items in one delta */
void demo_flat_clear(void);                     /* removes every item (the empty-row list shows its empty row) */

void demo_paginated_toggle_divisor(int64_t divisor);  /* adds/removes "hide multiples of divisor" */

void demo_sectioned_add_section(void);
void demo_sectioned_remove_section(int64_t index);
void demo_sectioned_add_item(int64_t section);
void demo_sectioned_remove_item(int64_t section, int64_t index);
void demo_sectioned_move_section(int64_t from, int64_t to);
void demo_sectioned_clear(void);                /* reloads with no sections */

/* ------------------------------------------------------------------------------------------------
 * Item reads: what an item handle (dl_lease_item, or the handle a row factory is given) refers to. The handle is
 * borrowed. These show how an app exports its own reads (Kotlin: itemOrNull); nothing is added to deltalist.h.
 *
 * Titles are copied into the caller's buffer. The return value is the title's UTF-8 length without the NUL, or -1 when
 * the handle is NULL, released or not an item of an accepted type. When capacity > length the title and a NUL are
 * written; otherwise only a NUL (when capacity > 0), never a truncated title. Call with (item, NULL, 0) for the length.
 * ---------------------------------------------------------------------------------------------- */

/* A demo item: the Item title; "Number n" for a paginated number; empty (0) for the empty-state row. */
int64_t demo_item_title(dl_handle* item, char* buffer, int64_t capacity);
/* A section header of demo_sectioned_list: its title. */
int64_t demo_header_title(dl_handle* header, char* buffer, int64_t capacity);

/* A scripted item with an int64 key (flat, soft, empty-row and sectioned items): writes the key and returns 0, or
 * returns -1 (nothing written) for any other handle, a string-keyed item or a NULL `out`. */
int32_t dltest_item_key(dl_handle* item, int64_t* out);
/* The version of a scripted item (0 at creation, bumped by the update calls), or -1 for any other handle. */
int64_t dltest_item_version(dl_handle* item);

/* ------------------------------------------------------------------------------------------------
 * Scripted flat lists (tests). `out` receives the owned dl_list*; the return value is the controller.
 * Returns NULL (and writes nothing) on failure. Several collections of one list are allowed; each starts with a reload.
 * ---------------------------------------------------------------------------------------------- */

void dltest_ctl_release(dltest_ctl* ctl);

/* n int64 keys, all loaded. */
dltest_ctl* dltest_flat_new(const int64_t* keys, int64_t n, dl_list** out);
/* n string keys (UTF-8, NUL terminated), all loaded. */
dltest_ctl* dltest_flat_new_strings(const char* const* keys, int64_t n, dl_list** out);
/* Keys 0..n-1 (the scrolling test uses 10000). */
dltest_ctl* dltest_flat_range_new(int64_t n, dl_list** out);
/* n slots; loaded[i] != 0 means slot i starts loaded with key keys[i]; otherwise it is unloaded until loaded. */
dltest_ctl* dltest_flat_new_soft(const int64_t* keys, const uint8_t* loaded, int64_t n, dl_list** out);
/* `count` unloaded slots with keys 0..count-1 (the key is what the slot has once loaded). */
dltest_ctl* dltest_soft_new(int64_t count, dl_list** out);
/* A lazyMap -> ifEmpty list over a flat source (starts empty): items kind 0, the empty row kind 1 (key "empty-row").
 * Mutate it with the dltest_flat_ functions; the empty row appears and disappears as a reload. */
dltest_ctl* dltest_empty_row_new(dl_list** out);
/* An empty flat list whose source fails when dltest_fail is called; the host gets `failed` with this message. */
dltest_ctl* dltest_failing_new(const char* message, dl_list** out);

int32_t dltest_flat_insert(dltest_ctl* ctl, int64_t index, const int64_t* keys, int64_t n);                 /* insert(index, n) */
int32_t dltest_flat_insert_strings(dltest_ctl* ctl, int64_t index, const char* const* keys, int64_t n);
int32_t dltest_flat_remove(dltest_ctl* ctl, int64_t index, int64_t n);                                      /* remove(index, n) */
int32_t dltest_flat_move(dltest_ctl* ctl, int64_t from, int64_t to);                                        /* move(from, to): remove at from, insert at to */
/* One delta that moves `count` items; the host receives it as `count` single moves. `to` is the index of the first
 * moved item in the list after it was removed from `from`. */
int32_t dltest_flat_move_range(dltest_ctl* ctl, int64_t from, int64_t count, int64_t to);
int32_t dltest_flat_update(dltest_ctl* ctl, int64_t index);                                                 /* bumps the version: update(index, 1) */
/* Replaces the whole content in one delta (the common prefix and suffix are kept, the middle is removed and inserted). */
int32_t dltest_flat_set(dltest_ctl* ctl, const int64_t* keys, int64_t n);
int32_t dltest_flat_set_strings(dltest_ctl* ctl, const char* const* keys, int64_t n);
/* Publishes a Reload with this content (all loaded): the host receives reload(n). */
int32_t dltest_flat_reload(dltest_ctl* ctl, const int64_t* keys, int64_t n);
/* Makes the source throw: collections get `failed` once and stop. */
int32_t dltest_fail(dltest_ctl* ctl);

/* Soft slots. Requests are the SoftValue.NotLoaded.request() calls seen, from dl_view_request and dl_view_visible_range. */
/* Returns the number of requests seen; copies the first min(cap, count) indexes (in call order, repeats included). */
int64_t dltest_soft_requests(dltest_ctl* ctl, int64_t* out_indexes, int64_t cap);
void    dltest_soft_clear_requests(dltest_ctl* ctl);
/* Loads `count` slots from index; delivered as one update(index, count). */
int32_t dltest_soft_load(dltest_ctl* ctl, int64_t index, int64_t count);
/* Loads every requested slot that is still unloaded, as one delta, and clears the requests. Returns how many slots, -1 for a bad ctl. */
int64_t dltest_soft_load_requested(dltest_ctl* ctl);

/* Item leases of scripted lists (flat, soft, empty-row including the empty row itself, and sectioned items) that were
 * acquired and not yet released. Section headers are plain values with no lease accounting, so header leases are not
 * counted. */
int64_t dltest_live_leases(void);
/* The same count for the list of one controller (flat or sectioned); -1 for a bad ctl. */
int64_t dltest_ctl_live_leases(dltest_ctl* ctl);

/* ------------------------------------------------------------------------------------------------
 * Scripted sectioned lists. dltest_sections_insert and dltest_sections_insert_paged take the new section's key
 * (`section_key`, unique among the current sections). Every other function that takes a section (dltest_sections_move,
 * dltest_section_header_update, dltest_section_items_insert/remove/move/update, dltest_sectioned_load) takes its
 * POSITION, checked against the current sections. Items are int64 keys. Indexes are positions in the list of sections /
 * the section's items right now.
 * ---------------------------------------------------------------------------------------------- */

/* An empty sectioned list. */
dltest_ctl* dltest_sectioned_new(dl_slist** out);
/* An empty sectioned list whose source fails when dltest_sectioned_fail is called. */
dltest_ctl* dltest_sectioned_failing_new(const char* message, dl_slist** out);

/* One delta each. */
int32_t dltest_sections_insert(dltest_ctl* ctl, int64_t index, int64_t section_key, const int64_t* item_keys, int64_t n);
/* A paged section: n items of which only the first `loaded` are loaded; the host sees the loaded prefix, and
 * dl_sview_request_item(section, dl_sview_item_count) records a request. */
int32_t dltest_sections_insert_paged(dltest_ctl* ctl, int64_t index, int64_t section_key, const int64_t* item_keys, int64_t n, int64_t loaded);
int32_t dltest_sections_remove(dltest_ctl* ctl, int64_t index, int64_t count);
int32_t dltest_sections_move(dltest_ctl* ctl, int64_t from, int64_t to);        /* single section */
int32_t dltest_section_header_update(dltest_ctl* ctl, int64_t section);         /* bumps the header version; the host gets section_updated */
int32_t dltest_section_items_insert(dltest_ctl* ctl, int64_t section, int64_t index, const int64_t* keys, int64_t n);
int32_t dltest_section_items_remove(dltest_ctl* ctl, int64_t section, int64_t index, int64_t n);
/* Moves `count` items (one delta; the host receives single moves); `to` as for dltest_flat_move_range. */
int32_t dltest_section_items_move(dltest_ctl* ctl, int64_t section, int64_t from, int64_t count, int64_t to);
int32_t dltest_section_items_update(dltest_ctl* ctl, int64_t section, int64_t index);   /* bumps the item's version */
/* Publishes a Reload with the current content: the host gets reload. */
int32_t dltest_sectioned_reload(dltest_ctl* ctl);
/* Makes the source throw: collections get `failed`. */
int32_t dltest_sectioned_fail(dltest_ctl* ctl);

/* Paging. Loads the next `count` unloaded items of `section`, extending its loaded prefix (one delta). */
int32_t dltest_sectioned_load(dltest_ctl* ctl, int64_t section, int64_t count);
/* For every section with a request, loads `count` more items (one delta per section) and clears the requests.
 * Returns the number of deltas published, -1 for a bad ctl. */
int64_t dltest_sectioned_load_requested(dltest_ctl* ctl, int64_t count);
/* Returns the number of requests seen; fills the first min(cap, count) with the section's CURRENT index (-1 when the section is gone) and the item index. */
int64_t dltest_sectioned_requests(dltest_ctl* ctl, int64_t* out_sections, int64_t* out_indexes, int64_t cap);
void    dltest_sectioned_clear_requests(dltest_ctl* ctl);

#ifdef __cplusplus
}
#endif

#endif /* DELTALIST_DEMO_H */
