#include "deltalist/qt/LeasingListModel.h"

#include "Values.h"

namespace deltalist {

QObject *LeasingListModel::createRowObject(int, dl_handle *)
{
    return nullptr;
}

void LeasingListModel::emitRowChanged(const QVariant &key, int indexHint)
{
    if (indexHint < 0 || indexHint >= rowCount())
        return;
    if (detail::keyToken(rowKey(indexHint)) != detail::keyToken(key))
        return;
    const QModelIndex idx = index(indexHint);
    Q_EMIT dataChanged(idx, idx, {RowRole});
}

void LeasingListModel::registerRow(const QVariant &key, QObject *rowObject, int indexHint)
{
    const QString token = detail::keyToken(key);
    if (token.isEmpty() || !rowObject)
        return;
    QPointer<LeasingListModel> self(this);
    m_rows.insert(token, rowObject);  // QMultiHash returns the most recently inserted first
    Q_EMIT rowRegistryChanged(key);
    if (self)
        emitRowChanged(key, indexHint);
}

void LeasingListModel::unregisterRow(const QVariant &key, QObject *rowObject, int indexHint)
{
    const QString token = detail::keyToken(key);
    if (token.isEmpty())
        return;
    if (m_rows.remove(token, QPointer<QObject>(rowObject)) > 0 && !m_destroying) {
        QPointer<LeasingListModel> self(this);
        Q_EMIT rowRegistryChanged(key);
        if (self && !m_destroying)
            emitRowChanged(key, indexHint);
    }
}

QObject *LeasingListModel::rowForKey(const QVariant &key) const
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

} // namespace deltalist
