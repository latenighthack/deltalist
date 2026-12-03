#include "fake_abi.h"

#include <algorithm>
#include <memory>

struct dl_view_s {
    dl_list *list;
    dl_list_callbacks cb;
    void *ctx;
    bool released = false;
};
struct dl_sview_s {
    dl_slist *list;
    dl_sectioned_callbacks cb;
    void *ctx;
    bool released = false;
};
struct dl_lease_s {
    int64_t key;
    bool released = false;
};
struct dl_error_s {
    std::string message;
    int32_t kind;
};

namespace {
dl_post_fn g_post = nullptr;  // not in State: reset() must not clear it

// Everything handed out stays allocated until reset(), so that a second release is detected rather than crashing.
struct State {
    dlfake::Counters counters;
    std::vector<dlfake::Request> requests;
    std::vector<std::string> log;
    std::vector<std::unique_ptr<dl_view_s>> views;
    std::vector<std::unique_ptr<dl_sview_s>> sviews;
    std::vector<std::unique_ptr<dl_lease_s>> leases;
    std::vector<std::unique_ptr<dl_error_s>> errors;
};
State &state()
{
    static State s;
    return s;
}

dl_lease *newLease(int64_t key)
{
    state().leases.push_back(std::make_unique<dl_lease_s>(dl_lease_s{key}));
    ++state().counters.acquired;
    state().log.push_back("A" + std::to_string(key));
    return state().leases.back().get();
}

dl_error *newError(const std::string &message, int32_t kind)
{
    state().errors.push_back(std::make_unique<dl_error_s>(dl_error_s{message, kind}));
    return state().errors.back().get();
}

// Copies the callbacks and context first: the callback may release the view.
template<typename View, typename Fn>
void deliverTo(View *view, Fn fn)
{
    if (!view || view->released)
        return;
    const auto cb = view->cb;
    void *ctx = view->ctx;
    fn(cb, ctx);
}

void setInt(dl_value *out, int64_t v)
{
    out->kind = DL_INT;
    out->i = v;
}

template<typename T>
void moveElement(std::vector<T> &v, int64_t from, int64_t to)
{
    T x = std::move(v[from]);
    v.erase(v.begin() + from);
    v.insert(v.begin() + to, std::move(x));
}

const dlfake::Entry *entry(dl_view *v, int64_t i)
{
    const auto &e = v->list->entries;
    return i >= 0 && i < static_cast<int64_t>(e.size()) ? &e[i] : nullptr;
}

const dlfake::Section *section(dl_sview *v, int64_t s)
{
    const auto &all = v->list->sections;
    return s >= 0 && s < static_cast<int64_t>(all.size()) ? &all[s] : nullptr;
}

const int64_t *sectionItem(dl_sview *v, int64_t s, int64_t i)
{
    const dlfake::Section *sec = section(v, s);
    return sec && i >= 0 && i < static_cast<int64_t>(sec->items.size()) ? &sec->items[i] : nullptr;
}
} // namespace

namespace dlfake {

dl_post_fn postFn()
{
    return g_post;
}

const Counters &counters() { return state().counters; }
const std::vector<Request> &requests() { return state().requests; }
const std::vector<std::string> &leaseLog() { return state().log; }
void clearLeaseLog() { state().log.clear(); }
int64_t leaseKey(dl_handle *item) { return reinterpret_cast<dl_lease_s *>(item)->key; }
void reset() { state() = State(); }

int requestCount(int64_t index, int64_t section)
{
    return static_cast<int>(std::count_if(state().requests.begin(), state().requests.end(), [&](const Request &r) {
        return r.index == index && r.section == section;
    }));
}

} // namespace dlfake

// ---- flat list mutators -------------------------------------------------------------------------------------

dl_list_s::dl_list_s(const std::vector<int64_t> &keys)
{
    for (int64_t k : keys)
        entries.push_back({k});
}

std::vector<int64_t> dl_list_s::keys() const
{
    std::vector<int64_t> r;
    for (const auto &e : entries)
        r.push_back(e.loaded ? e.key : -1);
    return r;
}

