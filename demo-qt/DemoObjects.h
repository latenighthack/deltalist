#pragma once

#include <QObject>
#include <QString>
#include <deltalist_demo.h>

// What DeltaListRow.value holds. `title` is empty until Kotlin items can be read back; QML then shows the key.
class DemoRow : public QObject
{
    Q_OBJECT
    Q_PROPERTY(int kind READ kind CONSTANT)
    Q_PROPERTY(QString title READ title CONSTANT)
public:
    DemoRow(int kind, dl_handle *item)
        : m_kind(kind)
    {
        Q_UNUSED(item)
        // TODO(Q2): read the item's title here with demo_item_title(item, &value) once that export exists.
    }
    int kind() const { return m_kind; }
    QString title() const { return m_title; }

private:
    int m_kind;
    QString m_title;
};

// What SectionedDeltaListModel.headerForSection returns.
class DemoHeader : public QObject
{
    Q_OBJECT
    Q_PROPERTY(QString title READ title CONSTANT)
public:
    explicit DemoHeader(dl_handle *header)
    {
        Q_UNUSED(header)
        // TODO(Q2): read the header's title here with demo_header_title(header, &value) once that export exists.
    }
    QString title() const { return m_title; }

private:
    QString m_title;
};

// The demo_* mutations for QML. Their deltas arrive on a later turn of the event loop.
class DemoActions : public QObject
{
    Q_OBJECT
public:
    using QObject::QObject;

    Q_INVOKABLE void flatAdd() { demo_flat_add(); }
    Q_INVOKABLE void flatRemove(int index) { demo_flat_remove(index); }
    Q_INVOKABLE void flatInsertBefore(int index) { demo_flat_insert_before(index); }
    Q_INVOKABLE void flatInsertAfter(int index) { demo_flat_insert_after(index); }
    Q_INVOKABLE void flatBatchAdd() { demo_flat_batch_add(); }
    Q_INVOKABLE void flatClear() { demo_flat_clear(); }
    Q_INVOKABLE void toggleDivisor(int divisor) { demo_paginated_toggle_divisor(divisor); }
    Q_INVOKABLE void addSection() { demo_sectioned_add_section(); }
    Q_INVOKABLE void removeSection(int index) { demo_sectioned_remove_section(index); }
    Q_INVOKABLE void addItem(int section) { demo_sectioned_add_item(section); }
    Q_INVOKABLE void removeItem(int section, int index) { demo_sectioned_remove_item(section, index); }
    Q_INVOKABLE void moveSection(int from, int to) { demo_sectioned_move_section(from, to); }
    Q_INVOKABLE void clearSections() { demo_sectioned_clear(); }
};
