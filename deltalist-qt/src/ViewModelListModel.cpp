#include "deltalist/qt/ViewModelListModel.h"

namespace deltalist {

ViewModelListModel::ViewModelListModel(dl_list *source, QObject *parent)
    : DeltaListModel(source, parent)
{
}

ViewModelListModel::~ViewModelListModel() = default;

} // namespace deltalist
