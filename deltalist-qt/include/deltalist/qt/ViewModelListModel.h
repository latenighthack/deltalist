#pragma once

#include "deltalist/qt/DeltaListModel.h"
#include <QtQml/qqmlregistration.h>

#include <functional>

namespace deltalist {

/*
 * The base for basekit's generated list models; the counterpart of Apple's ViewModelListBinding.
 *
 * It adds one thing to DeltaListModel: a row factory. When a DeltaListRow holds a lease on an item, it calls
 * createRowObject(), which forwards to the factory to build the QObject exposed as DeltaListRow.value.
 *
 * Factory contract:
 *  - `item` is borrowed. It is valid only while the lease is held, which covers the factory call and the row object's
 *    life. The factory must not keep the raw pointer past the lease. Anything it needs beyond that must be retained
 *    through the app's own exported functions (for example by taking its own reference to the view model).
 *  - The returned object is owned by DeltaListRow: it is set to QQmlEngine::CppOwnership and deleted with
 *    deleteLater() when the lease is released. The factory must not parent it to anything that would delete it, and
 *    must not delete it itself. Return nullptr for no object.
 *
 * Construction order: the DeltaListModel base constructor collects the source (dl_list_collect), and the factory is
 * stored only after that. Nothing may call createRowObject() during base construction. Only DeltaListRow calls it,
 * after a lease is acquired, which cannot happen before QML has the finished model. No virtual dispatch from the
 * base constructor is involved.
 *
 * There is no map, filter or sort API. Semantic list transformations belong upstream in the view model.
 */
class ViewModelListModel : public DeltaListModel
{
    Q_OBJECT
    QML_ELEMENT
    QML_UNCREATABLE("Created in C++")
public:
    using RowFactory = std::function<QObject *(int kind, dl_handle *item)>;

    ViewModelListModel(dl_list *source, RowFactory factory, QObject *parent = nullptr);
    ~ViewModelListModel() override;

    QObject *createRowObject(int kind, dl_handle *item) override;

private:
    RowFactory m_factory;
};

} // namespace deltalist
