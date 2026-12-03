/*
 * Host smoke test for libdeltalist_demo: plain C against deltalist.h + deltalist_demo.h and the real shared library.
 * Initialises the runtime with a queue-based post function (a stand-in for a UI loop), collects scripted and demo lists,
 * mutates them, pumps the queue, and checks the callbacks and reads a host would see.
 *
 * Built and run by `./gradlew :demo-native:runDemoHostSmokeTest` (macOS host only).
 */
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#include "deltalist_demo.h"

/* ---- A queue standing in for the UI loop ---- */
typedef struct { void (*run)(void*); void* arg; } task;
static task queue[4096];
static int head = 0, tail = 0;
/* post is callable from any thread (the paginated demo list loads on a background one). */
static pthread_mutex_t queue_lock = PTHREAD_MUTEX_INITIALIZER;
static void post(void (*run)(void* arg), void* arg) {
    pthread_mutex_lock(&queue_lock);
    queue[tail % 4096] = (task){ run, arg };
    tail++;
    pthread_mutex_unlock(&queue_lock);
}
static void pump(void) {
    int guard = 0;
    while (guard++ < 100000) {
        pthread_mutex_lock(&queue_lock);
        int more = head < tail;
        task t = { 0 };
        if (more) t = queue[head++ % 4096];
        pthread_mutex_unlock(&queue_lock);
        if (!more) break;
        t.run(t.arg);
    }
}

static int failures = 0;
#define CHECK(cond) do { if (!(cond)) { fprintf(stderr, "smoke: FAILED %s (line %d)\n", #cond, __LINE__); failures++; } } while (0)
#define CHECK_LOG(expected) do { if (strcmp(log, expected) != 0) { fprintf(stderr, "smoke: FAILED line %d: log \"%s\" expected \"%s\"\n", __LINE__, log, expected); failures++; } log[0] = 0; } while (0)

/* ---- Callback recorder ---- */
static char log[4096];
static void add(const char* fmt, long long a, long long b, int n) {
    char tmp[128];
    if (n == 2) snprintf(tmp, sizeof tmp, fmt, a, b); else if (n == 1) snprintf(tmp, sizeof tmp, fmt, a); else snprintf(tmp, sizeof tmp, "%s", fmt);
    if (log[0]) strcat(log, " ");
    strcat(log, tmp);
}
static void on_begin(void* c) { (void)c; add("begin", 0, 0, 0); }
static void on_reload(void* c, int64_t n) { (void)c; add("reload(%lld)", n, 0, 1); }
static void on_insert(void* c, int64_t i, int64_t n) { (void)c; add("insert(%lld,%lld)", i, n, 2); }
static void on_remove(void* c, int64_t i, int64_t n) { (void)c; add("remove(%lld,%lld)", i, n, 2); }
/* The host's own copy of a list's keys, moved only by the move callbacks: it ends up equal to the view's keys only if
 * the published moves describe the new snapshot. */
static int64_t mirror[16];
static void move_one(int64_t* a, int64_t from, int64_t to) {
    int64_t v = a[from];
    if (from < to) memmove(a + from, a + from + 1, (size_t)(to - from) * sizeof *a);
    else memmove(a + to + 1, a + to, (size_t)(from - to) * sizeof *a);
    a[to] = v;
}
static void on_move(void* c, int64_t f, int64_t t) {
    (void)c;
    add("move(%lld,%lld)", f, t, 2);
    if (f >= 0 && f < 16 && t >= 0 && t < 16) move_one(mirror, f, t);
}
static void on_update(void* c, int64_t i, int64_t n) { (void)c; add("update(%lld,%lld)", i, n, 2); }
static void on_end(void* c) { (void)c; add("end", 0, 0, 0); }
static char failed_message[256];
static void on_failed(void* c, dl_error* e) {
    (void)c;
    snprintf(failed_message, sizeof failed_message, "%s", dl_error_message(e));
    add("failed", 0, 0, 0);
    dl_error_release(e);
}
static const dl_list_callbacks callbacks = { on_begin, on_reload, on_insert, on_remove, on_move, on_update, on_end, on_failed };

