#pragma once

#include <QAbstractListModel>
#include <QtQml/qqmlregistration.h>

struct dl_sview_s;

namespace deltalist {

// Skeleton: logic arrives in a later ticket.
class SectionedDeltaListModel : public QAbstractListModel
{
    Q_OBJECT
    QML_ELEMENT
public:
    explicit SectionedDeltaListModel(QObject *parent = nullptr);
    ~SectionedDeltaListModel() override;
    int rowCount(const QModelIndex &parent = {}) const override;
    QVariant data(const QModelIndex &index, int role = Qt::DisplayRole) const override;

private:
    dl_sview_s* m_view = nullptr;
};

} // namespace deltalist