void dl_list_s::begin() { deliverTo(view, [](auto &cb, void *ctx) { cb.begin(ctx); }); }
void dl_list_s::end() { deliverTo(view, [](auto &cb, void *ctx) { cb.end(ctx); }); }
void dl_list_s::deliver()
{
    begin();
    reload();
    end();
}
void dl_list_s::reload()
{
    const int64_t n = static_cast<int64_t>(entries.size());
    deliverTo(view, [n](auto &cb, void *ctx) { cb.reload(ctx, n); });
}
void dl_list_s::insert(int64_t index, const std::vector<int64_t> &keys)
{
    std::vector<dlfake::Entry> added;
    for (int64_t k : keys)
        added.push_back({k});
    entries.insert(entries.begin() + index, added.begin(), added.end());
    const int64_t n = static_cast<int64_t>(keys.size());
    deliverTo(view, [=](auto &cb, void *ctx) { cb.insert(ctx, index, n); });
}
void dl_list_s::remove(int64_t index, int64_t count)
{
    entries.erase(entries.begin() + index, entries.begin() + index + count);
    deliverTo(view, [=](auto &cb, void *ctx) { cb.remove(ctx, index, count); });
}
void dl_list_s::move(int64_t from, int64_t to)
{
    moveElement(entries, from, to);
    deliverTo(view, [=](auto &cb, void *ctx) { cb.move(ctx, from, to); });
}
void dl_list_s::update(int64_t index, int64_t count)
{
    deliverTo(view, [=](auto &cb, void *ctx) { cb.update(ctx, index, count); });
}
void dl_list_s::fail(const std::string &message, int32_t kind)
{
    deliverTo(view, [&](auto &cb, void *ctx) { cb.failed(ctx, newError(message, kind)); });
}

// ---- sectioned list mutators --------------------------------------------------------------------------------

void dl_slist_s::begin() { deliverTo(view, [](auto &cb, void *ctx) { cb.begin(ctx); }); }
void dl_slist_s::end() { deliverTo(view, [](auto &cb, void *ctx) { cb.end(ctx); }); }
void dl_slist_s::deliver()
{
    begin();
    reload();
    end();
}
void dl_slist_s::reload() { deliverTo(view, [](auto &cb, void *ctx) { cb.reload(ctx); }); }
void dl_slist_s::insertSections(int64_t index, const std::vector<dlfake::Section> &added)
{
    sections.insert(sections.begin() + index, added.begin(), added.end());
    const int64_t n = static_cast<int64_t>(added.size());
    deliverTo(view, [=](auto &cb, void *ctx) { cb.sections_inserted(ctx, index, n); });
}
void dl_slist_s::removeSections(int64_t index, int64_t count)
{
    sections.erase(sections.begin() + index, sections.begin() + index + count);
    deliverTo(view, [=](auto &cb, void *ctx) { cb.sections_removed(ctx, index, count); });
}
void dl_slist_s::moveSection(int64_t from, int64_t to)
{
    moveElement(sections, from, to);
    deliverTo(view, [=](auto &cb, void *ctx) { cb.section_moved(ctx, from, to); });
}
void dl_slist_s::updateSection(int64_t index, const std::vector<int64_t> &items)
{
    sections[index].items = items;
    deliverTo(view, [=](auto &cb, void *ctx) { cb.section_updated(ctx, index); });
}
void dl_slist_s::insertItems(int64_t s, int64_t index, const std::vector<int64_t> &keys)
{
    auto &items = sections[s].items;
    items.insert(items.begin() + index, keys.begin(), keys.end());
    sendItems(s, DL_ITEMS_INSERT, index, static_cast<int64_t>(keys.size()));
}
void dl_slist_s::removeItems(int64_t s, int64_t index, int64_t count)
{
    auto &items = sections[s].items;
    items.erase(items.begin() + index, items.begin() + index + count);
    sendItems(s, DL_ITEMS_REMOVE, index, count);
}
void dl_slist_s::moveItem(int64_t s, int64_t from, int64_t to)
{
    moveElement(sections[s].items, from, to);
    sendItems(s, DL_ITEMS_MOVE, from, to);
}
void dl_slist_s::updateItems(int64_t s, int64_t index, int64_t count) { sendItems(s, DL_ITEMS_UPDATE, index, count); }
void dl_slist_s::sendItems(int64_t s, int32_t op, int64_t a, int64_t b)
{
    deliverTo(view, [=](auto &cb, void *ctx) { cb.items(ctx, s, op, a, b); });
}
void dl_slist_s::fail(const std::string &message, int32_t kind)
{
    deliverTo(view, [&](auto &cb, void *ctx) { cb.failed(ctx, newError(message, kind)); });
}

// ---- the C ABI ----------------------------------------------------------------------------------------------

