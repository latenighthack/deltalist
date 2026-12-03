#include "deltalist/qt/DeltaListModel.h"

namespace deltalist {

DeltaListModel::DeltaListModel(QObject *parent)
    : QAbstractListModel(parent)
{
}

DeltaListModel::~DeltaListModel() = default;

int DeltaListModel::rowCount(const QModelIndex &) const { return 0; }

QVariant DeltaListModel::data(const QModelIndex &, int) const { return {}; }

} // namespace deltalist
