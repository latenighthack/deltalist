#pragma once

#include <QQuickItem>
#include <QtQml/qqmlregistration.h>

struct dl_lease_s;

namespace deltalist {

// Skeleton: logic arrives in a later ticket.
class DeltaListRow : public QQuickItem
{
    Q_OBJECT
    QML_ELEMENT
public:
    explicit DeltaListRow(QQuickItem *parent = nullptr);
    ~DeltaListRow() override;

private:
    dl_lease_s* m_lease = nullptr;  // held lease on the row item
};

} // namespace deltalist
