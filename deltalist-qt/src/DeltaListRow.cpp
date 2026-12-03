#include "deltalist/qt/DeltaListRow.h"

#include "Values.h"

#include <QQmlEngine>
#include <QQmlContext>
#include <QQmlProperty>
#include <QtGui/qaccessible.h>
#include <atomic>

namespace deltalist {

namespace {
std::atomic<int> g_liveLeases{0};

// The attached object a view puts on a delegate root (QQuickListViewAttached, QQuickTableViewAttached, ...). Those
// types are private, so it is recognised among the item's children by its signals and class name.
bool isViewAttached(const QObject *o)
{
    if (!o || qobject_cast<const QQuickItem *>(o))
        return false;
    const QMetaObject *mo = o->metaObject();
    return mo->indexOfSignal("pooled()") >= 0 && mo->indexOfSignal("reused()") >= 0
        && QByteArray(mo->className()).endsWith("Attached");
}

bool sameKey(const QVariant &a, const QVariant &b)
{
    return detail::keyToken(a) == detail::keyToken(b);
}
} // namespace

DeltaListRow::DeltaListRow(QQuickItem *parent)
    : QQuickItem(parent)
{
}

DeltaListRow::~DeltaListRow()
{
    // The model's leasesAboutToBeReleased already emptied us if it is being destroyed; a QPointer-null model means
    // its view (and every lease) is gone, so only the bookkeeping remains.
    Held h = takeHeld();
    discard(std::move(h));
}

int DeltaListRow::liveLeases()
{
    return g_liveLeases.load();
}

DeltaListRow::Held DeltaListRow::takeHeld()
{
    Held h;
    h.lease = std::exchange(m_lease, nullptr);
    h.value = m_value;
    h.key = std::exchange(m_key, QVariant());
    h.kind = std::exchange(m_kind, -1);
    m_value = nullptr;
    return h;
}

void DeltaListRow::adopt(Held &&h)
{
    m_lease = h.lease;
    m_value = h.value;
    m_key = h.key;
    m_kind = h.kind;
    if (m_model && m_value)
        m_model->registerRow(m_key, m_value, m_index);
}

void DeltaListRow::discard(Held &&h)
{
    if (h.value && m_model)
        m_model->unregisterRow(h.key, h.value, m_index);
    if (h.lease) {
        if (m_model)
            dl_lease_release(h.lease);
        g_liveLeases.fetch_sub(1);
    }
    if (h.value)
        h.value->deleteLater();
}

void DeltaListRow::emitChanges(const Held &before)
{
    const bool wasLoaded = before.lease != nullptr;
    if (before.value.data() != m_value.data())
        Q_EMIT valueChanged();
    if (!sameKey(before.key, m_key) || before.key.isValid() != m_key.isValid())
        Q_EMIT keyChanged();
    if (before.kind != m_kind)
        Q_EMIT kindChanged();
    if (wasLoaded != (m_lease != nullptr))
        Q_EMIT loadedChanged();
}

void DeltaListRow::setModel(LeasingListModel *model)
{
    if (m_model == model)
        return;
    // Leases belong to the old model's view: release them there before switching.
    Held old = takeHeld();
    LeasingListModel *oldModel = m_model;
    if (oldModel) {
        oldModel->disconnect(this);
        discard(Held(old));
    }
    m_model = model;
    if (model) {
        connect(model, &LeasingListModel::deltaApplied, this, &DeltaListRow::sync);
        connect(model, &LeasingListModel::countChanged, this, &DeltaListRow::countChanged);
        connect(model, &LeasingListModel::leasesAboutToBeReleased, this, &DeltaListRow::onLeasesAboutToBeReleased);
    }
    Q_EMIT modelChanged();
    Q_EMIT countChanged();
    emitChanges(old);
    sync();
}

void DeltaListRow::setIndex(int index)
{
    if (m_index == index)
        return;
    m_index = index;
    Q_EMIT indexChanged();
    sync();
}

void DeltaListRow::componentComplete()
{
    QQuickItem::componentComplete();
    m_complete = true;
    applyAccessibleDefault();
    watchViewPools();  // before the first sync, so that a later pooled() is never missed
    sync();
}

void DeltaListRow::itemChange(ItemChange change, const ItemChangeData &data)
{
    QQuickItem::itemChange(change, data);
    if (change == ItemParentHasChanged && m_complete)
        watchViewPools();
}

void DeltaListRow::watchViewPools()
{
    for (const auto &item : std::as_const(m_watchedItems)) {
        if (item && item != this)
            disconnect(item, &QQuickItem::parentChanged, this, &DeltaListRow::watchViewPools);
    }
    m_watchedItems.clear();

    // Every ancestor, not just the nearest delegate: a row in a nested view is also pooled with the outer delegate.
    QList<QPointer<QObject>> found;
    for (QQuickItem *item = this; item; item = item->parentItem()) {
        m_watchedItems.append(item);
        if (item != this)  // our own reparenting arrives through itemChange
            connect(item, &QQuickItem::parentChanged, this, &DeltaListRow::watchViewPools);
        for (QObject *child : item->children()) {
            if (isViewAttached(child))
                found.append(child);
        }
    }

    for (const auto &old : std::as_const(m_viewAttached)) {
        if (!old || found.contains(old))
            continue;
        if (m_pooledBy.contains(old))
            found.append(old);  // keep listening until its reused()
        else
            old->disconnect(this);
    }
    for (const auto &attached : std::as_const(found)) {
        if (m_viewAttached.contains(attached))
            continue;
        connect(attached, SIGNAL(pooled()), this, SLOT(onViewPooled()));
        connect(attached, SIGNAL(reused()), this, SLOT(onViewReused()));
        connect(attached, &QObject::destroyed, this, [this](QObject *o) { m_pooledBy.remove(o); });
    }
    m_viewAttached = found;
}

void DeltaListRow::onViewPooled()
{
    m_pooledBy.insert(sender());
    Held old = takeHeld();
    if (!old.lease && !old.value)
        return;
    discard(Held(old));
    emitChanges(old);
}

void DeltaListRow::onViewReused()
{
    if (m_pooledBy.remove(sender()) && !pooled())
        sync();
}

void DeltaListRow::onLeasesAboutToBeReleased()
{
    Held old = takeHeld();
    discard(Held(old));  // the model is still alive here, so the lease is released before the view goes
    LeasingListModel *model = m_model;
    m_model = nullptr;
    if (model)
        model->disconnect(this);
    Q_EMIT modelChanged();
    Q_EMIT countChanged();
    emitChanges(old);
}

void DeltaListRow::sync()
{
    if (!m_complete || pooled())
        return;
    if (m_syncing) {  // a signal emitted by doSync changed index/model again
        m_resync = true;
        return;
    }
    m_syncing = true;
    QPointer<DeltaListRow> self(this);
    int guard = 0;
    do {
        m_resync = false;
        doSync();
        if (!self)
            return;
    } while (m_resync && ++guard < 8);
    m_syncing = false;
}

void DeltaListRow::doSync()
{
    if (pooled())  // pooled by a signal handler during the previous pass
        return;
    LeasingListModel *model = m_model;
    const bool inRange = model && m_index >= 0 && m_index < model->count();

    if (inRange && model->isRowLoaded(m_index)) {
        const QVariant key = model->rowKey(m_index);
        if (m_lease && sameKey(key, m_key))
            return;  // same item (a move): keep the lease and the row object
        const int kind = model->rowKind(m_index);
        dl_lease *lease = model->acquireRow(m_index);  // successor first, then release the previous lease
        if (lease) {
            g_liveLeases.fetch_add(1);
            QObject *obj = model->createRowObject(kind, dl_lease_item(lease));
            if (obj)
                QQmlEngine::setObjectOwnership(obj, QQmlEngine::CppOwnership);
            Held before = takeHeld();
            Held next;
            next.lease = lease;
            next.value = obj;
            next.key = key;
            next.kind = kind;
            adopt(std::move(next));
            discard(Held(before));
            emitChanges(before);
            return;
        }
    }

    // Unloaded, out of range, or no model: show nothing.
    Held before = takeHeld();
    const bool changed = before.lease || before.value;
    discard(Held(before));
    if (changed)
        emitChanges(before);
    if (inRange && !pooled())
        model->requestRow(m_index);
}

void DeltaListRow::applyAccessibleDefault()
{
    // The delegate item is our parent. Accessible.role reads NoRole when the delegate set none.
    QQuickItem *delegate = parentItem();
    if (!delegate)
        return;
    QQmlProperty role(delegate, QStringLiteral("Accessible.role"), qmlContext(this));
    if (!role.isValid() || !role.isWritable())
        return;
    if (role.read().toInt() == static_cast<int>(QAccessible::NoRole))
        role.write(QVariant::fromValue(QAccessible::ListItem));
}

} // namespace deltalist
