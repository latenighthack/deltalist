#include "deltalist/qt/ViewModelListModel.h"

namespace deltalist {

ViewModelListModel::ViewModelListModel(QObject *parent)
    : DeltaListModel(parent)
{
}

ViewModelListModel::~ViewModelListModel() = default;

} // namespace deltalist
