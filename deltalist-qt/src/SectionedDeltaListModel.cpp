#include "deltalist/qt/SectionedDeltaListModel.h"

namespace deltalist {

SectionedDeltaListModel::SectionedDeltaListModel(QObject *parent)
    : QAbstractListModel(parent)
{
}

SectionedDeltaListModel::~SectionedDeltaListModel() = default;

int SectionedDeltaListModel::rowCount(const QModelIndex &) const { return 0; }

QVariant SectionedDeltaListModel::data(const QModelIndex &, int) const { return {}; }

} // namespace deltalist
