#include "deltalist/qt/SectionedDeltaListModel.h"

#include "Values.h"

#include <QQmlEngine>

#include <algorithm>
#include <limits>

namespace deltalist {

namespace {
int clampCount(int64_t n)
{
    return static_cast<int>(std::clamp<int64_t>(n, 0, std::numeric_limits<int>::max()));
}
} // namespace

SectionedDeltaListModel::SectionedDeltaListModel(dl_slist *source, QObject *parent)
    : LeasingListModel(parent)
    , m_source(source)
{
    collect();
}

SectionedDeltaListModel::SectionedDeltaListModel(dl_slist *source, ObjectFactory headerFactory,
                                                 ObjectFactory rowFactory, QObject *parent)
    : LeasingListModel(parent)
    , m_source(source)
    , m_headerFactory(std::move(headerFactory))
    , m_rowFactory(std::move(rowFactory))
{
    collect();
}

void SectionedDeltaListModel::collect()
{
    if (!m_source)
        return;
    static const dl_sectioned_callbacks callbacks = {
        &SectionedDeltaListModel::cbBegin,           &SectionedDeltaListModel::cbReload,
        &SectionedDeltaListModel::cbSectionsInserted, &SectionedDeltaListModel::cbSectionsRemoved,
        &SectionedDeltaListModel::cbSectionMoved,    &SectionedDeltaListModel::cbSectionUpdated,
        &SectionedDeltaListModel::cbItems,           &SectionedDeltaListModel::cbEnd,
        &SectionedDeltaListModel::cbFailed,
    };
    // The first delivery (a reload) may arrive before this returns, when m_view is not known yet: callbacks are
    // dropped until then and the reload is replayed below.
    m_view = dl_sectioned_collect(m_source, &callbacks, this);
    if (m_view && m_needsInitialReload) {
        m_needsInitialReload = false;
        m_inDelta = false;
        onReload();
    }
}

SectionedDeltaListModel::~SectionedDeltaListModel()
{
    m_destroying = true;  // callbacks and registry notifications are inert from here on
    if (m_view)
        Q_EMIT leasesAboutToBeReleased();  // rows release their leases while the view is still alive
    for (Section &s : m_sections)
        dispose(s);
    for (Section &s : m_staged)
        dispose(s);
    m_sections.clear();
    m_staged.clear();
    if (m_view) {
        dl_sview *v = m_view;
        m_view = nullptr;
        dl_sview_release(v);
    }
    if (m_source) {
        dl_slist_release(m_source);
        m_source = nullptr;
    }
}

// ---- model --------------------------------------------------------------------------------------------------

int SectionedDeltaListModel::rowCount(const QModelIndex &parent) const
{
    return parent.isValid() ? 0 : m_rows;
}

QHash<int, QByteArray> SectionedDeltaListModel::roleNames() const
{
    return {
        {KindRole, "kind"},
        {KeyRole, "key"},
        {LoadedRole, "loaded"},
        {RowRole, "row"},
        {SectionRole, "section"},
        {SectionIndexRole, "sectionIndex"},
    };
}

QVariant SectionedDeltaListModel::data(const QModelIndex &index, int role) const
{
    if (!m_view || !index.isValid() || index.parent().isValid() || index.row() < 0 || index.row() >= m_rows)
        return {};
    int item = 0;
    const int s = locate(index.row(), &item);
    if (s < 0)
        return {};
    if (item < 0) {  // the empty section row
        switch (role) {
        case KindRole: return int(EmptySectionKind);
        case LoadedRole: return true;
        case RowRole: return QVariant::fromValue<QObject *>(nullptr);
        case SectionRole: return m_sections[s].key.toString();
        case SectionIndexRole: return s;
        default: return {};
        }
    }
    switch (role) {
    case KindRole: return dl_sview_item_kind(m_view, s, item);
    case KeyRole: return rowKey(index.row());
    case LoadedRole: return dl_sview_item_slot(m_view, s, item) == DL_SLOT_LOADED;
    case RowRole: return QVariant::fromValue<QObject *>(rowForKey(rowKey(index.row())));
    case SectionRole: return m_sections[s].key.toString();
    case SectionIndexRole: return s;
    default: return {};
    }
}

int SectionedDeltaListModel::offsetOf(int section) const
{
    int64_t off = 0;
    const int n = std::min<int>(section, static_cast<int>(m_sections.size()));
    for (int i = 0; i < n; ++i)
        off += m_sections[i].span();
    return clampCount(off);
}

int SectionedDeltaListModel::locate(int row, int *item) const
{
    if (row < 0 || row >= m_rows)
        return -1;
    int rest = row;
    for (int s = 0; s < static_cast<int>(m_sections.size()); ++s) {
        const Section &sec = m_sections[s];
        if (rest < sec.span()) {
            if (item)
                *item = sec.emptyRow ? -1 : rest;
            return s;
        }
        rest -= sec.span();
    }
    return -1;
}

int SectionedDeltaListModel::sectionOfRow(int row) const { return locate(row, nullptr); }

int SectionedDeltaListModel::itemOfRow(int row) const
{
    int item = -1;
    return locate(row, &item) < 0 ? -1 : item;
}

int SectionedDeltaListModel::rowOf(int sectionIndex, int item) const
{
    if (sectionIndex < 0 || sectionIndex >= sectionCount() || item < 0 || item >= m_sections[sectionIndex].count)
        return -1;
    return offsetOf(sectionIndex) + item;
}

bool SectionedDeltaListModel::isRowLoaded(int row) const
{
    int item = 0;
    const int s = locate(row, &item);
    return m_view && s >= 0 && (item < 0 || dl_sview_item_slot(m_view, s, item) == DL_SLOT_LOADED);
}

int SectionedDeltaListModel::rowKind(int row) const
{
    int item = 0;
    const int s = locate(row, &item);
    if (!m_view || s < 0)
        return -1;
    return item < 0 ? int(EmptySectionKind) : dl_sview_item_kind(m_view, s, item);
}

QVariant SectionedDeltaListModel::rowKey(int row) const
{
    int item = 0;
    const int s = locate(row, &item);
    if (!m_view || s < 0 || item < 0)
        return {};
    return detail::readValue([&](dl_value *out) { dl_sview_item_key(m_view, s, item, out); });
}

dl_lease *SectionedDeltaListModel::acquireRow(int row)
{
    int item = 0;
    const int s = locate(row, &item);
    return m_view && s >= 0 && item >= 0 ? dl_sview_acquire_item(m_view, s, item) : nullptr;
}

void SectionedDeltaListModel::requestRow(int row)
{
    int item = 0;
    const int s = locate(row, &item);
    if (m_view && s >= 0 && item >= 0)
        dl_sview_request_item(m_view, s, item);
}

bool SectionedDeltaListModel::isEmptySectionRow(int row) const
{
    const int s = locate(row, nullptr);
    return s >= 0 && m_sections[s].emptyRow;
}

QObject *SectionedDeltaListModel::createRowObject(int kind, dl_handle *item)
{
    return m_rowFactory ? m_rowFactory(kind, item) : nullptr;
}

QObject *SectionedDeltaListModel::createHeaderObject(int kind, dl_handle *item)
{
    return m_headerFactory ? m_headerFactory(kind, item) : nullptr;
}

void SectionedDeltaListModel::setHeaderFactory(ObjectFactory factory)
{
    m_headerFactory = std::move(factory);
    for (Section &s : m_sections) {
        if (s.header)
            s.header->deleteLater();
        s.header = nullptr;
    }
    Q_EMIT headersChanged();
}

void SectionedDeltaListModel::setRowFactory(ObjectFactory factory) { m_rowFactory = std::move(factory); }

QObject *SectionedDeltaListModel::headerAt(int sectionIndex)
{
    if (m_destroying || sectionIndex < 0 || sectionIndex >= sectionCount())
        return nullptr;
    Section &s = m_sections[sectionIndex];
    if (!s.header && s.lease) {
        QObject *obj = createHeaderObject(s.headerKind, dl_lease_item(s.lease));
        if (obj) {
            QQmlEngine::setObjectOwnership(obj, QQmlEngine::CppOwnership);
            if (!obj->parent())
                obj->setParent(this);
        }
        // createHeaderObject is user code and could have changed the sections; re-find by index only if unchanged.
        if (sectionIndex < sectionCount() && &m_sections[sectionIndex] == &s)
            s.header = obj;
        else if (obj)
            obj->deleteLater();
        return s.header;
    }
    return s.header;
}

QObject *SectionedDeltaListModel::headerForSection(const QString &section)
{
    for (int i = 0; i < sectionCount(); ++i) {
        if (m_sections[i].key.toString() == section)
            return headerAt(i);
    }
    return nullptr;
}

int SectionedDeltaListModel::headerKind(int sectionIndex) const
{
    return sectionIndex >= 0 && sectionIndex < sectionCount() ? m_sections[sectionIndex].headerKind : -1;
}

QString SectionedDeltaListModel::sectionKey(int sectionIndex) const
{
    return sectionIndex >= 0 && sectionIndex < sectionCount() ? m_sections[sectionIndex].key.toString() : QString();
}

int SectionedDeltaListModel::itemCount(int sectionIndex) const
{
    return sectionIndex >= 0 && sectionIndex < sectionCount() ? m_sections[sectionIndex].count : 0;
}

void SectionedDeltaListModel::requestMore(int sectionIndex)
{
    if (m_view && sectionIndex >= 0 && sectionIndex < sectionCount())
        dl_sview_request_item(m_view, sectionIndex, dl_sview_item_count(m_view, sectionIndex));
}

// ---- helpers ------------------------------------------------------------------------------------------------

SectionedDeltaListModel::Section SectionedDeltaListModel::readSection(int64_t s)
{
    Section sec;
    sec.key = detail::readValue([&](dl_value *out) { dl_sview_section_key(m_view, s, out); });
    sec.count = clampCount(dl_sview_item_count(m_view, s));
    sec.emptyRow = sec.count == 0;
    sec.headerKind = dl_sview_header_kind(m_view, s);
    sec.lease = dl_sview_acquire_header(m_view, s);
    return sec;
}

void SectionedDeltaListModel::dispose(Section &s)
{
    if (s.header) {
        s.header->deleteLater();
        s.header = nullptr;
    }
    if (s.lease) {
        dl_lease_release(s.lease);
        s.lease = nullptr;
    }
}

bool SectionedDeltaListModel::ready()
{
    if (m_destroying)
        return false;
    if (!m_view) {  // delivered from inside dl_sectioned_collect
        m_needsInitialReload = true;
        return false;
    }
    return true;
}

void SectionedDeltaListModel::settle(const QPointer<SectionedDeltaListModel> &self)
{
    if (!self || m_inDelta)
        return;
    if (m_rows != m_notifiedRows) {
        m_notifiedRows = m_rows;
        Q_EMIT countChanged();
        if (!self)
            return;
    }
    Q_EMIT deltaApplied();
}

void SectionedDeltaListModel::emitSectionIndexChanged(int firstSection, int lastSection)
{
    lastSection = std::min(lastSection, sectionCount() - 1);
    if (firstSection < 0 || firstSection > lastSection)
        return;
    const int first = offsetOf(firstSection);
    const int end = offsetOf(lastSection + 1);  // exclusive
    if (end > first)
        Q_EMIT dataChanged(index(first), index(end - 1), {SectionIndexRole});
}

// Replaces everything from the view. The new header leases are acquired before the old ones are released.
void SectionedDeltaListModel::resync()
{
    QPointer<SectionedDeltaListModel> self(this);
    m_staged.clear();
    if (m_view) {
        const int64_t n = dl_sview_section_count(m_view);
        m_staged.reserve(static_cast<size_t>(n));
        for (int64_t s = 0; s < n; ++s)
            m_staged.push_back(readSection(s));
    }
    beginResetModel();
    if (!self)
        return;  // the destructor released m_sections and m_staged
    m_sections.swap(m_staged);
    int64_t rows = 0;
    for (const Section &s : m_sections)
        rows += s.span();
    m_rows = clampCount(rows);
    endResetModel();
    if (!self)
        return;
    std::vector<Section> old;
    old.swap(m_staged);
    for (Section &s : old)
        dispose(s);
    Q_EMIT headersChanged();
}

// ---- callbacks ----------------------------------------------------------------------------------------------

void SectionedDeltaListModel::cbBegin(void *ctx) { static_cast<SectionedDeltaListModel *>(ctx)->onBegin(); }
void SectionedDeltaListModel::cbReload(void *ctx) { static_cast<SectionedDeltaListModel *>(ctx)->onReload(); }
void SectionedDeltaListModel::cbSectionsInserted(void *ctx, int64_t i, int64_t n)
{
    static_cast<SectionedDeltaListModel *>(ctx)->onSectionsInserted(i, n);
}
void SectionedDeltaListModel::cbSectionsRemoved(void *ctx, int64_t i, int64_t n)
{
    static_cast<SectionedDeltaListModel *>(ctx)->onSectionsRemoved(i, n);
}
void SectionedDeltaListModel::cbSectionMoved(void *ctx, int64_t f, int64_t t)
{
    static_cast<SectionedDeltaListModel *>(ctx)->onSectionMoved(f, t);
}
void SectionedDeltaListModel::cbSectionUpdated(void *ctx, int64_t i)
{
    static_cast<SectionedDeltaListModel *>(ctx)->onSectionUpdated(i);
}
void SectionedDeltaListModel::cbItems(void *ctx, int64_t s, int32_t op, int64_t a, int64_t b)
{
    static_cast<SectionedDeltaListModel *>(ctx)->onItems(s, op, a, b);
}
void SectionedDeltaListModel::cbEnd(void *ctx) { static_cast<SectionedDeltaListModel *>(ctx)->onEnd(); }
void SectionedDeltaListModel::cbFailed(void *ctx, dl_error *e) { static_cast<SectionedDeltaListModel *>(ctx)->onFailed(e); }

void SectionedDeltaListModel::onBegin()
{
    if (ready())
        m_inDelta = true;
}

void SectionedDeltaListModel::onEnd()
{
    if (!ready())
        return;
    QPointer<SectionedDeltaListModel> self(this);
    m_inDelta = false;
    settle(self);
}

void SectionedDeltaListModel::onReload()
{
    if (!ready())
        return;
    QPointer<SectionedDeltaListModel> self(this);
    resync();
    settle(self);
}

void SectionedDeltaListModel::onSectionsInserted(int64_t index, int64_t n)
{
    if (!ready() || n <= 0)
        return;
    QPointer<SectionedDeltaListModel> self(this);
    if (index < 0 || index > sectionCount() || index + n > dl_sview_section_count(m_view)) {
        resync();
        settle(self);
        return;
    }
    m_staged.clear();
    int64_t rows = 0;
    for (int64_t k = 0; k < n; ++k) {
        m_staged.push_back(readSection(index + k));
        rows += m_staged.back().span();
    }
    const int off = offsetOf(static_cast<int>(index));
    const int added = clampCount(rows);  // at least n: every section has a row
    beginInsertRows({}, off, off + added - 1);
    if (!self)
        return;
    m_sections.insert(m_sections.begin() + index, std::make_move_iterator(m_staged.begin()),
                      std::make_move_iterator(m_staged.end()));
    m_staged.clear();
    m_rows += added;
    endInsertRows();
    if (!self)
        return;
    emitSectionIndexChanged(static_cast<int>(index + n), sectionCount() - 1);  // later sections moved down
    if (!self)
        return;
    Q_EMIT headersChanged();
    if (!self)
        return;
    settle(self);
}

void SectionedDeltaListModel::onSectionsRemoved(int64_t index, int64_t n)
{
    if (!ready() || n <= 0)
        return;
    QPointer<SectionedDeltaListModel> self(this);
    if (index < 0 || index + n > sectionCount()) {
        resync();
        settle(self);
        return;
    }
    const int off = offsetOf(static_cast<int>(index));
    int64_t rows = 0;
    for (int64_t k = 0; k < n; ++k)
        rows += m_sections[index + k].span();
    const int removed = clampCount(rows);
    beginRemoveRows({}, off, off + removed - 1);
    if (!self)
        return;
    // Park the removed sections in m_staged so the destructor still finds their leases if a slot deletes the model.
    m_staged.assign(std::make_move_iterator(m_sections.begin() + index),
                    std::make_move_iterator(m_sections.begin() + index + n));
    m_sections.erase(m_sections.begin() + index, m_sections.begin() + index + n);
    m_rows -= removed;
    endRemoveRows();
    if (!self)
        return;
    std::vector<Section> gone;
    gone.swap(m_staged);
    for (Section &s : gone)
        dispose(s);
    emitSectionIndexChanged(static_cast<int>(index), sectionCount() - 1);
    if (!self)
        return;
    Q_EMIT headersChanged();
    if (!self)
        return;
    settle(self);
}

void SectionedDeltaListModel::onSectionMoved(int64_t from, int64_t to)
{
    if (!ready())
        return;
    QPointer<SectionedDeltaListModel> self(this);
    const int n = sectionCount();
    if (from < 0 || from >= n || to < 0 || to >= n) {
        resync();
        settle(self);
        return;
    }
    if (from == to) {
        settle(self);
        return;
    }
    const int f = static_cast<int>(from);
    const int t = static_cast<int>(to);
    const int first = offsetOf(f);
    const int last = first + m_sections[f].span() - 1;
    // Qt's destination is in coordinates before the move: the row after the section's new neighbour.
    const int dest = t > f ? offsetOf(t + 1) : offsetOf(t);
    const bool rowsMove = !(dest >= first && dest <= last + 1);  // else the rows keep their positions
    auto moveBookkeeping = [&] {
        Section moved = std::move(m_sections[f]);
        m_sections.erase(m_sections.begin() + f);
        m_sections.insert(m_sections.begin() + t, std::move(moved));
    };
    if (rowsMove) {
        const bool ok = beginMoveRows({}, first, last, {}, dest);
        if (!self)
            return;
        if (!ok) {
            resync();  // rejected by Qt: resynchronize
            settle(self);
            return;
        }
        moveBookkeeping();
        endMoveRows();
    } else {
        moveBookkeeping();
    }
    if (!self)
        return;
    // `section` is unchanged for every row but `sectionIndex` shifted for the sections the move passed over.
    emitSectionIndexChanged(std::min(f, t), std::max(f, t));
    if (!self)
        return;
    Q_EMIT headersChanged();
    if (!self)
        return;
    settle(self);
}

void SectionedDeltaListModel::onSectionUpdated(int64_t index)
{
    if (!ready())
        return;
    QPointer<SectionedDeltaListModel> self(this);
    if (index < 0 || index >= sectionCount() || index >= dl_sview_section_count(m_view)) {
        resync();
        settle(self);
        return;
    }
    const int s = static_cast<int>(index);
    // Header: acquire the successor lease before releasing the old one.
    Section fresh = readSection(s);
    Section &sec = m_sections[s];
    std::swap(sec.lease, fresh.lease);
    std::swap(sec.header, fresh.header);  // fresh now owns the old lease and object
    sec.key = fresh.key;
    sec.headerKind = fresh.headerKind;
    dispose(fresh);
    const int oldCount = sec.count;
    const int newCount = fresh.count;
    const int off = offsetOf(s);
    const QList<int> rowRoles{KindRole, KeyRole, LoadedRole, RowRole, SectionRole, SectionIndexRole};
    if (oldCount == 0 && newCount > 0) {
        if (!fillEmptySection(s, newCount, self))
            return;
    } else if (oldCount > 0 && newCount == 0) {
        if (!emptySection(s, self))
            return;
    } else if (oldCount == 0) {  // still empty: the header changed
        Q_EMIT dataChanged(this->index(off), this->index(off), {KindRole, SectionRole, SectionIndexRole});
    } else {
        // Rows: keep the common prefix in place (paging only appends), add or drop the tail, then refresh what stays.
        if (newCount > oldCount) {
            beginInsertRows({}, off + oldCount, off + newCount - 1);
            if (!self)
                return;
            m_sections[s].count = newCount;
            m_rows += newCount - oldCount;
            endInsertRows();
        } else if (newCount < oldCount) {
            beginRemoveRows({}, off + newCount, off + oldCount - 1);
            if (!self)
                return;
            m_sections[s].count = newCount;
            m_rows -= oldCount - newCount;
            endRemoveRows();
        }
        if (!self)
            return;
        Q_EMIT dataChanged(this->index(off), this->index(off + std::min(oldCount, newCount) - 1), rowRoles);
    }
    if (!self)
        return;
    Q_EMIT headersChanged();
    if (!self)
        return;
    settle(self);
}

void SectionedDeltaListModel::onItems(int64_t section, int32_t op, int64_t a, int64_t b)
{
    if (!ready())
        return;
    QPointer<SectionedDeltaListModel> self(this);
    if (section < 0 || section >= sectionCount()) {
        resync();
        settle(self);
        return;
    }
    const int s = static_cast<int>(section);
    const int count = m_sections[s].count;
    const int off = offsetOf(s);
    bool ok = true;
    switch (op) {
    case DL_ITEMS_INSERT:
        if (b <= 0)
            break;
        if (a < 0 || a > count || static_cast<int64_t>(m_rows) + b > std::numeric_limits<int>::max()) {
            ok = false;
            break;
        }
        if (count == 0) {
            if (!fillEmptySection(s, static_cast<int>(b), self))
                return;
            break;
        }
        beginInsertRows({}, off + static_cast<int>(a), off + static_cast<int>(a + b - 1));
        if (!self)
            return;
        m_sections[s].count += static_cast<int>(b);
        m_rows += static_cast<int>(b);
        endInsertRows();
        break;
    case DL_ITEMS_REMOVE:
        if (b <= 0)
            break;
        if (a < 0 || a + b > count) {
            ok = false;
            break;
        }
        if (b == count) {
            if (!emptySection(s, self))
                return;
            break;
        }
        beginRemoveRows({}, off + static_cast<int>(a), off + static_cast<int>(a + b - 1));
        if (!self)
            return;
        m_sections[s].count -= static_cast<int>(b);
        m_rows -= static_cast<int>(b);
        endRemoveRows();
        break;
    case DL_ITEMS_MOVE:
        if (a < 0 || a >= count || b < 0 || b >= count) {
            ok = false;
            break;
        }
        if (a == b)
            break;
        {
            // Qt's destination is in coordinates before the move: after `to` when moving down.
            const int dest = static_cast<int>(b > a ? b + 1 : b);
            const bool moved = beginMoveRows({}, off + static_cast<int>(a), off + static_cast<int>(a), {}, off + dest);
            if (!self)
                return;
            if (moved)
                endMoveRows();  // the counts do not change
            else
                ok = false;
        }
        break;
    case DL_ITEMS_UPDATE: {
        const int64_t first = std::max<int64_t>(a, 0);
        const int64_t last = std::min<int64_t>(a + b - 1, static_cast<int64_t>(count) - 1);
        if (b > 0 && first <= last)
            Q_EMIT dataChanged(this->index(off + static_cast<int>(first)), this->index(off + static_cast<int>(last)),
                           {KindRole, KeyRole, LoadedRole, RowRole, SectionRole, SectionIndexRole});
        break;
    }
    default: ok = false; break;
    }
    if (!self)
        return;
    if (!ok)
        resync();  // inconsistent delta, or Qt rejected the move
    settle(self);
}

bool SectionedDeltaListModel::fillEmptySection(int section, int count, const QPointer<SectionedDeltaListModel> &self)
{
    const int off = offsetOf(section);
    beginRemoveRows({}, off, off);
    if (!self)
        return false;
    m_sections[section].emptyRow = false;
    --m_rows;
    endRemoveRows();
    if (!self)
        return false;
    beginInsertRows({}, off, off + count - 1);
    if (!self)
        return false;
    m_sections[section].count = count;
    m_rows += count;
    endInsertRows();
    return !self.isNull();
}

bool SectionedDeltaListModel::emptySection(int section, const QPointer<SectionedDeltaListModel> &self)
{
    const int off = offsetOf(section);
    const int count = m_sections[section].count;
    beginRemoveRows({}, off, off + count - 1);
    if (!self)
        return false;
    m_sections[section].count = 0;
    m_rows -= count;
    endRemoveRows();
    if (!self)
        return false;
    beginInsertRows({}, off, off);
    if (!self)
        return false;
    m_sections[section].emptyRow = true;
    ++m_rows;
    endInsertRows();
    return !self.isNull();
}

void SectionedDeltaListModel::onFailed(dl_error *error)
{
    if (!error)
        return;
    const QString message = QString::fromUtf8(dl_error_message(error));
    const int code = dl_error_kind(error);
    dl_error_release(error);  // owned by the callee; release before emitting (a slot may delete the model)
    if (!m_destroying)
        Q_EMIT failed(message, code);
}

} // namespace deltalist
