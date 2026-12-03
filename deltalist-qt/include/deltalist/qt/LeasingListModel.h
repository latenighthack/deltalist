#pragma once

#include <QAbstractListModel>
#include <QHash>
#include <QPointer>
#include <QVariant>
#include <QtQml/qqmlregistration.h>
#include <deltalist.h>

namespace deltalist {

// A flat list model whose rows DeltaListRow can lease. Row indexes are model rows (running coordinates during a delta).
class LeasingListModel : public QAbstractListModel
{
    Q_OBJECT
    QML_ANONYMOUS
    Q_PROPERTY(int count READ count NOTIFY countChanged)
public:
    enum Roles {  // subclasses may add more after RowRole
        KindRole = Qt::UserRole + 1,  // "kind": int, -1 when not loaded
        KeyRole,                      // "key": qint64 or QString; invalid when not loaded
        LoadedRole,                   // "loaded": bool
        RowRole,                      // "row": QObject* of a mounted DeltaListRow, or null
    };
    Q_ENUM(Roles)

    using QAbstractListModel::QAbstractListModel;

    int count() const { return rowCount(); }

    virtual bool isRowLoaded(int row) const = 0;  // never pins or requests
    virtual int rowKind(int row) const = 0;       // -1 when not loaded
    virtual QVariant rowKey(int row) const = 0;   // invalid QVariant when not loaded / out of range
    virtual dl_lease *acquireRow(int row) = 0;    // owned lease, NULL when not loaded; caller releases with dl_lease_release
    virtual void requestRow(int row) = 0;         // asks the source to load an unloaded row; never acquires
    // Builds the row object for a lease (ViewModelListModel overrides it with its factory). Default: nullptr.
    // The returned object is owned by the caller (DeltaListRow), which deletes it with deleteLater() when the lease
    // is released.
    virtual QObject *createRowObject(int kind, dl_handle *item);

    // Row registry backing the `row` role. A DeltaListRow registers itself under its key while mounted.
    // Several objects may register for one key (recycled delegates); rowForKey returns the most recent live one.
    // The model does not own them and drops entries whose object is destroyed.
    // With an index hint, when rowKey(hint) equals key, dataChanged(index(hint), index(hint), {RowRole}) is emitted
    // (on unregister only if the model is not being destroyed). rowRegistryChanged(key) is always emitted on a change.
    void registerRow(const QVariant &key, QObject *rowObject, int indexHint = -1);
    void unregisterRow(const QVariant &key, QObject *rowObject, int indexHint = -1);
    QObject *rowForKey(const QVariant &key) const;

Q_SIGNALS:
    void countChanged();
    // After each completed delta (the `end` callback), and after a reload or other callback delivered outside
    // begin/end. Rows use it to re-request unloaded slots and re-check their key.
    void deltaApplied();
    // Emitted before the underlying view is released (model destruction); DeltaListRows release their leases and
    // drop their row objects then.
    void leasesAboutToBeReleased();
    void rowRegistryChanged(const QVariant &key);

protected:
    bool m_destroying = false;

private:
    void emitRowChanged(const QVariant &key, int indexHint);

    QMultiHash<QString, QPointer<QObject>> m_rows;
};

} // namespace deltalist
