#include "deltalist/qt/ViewModelListModel.h"

#include <utility>

namespace deltalist {

ViewModelListModel::ViewModelListModel(dl_list *source, RowFactory factory, QObject *parent)
    : DeltaListModel(source, parent)
    , m_factory(std::move(factory))
{
    // The base constructor has already run dl_list_collect. That is fine: createRowObject() is only reached from
    // DeltaListRow after a lease is acquired, never from the base constructor.
}

ViewModelListModel::~ViewModelListModel() = default;

QObject *ViewModelListModel::createRowObject(int kind, dl_handle *item)
{
    return m_factory ? m_factory(kind, item) : nullptr;
}

} // namespace deltalist
