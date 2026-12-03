#pragma once

#include "deltalist/qt/LeasingListModel.h"

#include <QPointer>
#include <QQuickItem>
#include <QSet>
#include <QVariant>
#include <QtQml/qqmlregistration.h>
#include <deltalist.h>

namespace deltalist {

/*
 * Holds the lease for one mounted row. Every delegate that shows an item contains one:
 *
 *     DeltaListRow { id: lease; model: ListView.view.model; index: parent.index }
 *     Label { text: lease.value ? lease.value.title : "" }
 *
 * Once the component is complete the row syncs on: index change, model change, the model's deltaApplied and
 * countChanged. A sync reads rowKey(index):
 *  - loaded and the key equals the held key: the lease and the value are kept (this is what a move does);
 *  - loaded and the key differs (or nothing is held): the new lease is acquired and its value built first, then the
 *    old lease is released and the old value deleteLater()'d;
 *  - unloaded (or index out of range): the held lease is released, value becomes null, and an in-range slot is
 *    requested (requestRow) now and again after each delta that leaves it unloaded.
 *
 * Row objects come from LeasingListModel::createRowObject, are C++-owned and deleted with deleteLater() when the
 * lease is released. The model's leasesAboutToBeReleased makes the row release everything and forget the model.
 *
 * View reuse pools (reuseItems) need no wiring. While the delegate is pooled the row holds nothing: pooled releases
 * the lease and drops the row object (value becomes null), and index changes and deltas are ignored. reused syncs
 * again. Nothing is held at that point, so the successor-before-release order only concerns a mounted row that takes
 * a different item. The signals are found on the view's attached object (ListView, GridView, TableView, PathView) of
 * this item or any ancestor.
 * UI thread only.
 */
class DeltaListRow : public QQuickItem
{
    Q_OBJECT
    QML_ELEMENT
    Q_PROPERTY(deltalist::LeasingListModel *model READ model WRITE setModel NOTIFY modelChanged FINAL)
    Q_PROPERTY(int index READ index WRITE setIndex NOTIFY indexChanged FINAL)
    Q_PROPERTY(QObject *value READ value NOTIFY valueChanged FINAL)
    Q_PROPERTY(QVariant key READ key NOTIFY keyChanged FINAL)
    Q_PROPERTY(int kind READ kind NOTIFY kindChanged FINAL)
    Q_PROPERTY(bool loaded READ loaded NOTIFY loadedChanged FINAL)
    Q_PROPERTY(int count READ count NOTIFY countChanged FINAL)
public:
    explicit DeltaListRow(QQuickItem *parent = nullptr);
    ~DeltaListRow() override;

    LeasingListModel *model() const { return m_model; }
    void setModel(LeasingListModel *model);
    int index() const { return m_index; }
    void setIndex(int index);
    QObject *value() const { return m_value; }
    QVariant key() const { return m_key; }
    int kind() const { return m_kind; }
    bool loaded() const { return m_lease != nullptr; }
    int count() const { return m_model ? m_model->count() : 0; }

    // Number of leases currently held by DeltaListRows (test hook: assert "leaves no leases").
    static int liveLeases();

Q_SIGNALS:
    void modelChanged();
    void indexChanged();
    void valueChanged();
    void keyChanged();
    void kindChanged();
    void loadedChanged();
    void countChanged();

protected:
    void componentComplete() override;
    void itemChange(ItemChange change, const ItemChangeData &data) override;

private Q_SLOTS:  // connected by name: the view attached types are private Qt API
    void onViewPooled();
    void onViewReused();

private:
    struct Held {
        dl_lease *lease = nullptr;
        QPointer<QObject> value;
        QVariant key;
        int kind = -1;
    };

    void sync();
    void doSync();
    Held takeHeld();                  // empties the held state without emitting
    void adopt(Held &&h);             // installs a held state and registers its value
    void discard(Held &&h);           // unregisters, releases the lease, deleteLater()s the value
    void emitChanges(const Held &before);
    void applyAccessibleDefault();
    void onLeasesAboutToBeReleased();
    void watchViewPools();            // (re)connects to the pooled()/reused() of the ancestors' view attached objects
    bool pooled() const { return !m_pooledBy.isEmpty(); }

    QPointer<LeasingListModel> m_model;
    int m_index = -1;
    bool m_complete = false;
    bool m_syncing = false;
    bool m_resync = false;
    QList<QPointer<QQuickItem>> m_watchedItems;  // this item and its ancestors
    QList<QPointer<QObject>> m_viewAttached;
    QSet<QObject *> m_pooledBy;                  // the attached objects whose delegate is in the pool now

    dl_lease *m_lease = nullptr;
    QPointer<QObject> m_value;
    QVariant m_key;
    int m_kind = -1;
};

} // namespace deltalist
