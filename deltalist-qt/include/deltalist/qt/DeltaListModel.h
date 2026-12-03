#pragma once

#include <QAbstractListModel>
#include <QHash>
#include <QPointer>
#include <QtQml/qqmlregistration.h>
#include <deltalist.h>

namespace deltalist {

/*
 * A QAbstractListModel over one collected dl_list (deltalist.h).
 *
 * Ownership: the model takes ownership of `source`. The constructor collects it into a dl_view; the destructor calls
 * dl_view_release (which stops callbacks before it returns) and then dl_list_release(source). The caller must not
 * release `source` (mirror of a host calling host_stop once). A null `source` gives an empty model.
 *
 * Threading: UI thread only, like every dl_ call.
 *
 * Notifications: the ABI delivers deltas in running coordinates, and every read right after a callback already
 * reflects it. Each callback is therefore mapped to one beginXxx/endXxx pair that is completed before the callback
 * returns, and rowCount() is the count after the callbacks applied so far (it changes inside the pair, between begin
 * and end). A slot connected to rowsAboutToBe... that reads data() for existing rows sees the ABI's post-callback
 * rows, not the pre-change ones.
 *
 * Roles never pin or request: kind / key / loaded read through dl_view_kind / dl_view_key / dl_view_slot.
 * `row` is the QObject of a mounted DeltaListRow registered for the key (see registerRow), or null.
 *
 * Destruction during a delta: a slot on any model signal may delete the model (preferably with deleteLater(), but a
 * direct delete is safe). Every callback holds a QPointer to the model and stops touching it once it is cleared; a
 * beginXxx is never left unpaired because the matching endXxx is only called when the model survived the signal.
 * Exception: Qt itself is not safe against deleting a model from a rowsAboutToBe... slot (QAbstractItemModel touches its
 * private data after emitting it); use deleteLater() there. The destructor releases the view first, so no further callback is delivered.
 *
 * Not creatable from QML (it needs a dl_list*); QML can use the properties and invokables of instances handed in.
 */
class DeltaListModel : public QAbstractListModel
{
    Q_OBJECT
    QML_ELEMENT
    QML_UNCREATABLE("Created in C++")
    Q_PROPERTY(int count READ count NOTIFY countChanged FINAL)
public:
    enum Role {
        KindRole = Qt::UserRole + 1,  // "kind": int, -1 when not loaded
        KeyRole,                      // "key": qint64 or QString; invalid when not loaded
        LoadedRole,                   // "loaded": bool
        RowRole,                      // "row": QObject* of a mounted DeltaListRow, or null
    };
    Q_ENUM(Role)

    explicit DeltaListModel(dl_list *source, QObject *parent = nullptr);
    ~DeltaListModel() override;

    int rowCount(const QModelIndex &parent = {}) const override;
    QVariant data(const QModelIndex &index, int role = Qt::DisplayRole) const override;
    QHash<int, QByteArray> roleNames() const override;

    int count() const { return m_count; }

    // The collected view; null for an empty model, and also while the first reload is delivered synchronously
    // from inside dl_list_collect. Borrowed: owned by the model.
    dl_view *view() const { return m_view; }

    // dl_view_visible_range: tells the source which rows are on screen (drives soft-slot loading).
    Q_INVOKABLE void requestVisible(int first, int last);
    // dl_view_request: requests one unloaded slot.
    Q_INVOKABLE void request(int index);

    // Row registry for the `row` role. A DeltaListRow registers itself under its key while mounted.
    // Several objects may register for one key (recycled delegates); rowForKey returns the most recent live one.
    // The model does not own them and drops entries whose object is destroyed.
    // Finding a key's current index needs a scan of dl_view_key reads, so registering does not emit dataChanged;
    // it emits rowRegistryChanged(key) instead, and a delegate that reads `row` re-reads on that signal.
    void registerRow(const QVariant &key, QObject *rowObject);
    void unregisterRow(const QVariant &key, QObject *rowObject);
    QObject *rowForKey(const QVariant &key) const;

Q_SIGNALS:
    void countChanged();
    // After each completed delta (the `end` callback), and after a reload or other callback delivered outside
    // begin/end. Rows use it to re-request unloaded slots and re-check their key.
    void deltaApplied();
    // The `failed` callback; `code` is a dl_error_code.
    void failed(const QString &message, int code);
    void rowRegistryChanged(const QVariant &key);

private:
    static void cbBegin(void *ctx);
    static void cbReload(void *ctx, int64_t count);
    static void cbInsert(void *ctx, int64_t index, int64_t count);
    static void cbRemove(void *ctx, int64_t index, int64_t count);
    static void cbMove(void *ctx, int64_t from, int64_t to);
    static void cbUpdate(void *ctx, int64_t index, int64_t count);
    static void cbEnd(void *ctx);
    static void cbFailed(void *ctx, dl_error *error);

    void onBegin();
    void onReload(int64_t count);
    void onInsert(int64_t index, int64_t count);
    void onRemove(int64_t index, int64_t count);
    void onMove(int64_t from, int64_t to);
    void onUpdate(int64_t index, int64_t count);
    void onEnd();
    void onFailed(dl_error *error);
    void resetTo(int64_t count);
    void settle(const QPointer<DeltaListModel> &self);

    dl_list *m_source = nullptr;
    dl_view *m_view = nullptr;
    int m_count = 0;
    int m_notifiedCount = 0;
    bool m_inDelta = false;
    bool m_destroying = false;
    QMultiHash<QString, QPointer<QObject>> m_rows;
};

} // namespace deltalist
