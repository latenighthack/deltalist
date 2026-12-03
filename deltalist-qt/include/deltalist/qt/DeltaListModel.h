#pragma once

#include <QAbstractListModel>
#include <QtQml/qqmlregistration.h>

struct dl_view_s;

namespace deltalist {

// Skeleton: logic arrives in a later ticket.
class DeltaListModel : public QAbstractListModel
{
    Q_OBJECT
    QML_ELEMENT
public:
    explicit DeltaListModel(QObject *parent = nullptr);
    ~DeltaListModel() override;
    int rowCount(const QModelIndex &parent = {}) const override;
    QVariant data(const QModelIndex &index, int role = Qt::DisplayRole) const override;

private:
    dl_view_s* m_view = nullptr;  // dl_view*, owned (released in the destructor once implemented)
};

} // namespace deltalist
