#pragma once

#include "deltalist/qt/DeltaListModel.h"
#include <QtQml/qqmlregistration.h>



namespace deltalist {

// Skeleton: logic arrives in a later ticket.
class ViewModelListModel : public DeltaListModel
{
    Q_OBJECT
    QML_ELEMENT
    QML_UNCREATABLE("Created in C++")
public:
    explicit ViewModelListModel(dl_list *source, QObject *parent = nullptr);
    ~ViewModelListModel() override;

};

} // namespace deltalist