static void s_begin(void* c) { (void)c; add("begin", 0, 0, 0); }
static void s_reload(void* c) { (void)c; add("reload", 0, 0, 0); }
static void s_ins(void* c, int64_t i, int64_t n) { (void)c; add("sections_inserted(%lld,%lld)", i, n, 2); }
static void s_rem(void* c, int64_t i, int64_t n) { (void)c; add("sections_removed(%lld,%lld)", i, n, 2); }
static void s_mov(void* c, int64_t f, int64_t t) { (void)c; add("section_moved(%lld,%lld)", f, t, 2); }
static void s_upd(void* c, int64_t i) { (void)c; add("section_updated(%lld)", i, 0, 1); }
static void s_items(void* c, int64_t s, int32_t op, int64_t a, int64_t b) {
    (void)c;
    if (op == DL_ITEMS_MOVE && a >= 0 && a < 16 && b >= 0 && b < 16) move_one(mirror, a, b);
    char tmp[96];
    snprintf(tmp, sizeof tmp, "items(%lld,%d,%lld,%lld)", (long long)s, op, (long long)a, (long long)b);
    if (log[0]) strcat(log, " ");
    strcat(log, tmp);
}
static void s_end(void* c) { (void)c; add("end", 0, 0, 0); }
static void s_failed(void* c, dl_error* e) { (void)c; snprintf(failed_message, sizeof failed_message, "%s", dl_error_message(e)); add("failed", 0, 0, 0); dl_error_release(e); }
static const dl_sectioned_callbacks scallbacks = { s_begin, s_reload, s_ins, s_rem, s_mov, s_upd, s_items, s_end, s_failed };

static int64_t key_int(dl_view* v, int64_t i) {
    dl_value k;
    dl_view_key(v, i, &k);
    int64_t r = k.kind == DL_INT ? k.i : -999999;
    dl_value_free(&k);
    return r;
}
/* Moves the block in the view's list and checks both the view's keys and the mirror against `expected`. */
static void check_move_range(dltest_ctl* ctl, dl_view* v, int64_t from, int64_t count, int64_t to,
                             const int64_t* expected, const char* expected_log, int line) {
    int64_t n = dl_view_count(v);
    for (int64_t i = 0; i < n; i++) mirror[i] = key_int(v, i);
    log[0] = 0;
    int32_t result = dltest_flat_move_range(ctl, from, count, to);
    pump();
    int ok = result == 0 && strcmp(log, expected_log) == 0 && dl_view_count(v) == n;
    for (int64_t i = 0; ok && i < n; i++) ok = key_int(v, i) == expected[i] && mirror[i] == expected[i];
    if (!ok) { fprintf(stderr, "smoke: FAILED move_range (line %d): log \"%s\"\n", line, log); failures++; }
    log[0] = 0;
}
static int64_t item_id(dl_sview* v, int64_t section, int64_t i) {
    dl_value k;
    dl_sview_item_key(v, section, i, &k);
    int64_t r = k.kind == DL_INT ? k.i : -999999;
    dl_value_free(&k);
    return r;
}
/* The same for a section's items; keys are positional ids, so `order[i]` is the old position of the item now at i. */
static void check_items_move(dltest_ctl* ctl, dl_sview* v, int64_t from, int64_t count, int64_t to,
                             const int* order, int line) {
    int64_t n = dl_sview_item_count(v, 0), before[16];
    for (int64_t i = 0; i < n; i++) before[i] = mirror[i] = item_id(v, 0, i);
    log[0] = 0;
    int32_t result = dltest_section_items_move(ctl, 0, from, count, to);
    pump();
    int ok = result == 0 && strncmp(log, "begin items(0,2,", 16) == 0 && dl_sview_item_count(v, 0) == n;
    for (int64_t i = 0; ok && i < n; i++) ok = item_id(v, 0, i) == before[order[i]] && mirror[i] == before[order[i]];
    if (!ok) { fprintf(stderr, "smoke: FAILED items_move (line %d): log \"%s\"\n", line, log); failures++; }
    log[0] = 0;
}
static int key_is(dl_view* v, int64_t i, const char* s) {
    dl_value k;
    dl_view_key(v, i, &k);
    int ok = k.kind == DL_STRING && (size_t)k.bytes.len == strlen(s) && memcmp(k.bytes.ptr, s, strlen(s)) == 0;
    dl_value_free(&k);
    return ok;
}

