/*
 * Host smoke test for libdeltalist_demo: plain C against deltalist.h + deltalist_demo.h and the real shared library.
 * Initialises the runtime with a queue-based post function (a stand-in for a UI loop), collects scripted and demo lists,
 * mutates them, pumps the queue, and checks the callbacks and reads a host would see.
 *
 * Built and run by `./gradlew :demo-native:runDemoHostSmokeTest` (macOS host only).
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "deltalist_demo.h"

/* ---- A queue standing in for the UI loop ---- */
typedef struct { void (*run)(void*); void* arg; } task;
static task queue[4096];
static int head = 0, tail = 0;
static void post(void (*run)(void* arg), void* arg) {
    queue[tail % 4096] = (task){ run, arg };
    tail++;
}
static void pump(void) {
    int guard = 0;
    while (head < tail && guard++ < 100000) {
        task t = queue[head % 4096];
        head++;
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
static void on_move(void* c, int64_t f, int64_t t) { (void)c; add("move(%lld,%lld)", f, t, 2); }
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
static int key_is(dl_view* v, int64_t i, const char* s) {
    dl_value k;
    dl_view_key(v, i, &k);
    int ok = k.kind == DL_STRING && (size_t)k.bytes.len == strlen(s) && memcmp(k.bytes.ptr, s, strlen(s)) == 0;
    dl_value_free(&k);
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
    CHECK_LOG("begin move(0,2) move(1,3) end");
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
    dl_lease_release(lease);
    CHECK(dltest_live_leases() == 0);
    dl_view_release(view);
    dl_list_release(list);
    dltest_ctl_release(ctl);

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
    CHECK(dltest_flat_insert(ctl, 0, keys, 2) == 0);
    pump();
    CHECK_LOG("begin reload(2) end");
    CHECK(dl_view_kind(view, 0) == 0 && key_int(view, 0) == 10);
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
    log[0] = 0;
    dl_list* empty = demo_empty_row_list();
    dl_view* eview = dl_list_collect(empty, &callbacks, NULL);
    pump();
    CHECK(strstr(log, "reload(6)") != NULL);
    log[0] = 0;
    demo_flat_clear();
    pump();
    CHECK(dl_view_count(view) == 0 && dl_view_count(eview) == 1 && dl_view_kind(eview, 0) == 1);
    dl_view_release(eview); dl_list_release(empty);
    dl_view_release(view); dl_list_release(list);

    dl_slist* demo_sections = demo_sectioned_list();
    sview = dl_sectioned_collect(demo_sections, &scallbacks, NULL);
    pump();
    CHECK(dl_sview_section_count(sview) == 3);
    demo_sectioned_add_section();
    pump();
    CHECK(dl_sview_section_count(sview) == 4);
    dl_sview_release(sview); dl_slist_release(demo_sections);

    list = demo_paginated_list();
    view = dl_list_collect(list, &callbacks, NULL);
    pump();
    CHECK(dl_view_count(view) == 2000);
    dl_view_release(view); dl_list_release(list);

    if (failures) return 1;
    printf("demo host smoke test: ok\n");
    return 0;
}
