#pragma once

#include "deltalist/qt/LeasingListModel.h"

#include <QPointer>
#include <QtQml/qqmlregistration.h>

#include <functional>
#include <vector>

namespace deltalist {

/*
 * A QAbstractListModel over one collected dl_slist (deltalist.h) that flattens the sections into one list.
 *
 * QML's ListView has no typed sections: it groups adjacent rows by a string role. Row r of the model is item i of
 * section s; the `section` role carries the section's key as a string (ListView.section.property: "section") and
 * `sectionIndex` its index. Section headers are not rows. Use headerAt() / headerForSection() from
 * ListView.section.delegate, e.g.
 *     section.property: "section"; section.criteria: ViewSection.FullString
 *     section.labelPositioning: ViewSection.CurrentLabelAtStart
 *     section.delegate: Item { property var header: model.headerForSection(section) ... }
 *
 * Each section shows its contiguous loaded prefix (dl_sview_item_count), as the UIKit and AppKit sectioned sources do,
 * so every row is loaded. Page a section in with requestMore(sectionIndex) (when its end is on screen); the new items
 * arrive as section_updated and become rows. A section with no items has no rows, so ListView shows no header for it.
 *
 * Ownership: takes ownership of `source` (as DeltaListModel does); the destructor releases the header leases, the view
 * and then the source.
 *
 * Header objects: the model holds one header lease per section while the section exists. headerAt() builds the header
 * object lazily through the header factory / createHeaderObject (so a subclass override works for the first reload,
 * which may be delivered from inside the constructor). Header objects are parented to the model, get CppOwnership and
 * are deleteLater()'d when their lease is released (section removed, header updated, reload). headersChanged() is
 * emitted whenever sections or header objects change so bindings on headerAt() re-evaluate.
 *
 * Notifications and destruction behave as for DeltaListModel: running coordinates, one completed begin/end pair per
 * callback, rowCount() tracks the callbacks applied so far, QPointer guards around every emit.
 */
class SectionedDeltaListModel : public LeasingListModel
{
    Q_OBJECT
    QML_ELEMENT
    QML_UNCREATABLE("Created in C++")
    Q_PROPERTY(int sectionCount READ sectionCount NOTIFY headersChanged)
public:
    enum SectionRoles {
        SectionRole = RowRole + 1,  // "section": the section's key as a string
        SectionIndexRole,           // "sectionIndex": int
    };
    Q_ENUM(SectionRoles)

    using ObjectFactory = std::function<QObject *(int kind, dl_handle *item)>;

    explicit SectionedDeltaListModel(dl_slist *source, QObject *parent = nullptr);
    // headerFactory builds header objects, rowFactory row objects (createRowObject); either may be empty.
    SectionedDeltaListModel(dl_slist *source, ObjectFactory headerFactory, ObjectFactory rowFactory = {},
                            QObject *parent = nullptr);
    ~SectionedDeltaListModel() override;

    int rowCount(const QModelIndex &parent = {}) const override;
    QVariant data(const QModelIndex &index, int role = Qt::DisplayRole) const override;
    QHash<int, QByteArray> roleNames() const override;

    bool isRowLoaded(int row) const override;
    int rowKind(int row) const override;
    QVariant rowKey(int row) const override;
    dl_lease *acquireRow(int row) override;
    void requestRow(int row) override;
    QObject *createRowObject(int kind, dl_handle *item) override;

    // Builds a header object for a header lease's item (default: the header factory, else nullptr). The model owns it.
    virtual QObject *createHeaderObject(int kind, dl_handle *item);
    // Replacing the header factory drops existing header objects; they are rebuilt on demand.
    void setHeaderFactory(ObjectFactory factory);
    void setRowFactory(ObjectFactory factory);

    dl_sview *view() const { return m_view; }

    int sectionCount() const { return static_cast<int>(m_sections.size()); }
    // (section, item) of a model row; (-1, -1) when out of range.
    Q_INVOKABLE int sectionOfRow(int row) const;
    Q_INVOKABLE int itemOfRow(int row) const;
    // Row of item `item` of section `sectionIndex`, or -1.
    Q_INVOKABLE int rowOf(int sectionIndex, int item) const;
    Q_INVOKABLE QObject *headerAt(int sectionIndex);
    Q_INVOKABLE QObject *headerForSection(const QString &section);  // by the `section` role string
    Q_INVOKABLE int headerKind(int sectionIndex) const;             // -1 when out of range
    Q_INVOKABLE QString sectionKey(int sectionIndex) const;
    Q_INVOKABLE int itemCount(int sectionIndex) const;
    // dl_sview_request_item(section, dl_sview_item_count(section)): pages the next items of a section in.
    Q_INVOKABLE void requestMore(int sectionIndex);

Q_SIGNALS:
    void failed(const QString &message, int code);
    void headersChanged();

private:
    struct Section {
        QVariant key;
        int count = 0;
        int headerKind = -1;
        dl_lease *lease = nullptr;
        QObject *header = nullptr;
    };

    static void cbBegin(void *ctx);
    static void cbReload(void *ctx);
    static void cbSectionsInserted(void *ctx, int64_t index, int64_t count);
    static void cbSectionsRemoved(void *ctx, int64_t index, int64_t count);
    static void cbSectionMoved(void *ctx, int64_t from, int64_t to);
    static void cbSectionUpdated(void *ctx, int64_t index);
    static void cbItems(void *ctx, int64_t section, int32_t op, int64_t a, int64_t b);
    static void cbEnd(void *ctx);
    static void cbFailed(void *ctx, dl_error *error);

    void collect();
    bool ready();  // false (and the callback is dropped) while destroying or before m_view is known
    void onBegin();
    void onReload();
    void onSectionsInserted(int64_t index, int64_t count);
    void onSectionsRemoved(int64_t index, int64_t count);
    void onSectionMoved(int64_t from, int64_t to);
    void onSectionUpdated(int64_t index);
    void onItems(int64_t section, int32_t op, int64_t a, int64_t b);
    void onEnd();
    void onFailed(dl_error *error);

    Section readSection(int64_t s);  // key, item count and a header lease (acquired)
    static void dispose(Section &s);  // releases the lease and schedules the header object for deletion
    int offsetOf(int section) const;  // flattened row of a section's first item (section == size: total rows)
    int locate(int row, int *item) const;  // section of a row, -1 when out of range
    void resync();  // full reset from the view (inconsistent delta, or Qt rejected an operation)
    void emitSectionIndexChanged(int firstSection, int lastSection);
    void settle(const QPointer<SectionedDeltaListModel> &self);

    dl_slist *m_source = nullptr;
    dl_sview *m_view = nullptr;
    std::vector<Section> m_sections;
    std::vector<Section> m_staged;  // sections being swapped in by a reset; released by the destructor if it runs first
    int m_rows = 0;
    int m_notifiedRows = 0;
    bool m_inDelta = false;
    bool m_needsInitialReload = false;
    ObjectFactory m_headerFactory;
    ObjectFactory m_rowFactory;
};

} // namespace deltalist
