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
        connect(model, &LeasingListModel::countChanged, this, &DeltaListRow::sync);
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
    if (!m_complete)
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
    if (inRange)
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
