// Qt Quick Test runner for the QML suites in qml/. A small C++ helper (`dlt`) hands scripted models and controllers to QML
// and reads the live lease counts and soft-slot request logs; the models are ViewModelListModel / SectionedDeltaListModel
// with counting row factories, so QML sees real DeltaListRow values.
#include "DlTestSupport.h"

#include <QtQml/QQmlContext>
#include <QtQml/QQmlEngine>
#include <QtQml/QQmlExtensionPlugin>
#include <QtQuickTest/quicktest.h>

Q_IMPORT_QML_PLUGIN(DeltaListPlugin)

using namespace dlt;
using deltalist::LeasingListModel;

namespace {

QList<qint64> toKeys(const QVariantList &v)
{
    QList<qint64> r;
    for (const QVariant &x : v)
        r << x.toLongLong();
    return r;
}
QVariantList fromKeys(const QList<qint64> &v)
{
    QVariantList r;
    for (qint64 x : v)
        r << x;
    return r;
}

} // namespace

// One scripted list: the model QML shows and the controller that mutates it.
class Scenario : public QObject
{
    Q_OBJECT
    Q_PROPERTY(deltalist::LeasingListModel *model READ model NOTIFY modelChanged)
    Q_PROPERTY(bool alive READ alive NOTIFY modelChanged)
public:
    Scenario(dltest_ctl *ctl, LeasingListModel *model, QObject *parent) : QObject(parent), m_ctl(ctl), m_model(model)
    {
        connect(model, &QObject::destroyed, this, &Scenario::modelChanged);
    }
    ~Scenario() override
    {
        delete m_model.data();
        if (m_ctl)
            dltest_ctl_release(m_ctl);
    }
    LeasingListModel *model() const { return m_model; }
    bool alive() const { return !m_model.isNull(); }

    // flat lists
    Q_INVOKABLE int insert(int index, const QVariantList &keys) { auto k = toKeys(keys); return dltest_flat_insert(m_ctl, index, dlt::i64(k), k.size()); }
    Q_INVOKABLE int remove(int index, int n) { return dltest_flat_remove(m_ctl, index, n); }
    Q_INVOKABLE int move(int from, int to) { return dltest_flat_move(m_ctl, from, to); }
    Q_INVOKABLE int moveRange(int from, int count, int to) { return dltest_flat_move_range(m_ctl, from, count, to); }
    Q_INVOKABLE int update(int index) { return dltest_flat_update(m_ctl, index); }
    Q_INVOKABLE int set(const QVariantList &keys) { auto k = toKeys(keys); return dltest_flat_set(m_ctl, dlt::i64(k), k.size()); }
    Q_INVOKABLE int reload(const QVariantList &keys) { auto k = toKeys(keys); return dltest_flat_reload(m_ctl, dlt::i64(k), k.size()); }
    // soft slots
    Q_INVOKABLE QVariantList requests() const
    {
        QList<qint64> out(4096);
        const qint64 n = dltest_soft_requests(m_ctl, dlt::i64(out), out.size());
        out.resize(qMin<qint64>(n, out.size()));
        return fromKeys(out);
    }
    Q_INVOKABLE void clearRequests() { dltest_soft_clear_requests(m_ctl); }
    Q_INVOKABLE int softLoad(int index, int count) { return dltest_soft_load(m_ctl, index, count); }
    Q_INVOKABLE int softLoadRequested() { return int(dltest_soft_load_requested(m_ctl)); }
    // sectioned lists (items are int64 keys; sections are named by their position)
    Q_INVOKABLE int insertSection(int index, int sectionKey, const QVariantList &items)
    {
        auto k = toKeys(items);
        return dltest_sections_insert(m_ctl, index, sectionKey, dlt::i64(k), k.size());
    }
    Q_INVOKABLE int insertPagedSection(int index, int sectionKey, const QVariantList &items, int loaded)
    {
        auto k = toKeys(items);
        return dltest_sections_insert_paged(m_ctl, index, sectionKey, dlt::i64(k), k.size(), loaded);
    }
    Q_INVOKABLE int removeSections(int index, int count) { return dltest_sections_remove(m_ctl, index, count); }
    Q_INVOKABLE int moveSection(int from, int to) { return dltest_sections_move(m_ctl, from, to); }
    Q_INVOKABLE int updateHeader(int section) { return dltest_section_header_update(m_ctl, section); }
    Q_INVOKABLE int insertItems(int section, int index, const QVariantList &keys)
    {
        auto k = toKeys(keys);
        return dltest_section_items_insert(m_ctl, section, index, dlt::i64(k), k.size());
    }
    Q_INVOKABLE int removeItems(int section, int index, int n) { return dltest_section_items_remove(m_ctl, section, index, n); }
    Q_INVOKABLE int moveItems(int section, int from, int count, int to) { return dltest_section_items_move(m_ctl, section, from, count, to); }
    Q_INVOKABLE int loadMore(int section, int count) { return dltest_sectioned_load(m_ctl, section, count); }
    Q_INVOKABLE int loadRequestedSections(int count) { return int(dltest_sectioned_load_requested(m_ctl, count)); }
    Q_INVOKABLE int reloadSections() { return dltest_sectioned_reload(m_ctl); }
    Q_INVOKABLE void clearSectionRequests() { dltest_sectioned_clear_requests(m_ctl); }
    Q_INVOKABLE QVariantList sectionRequests() const
    {
        int64_t s[256], i[256];
        const qint64 n = dltest_sectioned_requests(m_ctl, s, i, 256);
        QVariantList r;
        for (qint64 k = 0; k < qMin<qint64>(n, 256); ++k)
            r.append(QVariant(QVariantList{QVariant::fromValue<qint64>(s[k]), QVariant::fromValue<qint64>(i[k])}));
        return r;
    }
    // Deletes the model now (the controller stays; later deltas reach nobody).
    Q_INVOKABLE void destroyModel()
    {
        delete m_model.data();
        m_model = nullptr;
    }

Q_SIGNALS:
    void modelChanged();

private:
    dltest_ctl *m_ctl;
    QPointer<LeasingListModel> m_model;
};

