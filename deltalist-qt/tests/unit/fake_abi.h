#pragma once
// In-memory implementation of the dl_ functions the Qt adapter calls (flat and sectioned lists), for unit tests that
// need no Kotlin library. A dl_list / dl_slist is a plain struct owned by the test; its mutators change the state first
// and then make the matching callback, as the ABI's running coordinates require. Callbacks are made only while a view
// is collected and not released, so a test may delete a model from inside one.
//
// The first reload is delivered from inside dl_*_collect when `reloadOnCollect` is set; otherwise call deliver().
// Plain C++ (no Qt): the header must not use `slots`, `signals` or `emit`, which are Qt macros.

#include <deltalist.h>

#include <cstdint>
#include <string>
#include <vector>

namespace dlfake {

struct Counters {
    int acquired = 0;        // leases handed out (rows and section headers)
    int released = 0;        // first release of a lease
    int doubleReleased = 0;  // any further release
    int viewsReleased = 0;   // dl_view_release / dl_sview_release
    int listsReleased = 0;   // dl_list_release / dl_slist_release
    int errorsReleased = 0;
    int outstanding() const { return acquired - released; }
};

struct Request {
    int64_t section;  // -1 for a flat list
    int64_t index;
};

// The function given to dl_runtime_init; null before that. reset() keeps it (the runtime is initialized once).
dl_post_fn postFn();

const Counters &counters();
const std::vector<Request> &requests();
int requestCount(int64_t index, int64_t section = -1);
// "A<key>" for an acquire and "R<key>" for a release, in call order.
const std::vector<std::string> &leaseLog();
void clearLeaseLog();
int64_t leaseKey(dl_handle *item);  // the item (or header) key behind dl_lease_item
// Clears counters and logs and frees every view, lease and error. Call between tests, after the models are gone.
void reset();

struct Entry {
    int64_t key = 0;
    bool loaded = true;
};

struct Section {
    int64_t key = 0;
    std::vector<int64_t> items;
};

constexpr int32_t kRowKind = 1;
constexpr int32_t kHeaderKind = 7;

} // namespace dlfake

struct dl_list_s {
    std::vector<dlfake::Entry> entries;
    bool reloadOnCollect = true;
    dl_view *view = nullptr;

    dl_list_s() = default;
    explicit dl_list_s(const std::vector<int64_t> &keys);
    std::vector<int64_t> keys() const;  // unloaded positions are -1

    void begin();
    void end();
    void deliver();  // begin, reload, end
    void reload();
    void insert(int64_t index, const std::vector<int64_t> &keys);
    void remove(int64_t index, int64_t count);
    void move(int64_t from, int64_t to);
    void update(int64_t index, int64_t count);
    void fail(const std::string &message, int32_t kind = DL_ERROR_EXCEPTION);
};

struct dl_slist_s {
    std::vector<dlfake::Section> sections;
    bool reloadOnCollect = false;
    dl_sview *view = nullptr;

    dl_slist_s() = default;
    explicit dl_slist_s(std::vector<dlfake::Section> s) : sections(std::move(s)) {}

    void begin();
    void end();
    void deliver();
    void reload();
    void insertSections(int64_t index, const std::vector<dlfake::Section> &added);
    void removeSections(int64_t index, int64_t count);
    void moveSection(int64_t from, int64_t to);
    void updateSection(int64_t index, const std::vector<int64_t> &items);
    void insertItems(int64_t section, int64_t index, const std::vector<int64_t> &keys);
    void removeItems(int64_t section, int64_t index, int64_t count);
    void moveItem(int64_t section, int64_t from, int64_t to);
    void updateItems(int64_t section, int64_t index, int64_t count);
    // The items callback alone, with no change to the state: for deltas that do not fit.
    void sendItems(int64_t section, int32_t op, int64_t a, int64_t b);
    void fail(const std::string &message, int32_t kind = DL_ERROR_EXCEPTION);
};