/* What dltest_item_key / dltest_item_version read through a lease: key * 1000 + version, or -1. */
static int64_t leased_item(dl_lease* lease) {
    int64_t key = 0;
    dl_handle* item = dl_lease_item(lease);
    if (dltest_item_key(item, &key) != 0) return -1;
    return key * 1000 + dltest_item_version(item);
}
/* Reads a title through a lease, releases the lease and compares. */
static int title_is(int64_t (*read)(dl_handle*, char*, int64_t), dl_lease* lease, const char* expected) {
    char buffer[64];
    int64_t n = read(dl_lease_item(lease), buffer, sizeof buffer);
    int ok = lease != NULL && n == (int64_t)strlen(expected) && strcmp(buffer, expected) == 0;
    if (!ok) fprintf(stderr, "smoke: title %lld \"%s\", expected \"%s\"\n", (long long)n, n < 0 ? "" : buffer, expected);
    dl_lease_release(lease);
    return ok;
}

int main(void) {
    dl_runtime_init(post, NULL);

    /* ---- flat list ---- */
    int64_t keys[] = { 10, 20, 30 };
    dl_list* list = NULL;
    dltest_ctl* ctl = dltest_flat_new(keys, 3, &list);
    CHECK(ctl != NULL && list != NULL);
    dl_view* view = dl_list_collect(list, &callbacks, NULL);
    CHECK(view != NULL);
    CHECK(log[0] == 0); /* nothing inside dl_list_collect */
    pump();
    CHECK_LOG("begin reload(3) end");
    CHECK(dl_view_count(view) == 3 && key_int(view, 1) == 20 && dl_view_kind(view, 0) == 0);

    int64_t more[] = { 15, 16 };
    CHECK(dltest_flat_insert(ctl, 1, more, 2) == 0);
    CHECK(log[0] == 0); /* delivered on a later turn */
    pump();
    CHECK_LOG("begin insert(1,2) end");
    CHECK(key_int(view, 1) == 15 && key_int(view, 3) == 20);
    CHECK(dltest_flat_remove(ctl, 0, 9) == -1);
    CHECK(dltest_flat_remove(ctl, 0, 1) == 0);
    pump();
    CHECK_LOG("begin remove(0,1) end");
    CHECK(dltest_flat_update(ctl, 0) == 0);
    pump();
    CHECK_LOG("begin update(0,1) end");
    CHECK(dltest_flat_move_range(ctl, 0, 2, 2) == 0); /* [15 16 20 30] -> [20 30 15 16] */
    pump();
    CHECK_LOG("begin move(0,3) move(0,3) end");
    CHECK(key_int(view, 0) == 20 && key_int(view, 2) == 15 && key_int(view, 3) == 16);
    int64_t replaced[] = { 20, 30, 99 };
    CHECK(dltest_flat_set(ctl, replaced, 3) == 0);
    pump();
    CHECK_LOG("begin remove(2,2) insert(2,1) end");
    CHECK(dltest_flat_reload(ctl, keys, 3) == 0);
    pump();
    CHECK_LOG("begin reload(3) end");
    CHECK(key_int(view, 2) == 30);

    /* leases */
    CHECK(dltest_live_leases() == 0);
    dl_lease* lease = dl_view_acquire(view, 1);
    CHECK(lease != NULL && dltest_live_leases() == 1);
    CHECK(leased_item(lease) == 20 * 1000);
    CHECK(demo_item_title(dl_lease_item(lease), NULL, 0) == -1); /* not a demo item */
    CHECK(dltest_flat_update(ctl, 1) == 0);
    pump();
    CHECK_LOG("begin update(1,1) end");
    CHECK(leased_item(lease) == 20 * 1000); /* a lease keeps its item */
    dl_lease* updated = dl_view_acquire(view, 1);
    CHECK(leased_item(updated) == 20 * 1000 + 1);
    dl_lease_release(updated);
    dl_lease_release(lease);
    int64_t unused;
    CHECK(dltest_item_key(NULL, &unused) == -1 && dltest_item_version(NULL) == -1);
    CHECK(dltest_live_leases() == 0);
    dl_view_release(view);
    dl_list_release(list);
    dltest_ctl_release(ctl);

    /* ---- ranged moves, per-controller leases ---- */
    int64_t six[] = { 1, 2, 3, 4, 5, 6 };
    ctl = dltest_flat_new(six, 6, &list);
    view = dl_list_collect(list, &callbacks, NULL);
    pump();
    CHECK_LOG("begin reload(6) end");
    int64_t forward[] = { 4, 5, 1, 2, 3, 6 };
    check_move_range(ctl, view, 0, 3, 2, forward, "begin move(0,4) move(0,4) move(0,4) end", __LINE__);
    check_move_range(ctl, view, 2, 3, 0, six, "begin move(2,0) move(3,1) move(4,2) end", __LINE__);
    int64_t to_end[] = { 1, 4, 5, 6, 2, 3 };
    check_move_range(ctl, view, 1, 2, 4, to_end, "begin move(1,5) move(1,5) end", __LINE__);
    CHECK(dltest_flat_move_range(ctl, 0, 3, 4) == -1);

    int64_t other_keys[] = { 1 };
    dl_list* other = NULL;
    dltest_ctl* other_ctl = dltest_flat_new(other_keys, 1, &other);
    lease = dl_view_acquire(view, 0);
    dl_lease* second = dl_view_acquire(view, 0);
    CHECK(dltest_ctl_live_leases(ctl) == 2 && dltest_ctl_live_leases(other_ctl) == 0 && dltest_live_leases() == 2);
    dl_lease_release(lease);
    dl_lease_release(second);
    CHECK(dltest_ctl_live_leases(ctl) == 0 && dltest_live_leases() == 0);
    CHECK(dltest_ctl_live_leases(NULL) == -1);
    dl_list_release(other); dltest_ctl_release(other_ctl);
    dl_view_release(view); dl_list_release(list); dltest_ctl_release(ctl);

    /* ---- string keys ---- */
    const char* skeys[] = { "a", "b" };
    ctl = dltest_flat_new_strings(skeys, 2, &list);
    view = dl_list_collect(list, &callbacks, NULL);
    pump();
    CHECK_LOG("begin reload(2) end");
    CHECK(key_is(view, 1, "b"));
    dl_view_release(view); dl_list_release(list); dltest_ctl_release(ctl);

    /* ---- soft list, requests ---- */
    ctl = dltest_soft_new(5, &list);
    view = dl_list_collect(list, &callbacks, NULL);
    pump();
    CHECK_LOG("begin reload(5) end");
    CHECK(dl_view_slot(view, 0) == DL_SLOT_NOT_LOADED && dl_view_kind(view, 0) == -1 && dl_view_acquire(view, 0) == NULL);
    dl_view_request(view, 4);
    dl_view_visible_range(view, 1, 2);
    int64_t idx[8];
    CHECK(dltest_soft_requests(ctl, idx, 8) == 3 && idx[0] == 4 && idx[1] == 1 && idx[2] == 2);
    CHECK(dltest_soft_load_requested(ctl) == 3);
    pump();
    CHECK_LOG("begin update(1,2) update(4,1) end");
    CHECK(dl_view_slot(view, 1) == DL_SLOT_LOADED && key_int(view, 4) == 4 && dl_view_slot(view, 0) == DL_SLOT_NOT_LOADED);
    CHECK(dltest_soft_requests(ctl, idx, 8) == 0);
    dl_view_release(view); dl_list_release(list); dltest_ctl_release(ctl);

    /* ---- empty row: lazyMap -> ifEmpty ---- */
    ctl = dltest_empty_row_new(&list);
    view = dl_list_collect(list, &callbacks, NULL);
    pump();
    CHECK_LOG("begin reload(1) end");
    CHECK(dl_view_kind(view, 0) == 1);
    lease = dl_view_acquire(view, 0); /* the empty row itself */
    CHECK(lease != NULL && dltest_ctl_live_leases(ctl) == 1 && dltest_live_leases() == 1);
    dl_lease_release(lease);
    CHECK(dltest_ctl_live_leases(ctl) == 0 && dltest_live_leases() == 0);
    CHECK(dltest_flat_insert(ctl, 0, keys, 2) == 0);
    pump();
    CHECK_LOG("begin reload(2) end");
    CHECK(dl_view_kind(view, 0) == 0 && key_int(view, 0) == 10);
    lease = dl_view_acquire(view, 0);
    second = dl_view_acquire(view, 1);
    CHECK(dltest_ctl_live_leases(ctl) == 2 && dltest_live_leases() == 2);
    dl_lease_release(lease);
    CHECK(dltest_ctl_live_leases(ctl) == 1);
    dl_lease_release(second);
    CHECK(dltest_ctl_live_leases(ctl) == 0 && dltest_live_leases() == 0);
    CHECK(dltest_flat_remove(ctl, 0, 2) == 0);
    pump();
    CHECK_LOG("begin reload(1) end");
    CHECK(dl_view_kind(view, 0) == 1);
    dl_view_release(view); dl_list_release(list); dltest_ctl_release(ctl);

    /* ---- failing source ---- */
    ctl = dltest_failing_new("boom", &list);
    view = dl_list_collect(list, &callbacks, NULL);
    pump();
    CHECK_LOG("begin reload(0) end");
    CHECK(dltest_fail(ctl) == 0);
    pump();
    CHECK_LOG("failed");
    CHECK(strstr(failed_message, "boom") != NULL);
    dl_view_release(view); dl_list_release(list); dltest_ctl_release(ctl);

    /* ---- large list ---- */
    ctl = dltest_flat_range_new(10000, &list);
    view = dl_list_collect(list, &callbacks, NULL);
    pump();
    CHECK_LOG("begin reload(10000) end");
    CHECK(key_int(view, 9999) == 9999);
    dl_view_release(view); dl_list_release(list); dltest_ctl_release(ctl);

    /* ---- sectioned ---- */
    dl_slist* slist = NULL;
    ctl = dltest_sectioned_new(&slist);
    CHECK(ctl != NULL && slist != NULL);
    dl_sview* sview = dl_sectioned_collect(slist, &scallbacks, NULL);
    pump();
    CHECK_LOG("begin reload end");
    int64_t a[] = { 1, 2, 3 };
    CHECK(dltest_sections_insert(ctl, 0, 100, a, 3) == 0);
    CHECK(dltest_sections_insert_paged(ctl, 1, 200, a, 3, 1) == 0);
    pump();
    CHECK_LOG("begin sections_inserted(0,1) end begin sections_inserted(1,1) end");
    CHECK(dl_sview_section_count(sview) == 2 && dl_sview_item_count(sview, 0) == 3 && dl_sview_item_count(sview, 1) == 1);
    dl_sview_request_item(sview, 1, 1);
    int64_t rs[4], ri[4];
    CHECK(dltest_sectioned_requests(ctl, rs, ri, 4) == 1 && rs[0] == 1 && ri[0] == 1);
    CHECK(dltest_sectioned_load_requested(ctl, 1) == 1);
    pump();
    CHECK(dl_sview_item_count(sview, 1) == 2);
    log[0] = 0;
    CHECK(dltest_section_header_update(ctl, 0) == 0);
    pump();
    CHECK_LOG("begin section_updated(0) end");
    int64_t b[] = { 7 };
    CHECK(dltest_section_items_insert(ctl, 0, 1, b, 1) == 0);
    pump();
    CHECK_LOG("begin items(0,0,1,1) end");
    CHECK(dltest_section_items_update(ctl, 0, 0) == 0);
    CHECK(dltest_section_items_remove(ctl, 0, 3, 1) == 0);
    CHECK(dltest_section_items_move(ctl, 0, 0, 2, 1) == 0);
    pump();
    int64_t extra[] = { 8, 9, 10 };
    CHECK(dltest_section_items_insert(ctl, 0, 0, extra, 3) == 0);
    pump();
    CHECK(dl_sview_item_count(sview, 0) == 6);
    const int items_forward[] = { 3, 4, 0, 1, 2, 5 };
    check_items_move(ctl, sview, 0, 3, 2, items_forward, __LINE__);
    const int items_backward[] = { 2, 3, 4, 0, 1, 5 };
    check_items_move(ctl, sview, 2, 3, 0, items_backward, __LINE__);
    dl_lease* item = dl_sview_acquire_item(sview, 0, 0);
    CHECK(item != NULL && dltest_ctl_live_leases(ctl) == 1 && dltest_live_leases() == 1);
    CHECK(leased_item(item) == 8 * 1000); /* items are now [8 9 10 2 1 7] */
    dl_lease_release(item);
    item = dl_sview_acquire_item(sview, 0, 4);
    CHECK(leased_item(item) == 1 * 1000 + 1); /* key 1, updated once above */
    dl_lease_release(item);
    CHECK(dltest_ctl_live_leases(ctl) == 0 && dltest_live_leases() == 0);
    log[0] = 0;
    CHECK(dltest_sections_move(ctl, 0, 1) == 0);
    pump();
    CHECK_LOG("begin section_moved(0,1) end");
    CHECK(dltest_sectioned_reload(ctl) == 0);
    pump();
    CHECK_LOG("begin reload end");
    CHECK(dltest_sections_remove(ctl, 0, 2) == 0);
    pump();
    CHECK_LOG("begin sections_removed(0,2) end");
    CHECK(dltest_sectioned_fail(ctl) == 0);
    pump();
    CHECK_LOG("failed");
    dl_sview_release(sview); dl_slist_release(slist); dltest_ctl_release(ctl);

    /* ---- demo lists ---- */
    list = demo_flat_list();
    CHECK(list != NULL);
    view = dl_list_collect(list, &callbacks, NULL);
    pump();
    CHECK_LOG("begin reload(0) end");
    demo_flat_add();
    demo_flat_batch_add();
    pump();
    CHECK(dl_view_count(view) == 6);
    CHECK(title_is(demo_item_title, dl_view_acquire(view, 0), "Item 1"));
    CHECK(title_is(demo_item_title, dl_view_acquire(view, 5), "Batch 6"));
    lease = dl_view_acquire(view, 0);
    char small[7] = "xxxxxx";
    CHECK(demo_item_title(dl_lease_item(lease), small, 6) == 6 && small[0] == 0); /* too small: no truncation */
    CHECK(demo_item_title(dl_lease_item(lease), small, 7) == 6 && strcmp(small, "Item 1") == 0);
    CHECK(demo_header_title(dl_lease_item(lease), NULL, 0) == -1); /* an item is not a header */
    CHECK(dltest_item_version(dl_lease_item(lease)) == -1);
    dl_lease_release(lease);
    log[0] = 0;
    dl_list* empty = demo_empty_row_list();
    dl_view* eview = dl_list_collect(empty, &callbacks, NULL);
    pump();
    CHECK(strstr(log, "reload(6)") != NULL);
    log[0] = 0;
    demo_flat_clear();
    pump();
    CHECK(dl_view_count(view) == 0 && dl_view_count(eview) == 1 && dl_view_kind(eview, 0) == 1);
    CHECK(title_is(demo_item_title, dl_view_acquire(eview, 0), ""));
    dl_view_release(eview); dl_list_release(empty);
    dl_view_release(view); dl_list_release(list);

    dl_slist* demo_sections = demo_sectioned_list();
    sview = dl_sectioned_collect(demo_sections, &scallbacks, NULL);
    pump();
    CHECK(dl_sview_section_count(sview) == 3);
    CHECK(title_is(demo_header_title, dl_sview_acquire_header(sview, 0), "Favorites"));
    CHECK(title_is(demo_item_title, dl_sview_acquire_item(sview, 1, 2), "Recent 3"));
    demo_sectioned_add_section();
    pump();
    CHECK(dl_sview_section_count(sview) == 4);
    dl_sview_release(sview); dl_slist_release(demo_sections);

    list = demo_paginated_list();
    view = dl_list_collect(list, &callbacks, NULL);
    pump();
    CHECK(dl_view_count(view) == 2000);
    dl_view_request(view, 0);
    pump();
    /* The page arrives from a background coroutine after a delay: pump until it does (up to 10 s). */
    for (int i = 0; i < 1000 && dl_view_slot(view, 3) != DL_SLOT_LOADED; i++) {
        usleep(10000);
        pump();
    }
    CHECK(title_is(demo_item_title, dl_view_acquire(view, 3), "Number 3"));
    dl_view_release(view); dl_list_release(list);

    if (failures) return 1;
    printf("demo host smoke test: ok\n");
    return 0;
}