extern "C" {

void dl_runtime_init(dl_post_fn post, void *)
{
    g_post = post;
}

void dl_value_free(dl_value *v)
{
    if (v)
        v->kind = DL_NULL;
}

const char *dl_error_message(dl_error *e) { return e->message.c_str(); }
int32_t dl_error_kind(dl_error *e) { return e->kind; }
void dl_error_release(dl_error *) { ++state().counters.errorsReleased; }

dl_view *dl_list_collect(dl_list *l, const dl_list_callbacks *cb, void *ctx)
{
    state().views.push_back(std::make_unique<dl_view_s>(dl_view_s{l, *cb, ctx}));
    dl_view *v = state().views.back().get();
    l->view = v;
    if (l->reloadOnCollect)
        l->deliver();
    return v;
}
void dl_view_release(dl_view *v)
{
    if (!v->released) {
        v->released = true;
        ++state().counters.viewsReleased;
    }
}
void dl_list_release(dl_list *) { ++state().counters.listsReleased; }

int64_t dl_view_count(dl_view *v) { return static_cast<int64_t>(v->list->entries.size()); }
dl_slot dl_view_slot(dl_view *v, int64_t i)
{
    const auto *e = entry(v, i);
    return e && e->loaded ? DL_SLOT_LOADED : DL_SLOT_NOT_LOADED;
}
int32_t dl_view_kind(dl_view *v, int64_t i) { return dl_view_slot(v, i) == DL_SLOT_LOADED ? dlfake::kRowKind : -1; }
void dl_view_key(dl_view *v, int64_t i, dl_value *out)
{
    out->kind = DL_NULL;
    if (dl_view_slot(v, i) == DL_SLOT_LOADED)
        setInt(out, entry(v, i)->key);
}
dl_lease *dl_view_acquire(dl_view *v, int64_t i)
{
    return dl_view_slot(v, i) == DL_SLOT_LOADED ? newLease(entry(v, i)->key) : nullptr;
}
dl_handle *dl_lease_item(dl_lease *l) { return reinterpret_cast<dl_handle *>(l); }
void dl_lease_release(dl_lease *l)
{
    if (l->released) {
        ++state().counters.doubleReleased;
        return;
    }
    l->released = true;
    ++state().counters.released;
    state().log.push_back("R" + std::to_string(l->key));
}
void dl_view_request(dl_view *, int64_t i) { state().requests.push_back({-1, i}); }
void dl_view_visible_range(dl_view *, int64_t, int64_t) {}

dl_sview *dl_sectioned_collect(dl_slist *l, const dl_sectioned_callbacks *cb, void *ctx)
{
    state().sviews.push_back(std::make_unique<dl_sview_s>(dl_sview_s{l, *cb, ctx}));
    dl_sview *v = state().sviews.back().get();
    l->view = v;
    if (l->reloadOnCollect)
        l->deliver();
    return v;
}
void dl_sview_release(dl_sview *v)
{
    if (!v->released) {
        v->released = true;
        ++state().counters.viewsReleased;
    }
}
void dl_slist_release(dl_slist *) { ++state().counters.listsReleased; }

int64_t dl_sview_section_count(dl_sview *v) { return static_cast<int64_t>(v->list->sections.size()); }
void dl_sview_section_key(dl_sview *v, int64_t s, dl_value *out)
{
    out->kind = DL_NULL;
    if (const auto *sec = section(v, s))
        setInt(out, sec->key);
}
int32_t dl_sview_header_kind(dl_sview *v, int64_t s) { return section(v, s) ? dlfake::kHeaderKind : -1; }
int64_t dl_sview_item_count(dl_sview *v, int64_t s)
{
    const auto *sec = section(v, s);
    return sec ? static_cast<int64_t>(sec->items.size()) : 0;
}
dl_slot dl_sview_item_slot(dl_sview *v, int64_t s, int64_t i)
{
    return sectionItem(v, s, i) ? DL_SLOT_LOADED : DL_SLOT_NOT_LOADED;
}
int32_t dl_sview_item_kind(dl_sview *v, int64_t s, int64_t i) { return sectionItem(v, s, i) ? dlfake::kRowKind : -1; }
void dl_sview_item_key(dl_sview *v, int64_t s, int64_t i, dl_value *out)
{
    out->kind = DL_NULL;
    if (const int64_t *item = sectionItem(v, s, i))
        setInt(out, *item);
}
dl_lease *dl_sview_acquire_header(dl_sview *v, int64_t s)
{
    const auto *sec = section(v, s);
    return sec ? newLease(sec->key) : nullptr;
}
dl_lease *dl_sview_acquire_item(dl_sview *v, int64_t s, int64_t i)
{
    const int64_t *item = sectionItem(v, s, i);
    return item ? newLease(*item) : nullptr;
}
void dl_sview_request_item(dl_sview *, int64_t s, int64_t i) { state().requests.push_back({s, i}); }

} // extern "C"