class DlHelper : public QObject
{
    Q_OBJECT
    Q_PROPERTY(int leases READ leases)                // dltest_live_leases(): item leases not yet released
    Q_PROPERTY(int rowLeases READ rowLeases)          // leases held by DeltaListRows
    Q_PROPERTY(int liveRows READ liveRows)            // row objects built by the factory and not yet deleted
    Q_PROPERTY(int createdRows READ createdRows)
    Q_PROPERTY(int liveHeaders READ liveHeaders)
    Q_PROPERTY(QVariantList leasesAtCreate READ leasesAtCreate)
public:
    int leases() const { return int(dltest_live_leases()); }
    int rowLeases() const { return deltalist::DeltaListRow::liveLeases(); }
    int liveRows() const { return CountingRow::live.load(); }
    int createdRows() const { return CountingRow::created.load(); }
    int liveHeaders() const { return CountingHeader::live.load(); }
    QVariantList leasesAtCreate() const { return fromKeys(CountingRow::leasesAtCreate); }
    Q_INVOKABLE void clearCreateLog() { CountingRow::reset(); }
    // Deletes every scenario (and its model) made so far: test cleanup.
    Q_INVOKABLE void destroyAll()
    {
        const auto all = findChildren<Scenario *>(Qt::FindDirectChildrenOnly);
        for (Scenario *s : all)
            delete s;
        dlt::pump();
    }

    // Runs everything the runtime posted and the deferred deletes.
    Q_INVOKABLE void pump() { dlt::pump(); }

    Q_INVOKABLE QObject *flat(const QVariantList &keys)
    {
        dl_list *list = nullptr;
        auto k = toKeys(keys);
        dltest_ctl *ctl = dltest_flat_new(dlt::i64(k), k.size(), &list);
        return make(ctl, list);
    }
    Q_INVOKABLE QObject *range(int n)
    {
        dl_list *list = nullptr;
        dltest_ctl *ctl = dltest_flat_range_new(n, &list);
        return make(ctl, list);
    }
    Q_INVOKABLE QObject *soft(int count)
    {
        dl_list *list = nullptr;
        dltest_ctl *ctl = dltest_soft_new(count, &list);
        return make(ctl, list);
    }
    Q_INVOKABLE QObject *emptyRow()
    {
        dl_list *list = nullptr;
        dltest_ctl *ctl = dltest_empty_row_new(&list);
        return make(ctl, list);
    }
    Q_INVOKABLE QObject *sectioned()
    {
        dl_slist *list = nullptr;
        dltest_ctl *ctl = dltest_sectioned_new(&list);
        auto *model = new deltalist::SectionedDeltaListModel(list, countingHeaderFactory(), countingObjectFactory());
        auto *s = new Scenario(ctl, model, this);
        QQmlEngine::setObjectOwnership(s, QQmlEngine::CppOwnership);
        dlt::pump();
        return s;
    }

private:
    QObject *make(dltest_ctl *ctl, dl_list *list)
    {
        auto *model = new deltalist::ViewModelListModel(list, countingFactory());
        auto *s = new Scenario(ctl, model, this);
        QQmlEngine::setObjectOwnership(s, QQmlEngine::CppOwnership);
        dlt::pump();  // the first reload
        return s;
    }
};

class Setup : public QObject
{
    Q_OBJECT
public:
    Setup() = default;
public slots:
    void applicationAvailable() { dlt::initRuntime(); }
    void qmlEngineAvailable(QQmlEngine *engine)
    {
        dlt::initRuntime();  // idempotent; applicationAvailable() is not delivered by every Qt version before the engine
        engine->addImportPath(QStringLiteral(DELTALIST_QML_IMPORT_DIR));
        engine->rootContext()->setContextProperty(QStringLiteral("dlt"), &m_helper);
    }
    void cleanupTestCase() { dlt::pump(); }

private:
    DlHelper m_helper;
};

QUICK_TEST_MAIN_WITH_SETUP(tst_qml, Setup)
#include "tst_qml.moc"
