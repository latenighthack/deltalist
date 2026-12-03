/*
 * Host smoke test for the deltalist C ABI: plain C, compiled against deltalist.h and linked to the real shared
 * library, so it proves the exported symbols work from a C host (not only through the Kotlin test shim).
 *
 * What a C host can do without a Kotlin list source: initialise the runtime, read a missing view (dl_value and
 * dl_error round trips, the owned-value contract), and release NULL handles. List behaviour is covered by the
 * Kotlin nativeTest suites.
 *
 * Built and run by `./gradlew :deltalist-native:runDeltalistHostSmokeTest` (macOS host only).
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "deltalist.h"

static int posts = 0;
static void post(void (*run)(void* arg), void* arg) {
    /* A real host queues this on its UI loop. Nothing is posted in this test, so just count. */
    (void)run; (void)arg;
    posts++;
}

static int failures = 0;
#define CHECK(cond) do { if (!(cond)) { fprintf(stderr, "smoke: FAILED %s (line %d)\n", #cond, __LINE__); failures++; } } while (0)

int main(void) {
    dl_runtime_init(post, NULL); /* this thread is now the UI thread */

    /* dl_value: a view that does not exist yields an owned DL_NULL; freeing is idempotent and sets DL_NULL. */
    dl_value key = { .kind = DL_INT, .i = 7 };
    dl_view_key(NULL, 0, &key); /* a missing view writes DL_NULL */
    CHECK(key.kind == DL_NULL);
    dl_value_free(&key);
    CHECK(key.kind == DL_NULL);
    dl_value_free(&key);

    /* dl_value: caller-built values are borrowed by dl_value_free when they own nothing. */
    dl_value i = { .kind = DL_INT, .i = 42 };
    dl_value_free(&i);
    CHECK(i.kind == DL_NULL);
    dl_value_free(NULL);

    /* dl_error: NULL and unknown errors read as "not an error", and release is safe. */
    CHECK(dl_error_kind(NULL) == DL_ERROR_NONE);
    CHECK(dl_error_message(NULL) == NULL);
    dl_error_release(NULL);

    /* Reads on a missing view are empty, never a crash. */
    CHECK(dl_view_count(NULL) == 0);
    CHECK(dl_view_slot(NULL, 0) == DL_SLOT_NOT_LOADED);
    CHECK(dl_view_kind(NULL, 0) == -1);
    CHECK(dl_view_acquire(NULL, 0) == NULL);
    CHECK(dl_sview_section_count(NULL) == 0);
    CHECK(dl_sview_acquire_item(NULL, 0, 0) == NULL);

    /* NULL release is safe for every releasable type, repeatedly. */
    for (int n = 0; n < 2; n++) {
        dl_handle_release(NULL);
        dl_lease_release(NULL);
        dl_view_release(NULL);
        dl_list_release(NULL);
        dl_sview_release(NULL);
        dl_slist_release(NULL);
        dl_view_request(NULL, 0);
        dl_view_visible_range(NULL, 0, 10);
    }

    CHECK(posts == 0);
    if (failures) return 1;
    printf("deltalist host smoke test: ok\n");
    return 0;
}
