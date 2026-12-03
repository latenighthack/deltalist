#pragma once

#include "deltalist/qt/DeltaListModel.h"
#include <QtQml/qqmlregistration.h>



namespace deltalist {

// Skeleton: logic arrives in a later ticket.
class ViewModelListModel : public DeltaListModel
{
    Q_OBJECT
    QML_ELEMENT
public:
    explicit ViewModelListModel(QObject *parent = nullptr);
    ~ViewModelListModel() override;

};

} // namespace deltalist
