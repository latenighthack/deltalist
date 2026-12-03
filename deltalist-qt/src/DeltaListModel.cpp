#include "deltalist/qt/DeltaListModel.h"

#include "Values.h"

#include <algorithm>
#include <limits>

namespace deltalist {

namespace {
int clampCount(int64_t n)
{
    return static_cast<int>(std::clamp<int64_t>(n, 0, std::numeric_limits<int>::max()));
}
} // namespace

DeltaListModel::DeltaListModel(dl_list *source, QObject *parent)
    : QAbstractListModel(parent)
    , m_source(source)
{
    if (!m_source)
        return;
    static const dl_list_callbacks callbacks = {
        &DeltaListModel::cbBegin,  &DeltaListModel::cbReload, &DeltaListModel::cbInsert, &DeltaListModel::cbRemove,
        &DeltaListModel::cbMove,   &DeltaListModel::cbUpdate, &DeltaListModel::cbEnd,    &DeltaListModel::cbFailed,
    };
    // The first delivery (a reload) may arrive before this returns; m_view is still null then.
    m_view = dl_list_collect(m_source, &callbacks, this);
}

DeltaListModel::~DeltaListModel()
{
    m_destroying = true;
    if (m_view) {
        dl_view *v = m_view;
        m_view = nullptr;
        dl_view_release(v);  // stops callbacks before returning (also when called from inside one)
    }
    if (m_source) {
        dl_list_release(m_source);
        m_source = nullptr;
    }
}

int DeltaListModel::rowCount(const QModelIndex &parent) const
{
    return parent.isValid() ? 0 : m_count;
}

QVariant DeltaListModel::data(const QModelIndex &index, int role) const
{
    if (!m_view || !index.isValid() || index.parent().isValid() || index.row() < 0 || index.row() >= m_count)
        return {};
    const int64_t i = index.row();
    switch (role) {
    case KindRole: return dl_view_kind(m_view, i);
    case KeyRole: return detail::readValue([&](dl_value *out) { dl_view_key(m_view, i, out); });
    case LoadedRole: return dl_view_slot(m_view, i) == DL_SLOT_LOADED;
    case RowRole: {
        const QVariant key = detail::readValue([&](dl_value *out) { dl_view_key(m_view, i, out); });
        return QVariant::fromValue<QObject *>(rowForKey(key));
    }
    default: return {};
    }
}

QHash<int, QByteArray> DeltaListModel::roleNames() const
{
    return {
        {KindRole, "kind"},
        {KeyRole, "key"},
        {LoadedRole, "loaded"},
        {RowRole, "row"},
    };
}

void DeltaListModel::requestVisible(int first, int last)
{
    if (m_view)
        dl_view_visible_range(m_view, first, last);
}

void DeltaListModel::request(int index)
{
    if (m_view)
        dl_view_request(m_view, index);
}

void DeltaListModel::registerRow(const QVariant &key, QObject *rowObject)
{
    const QString token = detail::keyToken(key);
    if (token.isEmpty() || !rowObject)
        return;
    m_rows.insert(token, rowObject);  // QMultiHash returns the most recently inserted first
    Q_EMIT rowRegistryChanged(key);
}

void DeltaListModel::unregisterRow(const QVariant &key, QObject *rowObject)
{
    const QString token = detail::keyToken(key);
    if (token.isEmpty())
        return;
    if (m_rows.remove(token, QPointer<QObject>(rowObject)) > 0 && !m_destroying)
        Q_EMIT rowRegistryChanged(key);
}

QObject *DeltaListModel::rowForKey(const QVariant &key) const
{
    const QString token = detail::keyToken(key);
    if (token.isEmpty())
        return nullptr;
    for (auto it = m_rows.constFind(token); it != m_rows.cend() && it.key() == token; ++it) {
        if (it.value())
            return it.value();
    }
    return nullptr;
}

// ---- callbacks ------------------------------------------------------------------------------------------------

void DeltaListModel::cbBegin(void *ctx) { static_cast<DeltaListModel *>(ctx)->onBegin(); }
void DeltaListModel::cbReload(void *ctx, int64_t c) { static_cast<DeltaListModel *>(ctx)->onReload(c); }
void DeltaListModel::cbInsert(void *ctx, int64_t i, int64_t n) { static_cast<DeltaListModel *>(ctx)->onInsert(i, n); }
void DeltaListModel::cbRemove(void *ctx, int64_t i, int64_t n) { static_cast<DeltaListModel *>(ctx)->onRemove(i, n); }
void DeltaListModel::cbMove(void *ctx, int64_t f, int64_t t) { static_cast<DeltaListModel *>(ctx)->onMove(f, t); }
void DeltaListModel::cbUpdate(void *ctx, int64_t i, int64_t n) { static_cast<DeltaListModel *>(ctx)->onUpdate(i, n); }
void DeltaListModel::cbEnd(void *ctx) { static_cast<DeltaListModel *>(ctx)->onEnd(); }
void DeltaListModel::cbFailed(void *ctx, dl_error *e) { static_cast<DeltaListModel *>(ctx)->onFailed(e); }

void DeltaListModel::onBegin()
{
    if (!m_destroying)
        m_inDelta = true;
}

// Emits countChanged / deltaApplied once the model is idle (outside begin/end). Every handler calls it last.
void DeltaListModel::settle(const QPointer<DeltaListModel> &self)
{
    if (!self || m_inDelta)
        return;
    if (m_count != m_notifiedCount) {
        m_notifiedCount = m_count;
        Q_EMIT countChanged();
        if (!self)
            return;
    }
    Q_EMIT deltaApplied();
}

void DeltaListModel::resetTo(int64_t count)
{
    // Always a full reset, even when the count is unchanged: the rows may all be different.
    QPointer<DeltaListModel> self(this);
    beginResetModel();
    if (!self)
        return;
    m_count = clampCount(count);
    endResetModel();
}

void DeltaListModel::onReload(int64_t count)
{
    if (m_destroying)
        return;
    QPointer<DeltaListModel> self(this);
    resetTo(count);
    settle(self);
}

void DeltaListModel::onInsert(int64_t index, int64_t n)
{
    if (m_destroying || n <= 0)
        return;
    QPointer<DeltaListModel> self(this);
    if (index < 0 || index > m_count || m_count + n > std::numeric_limits<int>::max()) {
        resetTo(m_view ? dl_view_count(m_view) : 0);  // inconsistent delta: resynchronize
    } else {
        beginInsertRows({}, static_cast<int>(index), static_cast<int>(index + n - 1));
        if (!self)
            return;
        m_count += static_cast<int>(n);
        endInsertRows();
    }
    settle(self);
}

void DeltaListModel::onRemove(int64_t index, int64_t n)
{
    if (m_destroying || n <= 0)
        return;
    QPointer<DeltaListModel> self(this);
    if (index < 0 || index + n > m_count) {
        resetTo(m_view ? dl_view_count(m_view) : 0);
    } else {
        beginRemoveRows({}, static_cast<int>(index), static_cast<int>(index + n - 1));
        if (!self)
            return;
        m_count -= static_cast<int>(n);
        endRemoveRows();
    }
    settle(self);
}

void DeltaListModel::onMove(int64_t from, int64_t to)
{
    if (m_destroying)
        return;
    if (from == to && from >= 0 && from < m_count) {  // no-op for Qt (and for the list)
        QPointer<DeltaListModel> self(this);
        settle(self);
        return;
    }
    QPointer<DeltaListModel> self(this);
    bool done = false;
    if (from >= 0 && from < m_count && to >= 0 && to < m_count) {
        // Qt's destination is in coordinates before the move: after `to` when moving down.
        const int dest = static_cast<int>(to > from ? to + 1 : to);
        if (beginMoveRows({}, static_cast<int>(from), static_cast<int>(from), {}, dest)) {
            if (!self)
                return;
            endMoveRows();  // the count does not change
            done = true;
        }
    }
    if (!self)
        return;
    if (!done)
        resetTo(m_view ? dl_view_count(m_view) : 0);  // out of range or rejected by Qt: resynchronize
    settle(self);
}

void DeltaListModel::onUpdate(int64_t index, int64_t n)
{
    if (m_destroying || n <= 0)
        return;
    QPointer<DeltaListModel> self(this);
    const int64_t first = std::max<int64_t>(index, 0);
    const int64_t last = std::min<int64_t>(index + n - 1, static_cast<int64_t>(m_count) - 1);
    if (first <= last)
        Q_EMIT dataChanged(this->index(static_cast<int>(first)), this->index(static_cast<int>(last)));
    settle(self);
}

void DeltaListModel::onEnd()
{
    if (m_destroying)
        return;
    QPointer<DeltaListModel> self(this);
    m_inDelta = false;
    settle(self);
}

void DeltaListModel::onFailed(dl_error *error)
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
