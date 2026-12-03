#pragma once

#include <QByteArray>
#include <QObject>
#include <QString>
#include <deltalist_demo.h>

// Reads a title with demo_item_title / demo_header_title: first its UTF-8 length, then the bytes.
inline QString demoTitle(int64_t (*read)(dl_handle *, char *, int64_t), dl_handle *handle)
{
    const int64_t length = read(handle, nullptr, 0);
    if (length <= 0)
        return {};
    QByteArray utf8(length + 1, '\0');
    read(handle, utf8.data(), utf8.size());
    return QString::fromUtf8(utf8.constData(), length);
}

// What DeltaListRow.value holds.
class DemoRow : public QObject
{
    Q_OBJECT
    Q_PROPERTY(int kind READ kind CONSTANT)
    Q_PROPERTY(QString title READ title CONSTANT)
public:
    DemoRow(int kind, dl_handle *item)
        : m_kind(kind)
        , m_title(demoTitle(demo_item_title, item))
    {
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
        : m_title(demoTitle(demo_header_title, header))
    {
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
