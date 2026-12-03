#include "DlTestSupport.h"

#include <deltalist/qt/Runtime.h>

#include <QCoreApplication>
#include <QElapsedTimer>
#include <QThread>

namespace dlt {

namespace {
// Counts the queued calls delivered to the application object, which is where the runtime posts its tasks.
class PostedTaskCounter : public QObject
{
public:
    qint64 delivered = 0;
    bool eventFilter(QObject *watched, QEvent *event) override
    {
        if (event->type() == QEvent::MetaCall && watched == QCoreApplication::instance())
            ++delivered;
        return false;
    }
};
PostedTaskCounter g_tasks;
}

void initRuntime()
{
    if (deltalist::Runtime::isInitialized())
        return;
    qApp->installEventFilter(&g_tasks);
    deltalist::Runtime::initialize();
}

void pump()
{
    QElapsedTimer t;
    t.start();
    int quiet = 0;
    while (quiet < 2 && t.elapsed() < 20000) {
        const qint64 before = g_tasks.delivered;
        QCoreApplication::processEvents();
        QCoreApplication::sendPostedEvents(nullptr, QEvent::DeferredDelete);
        if (g_tasks.delivered == before) {
            ++quiet;
        } else {
            quiet = 0;
            QThread::msleep(1);
        }
    }
}

bool pumpUntil(const std::function<bool()> &cond, int timeoutMs)
{
    QElapsedTimer t;
    t.start();
    while (!cond()) {
        if (t.elapsed() > timeoutMs)
            return false;
        pump();
        QThread::msleep(1);
    }
    return true;
}

std::atomic<int> CountingRow::live{0};
std::atomic<int> CountingRow::created{0};
QList<qint64> CountingRow::leasesAtCreate;

static qint64 itemKeyOf(dl_handle *item)
{
    int64_t key = -1;
    return dltest_item_key(item, &key) == 0 ? qint64(key) : -1;
}

std::pair<qint64, qint64> leasedItem(dl_lease *lease)
{
    dl_handle *item = dl_lease_item(lease);
    return {itemKeyOf(item), dltest_item_version(item)};
}

std::pair<qint64, qint64> itemAt(deltalist::LeasingListModel *model, int row)
{
    dl_lease *lease = model->acquireRow(row);
    if (!lease)
        return {-1, -1};
    const auto item = leasedItem(lease);
    dl_lease_release(lease);
    return item;
}

CountingRow::CountingRow(int kind, dl_handle *item, QObject *parent)
    : QObject(parent), m_kind(kind), m_serial(created.fetch_add(1)), m_itemKey(itemKeyOf(item))
{
    live.fetch_add(1);
    leasesAtCreate.append(dltest_live_leases());
}
CountingRow::~CountingRow() { live.fetch_sub(1); }
void CountingRow::reset() { leasesAtCreate.clear(); }

std::atomic<int> CountingHeader::live{0};
std::atomic<int> CountingHeader::created{0};
CountingHeader::CountingHeader(int kind, QObject *parent) : QObject(parent), m_kind(kind), m_serial(created.fetch_add(1)) { live.fetch_add(1); }
CountingHeader::~CountingHeader() { live.fetch_sub(1); }
deltalist::SectionedDeltaListModel::ObjectFactory countingHeaderFactory()
{
    return [](int kind, dl_handle *) -> QObject * { return new CountingHeader(kind); };
}

deltalist::ViewModelListModel::RowFactory countingFactory()
{
    return [](int kind, dl_handle *item) -> QObject * { return new CountingRow(kind, item); };
}
deltalist::SectionedDeltaListModel::ObjectFactory countingObjectFactory()
{
    return [](int kind, dl_handle *item) -> QObject * { return new CountingRow(kind, item); };
}

QList<qint64> iota(qint64 from, qint64 count)
{
    QList<qint64> r;
    for (qint64 i = 0; i < count; ++i)
        r << from + i;
    return r;
}
QString show(const QList<qint64> &v)
{
    QStringList s;
    for (qint64 x : v)
        s << QString::number(x);
    return QLatin1Char('[') + s.join(QLatin1Char(',')) + QLatin1Char(']');
}
QString show(const QList<QVariant> &v)
{
    QStringList s;
    for (const QVariant &x : v)
        s << (x.isValid() ? x.toString() : QStringLiteral("-"));
    return QLatin1Char('[') + s.join(QLatin1Char(',')) + QLatin1Char(']');
}

// ---- Recorder --------------------------------------------------------------------------------------------------

Recorder::Recorder(QAbstractItemModel *model)
    : QObject(model), m_model(model)
{
    m_prev = keys();
    using M = QAbstractItemModel;
    connect(model, &M::modelReset, this, [this] {
        log << QStringLiteral("reset");
        m_prev = keys();
        states << m_prev;
    });
    connect(model, &M::rowsInserted, this, [this](const QModelIndex &, int a, int b) {
        const QList<QVariant> cur = keys();
        QList<QVariant> expected = m_prev;
        if (a < 0 || b < a || b >= cur.size() || a > expected.size()) {
            errors << QStringLiteral("ins(%1,%2): bad range for %3 rows").arg(a).arg(b).arg(cur.size());
            m_prev = cur;
            return;
        }
        for (int i = a; i <= b; ++i)
            expected.insert(i, cur.at(i));  // the new rows' own keys are whatever they read as
        finish(QStringLiteral("ins(%1,%2)").arg(a).arg(b), expected);
    });
    connect(model, &M::rowsRemoved, this, [this](const QModelIndex &, int a, int b) {
        QList<QVariant> expected = m_prev;
        if (a < 0 || b < a || b >= expected.size()) {
            errors << QStringLiteral("rem(%1,%2): bad range for %3 rows").arg(a).arg(b).arg(expected.size());
            m_prev = keys();
            return;
        }
        expected.remove(a, b - a + 1);
        finish(QStringLiteral("rem(%1,%2)").arg(a).arg(b), expected);
    });
    connect(model, &M::rowsMoved, this, [this](const QModelIndex &, int s, int e, const QModelIndex &, int d) {
        QList<QVariant> expected = m_prev;
        if (s < 0 || e < s || e >= expected.size() || d < 0 || d > expected.size()) {
            errors << QStringLiteral("mov(%1,%2->%3): bad range for %4 rows").arg(s).arg(e).arg(d).arg(expected.size());
            m_prev = keys();
            return;
        }
        const QList<QVariant> moved = expected.mid(s, e - s + 1);
        expected.remove(s, e - s + 1);
        const int at = d > e ? d - (e - s + 1) : d;
        for (int i = 0; i < moved.size(); ++i)
            expected.insert(at + i, moved.at(i));
        finish(QStringLiteral("mov(%1,%2->%3)").arg(s).arg(e).arg(d), expected);
    });
    connect(model, &M::dataChanged, this, [this](const QModelIndex &tl, const QModelIndex &br, const QList<int> &roles) {
        // Role-restricted changes (row registry, sectionIndex) are not "item updated"; the keys are the same either way.
        // Rows outside the range keep their keys; the changed rows may read differently (a soft slot that loaded).
        const QList<QVariant> cur = keys();
        QList<QVariant> expected = m_prev;
        if (cur.size() == expected.size())
            for (int i = tl.row(); i <= br.row() && i < cur.size(); ++i)
                expected[i] = cur.at(i);
        finish(QStringLiteral("chg(%1,%2)").arg(tl.row()).arg(br.row()) + (roles.isEmpty() || roles.contains(deltalist::LeasingListModel::KindRole) ? QString() : QStringLiteral("r")), expected);
    });
}

void Recorder::finish(const QString &what, const QList<QVariant> &expected)
{
    const QList<QVariant> cur = keys();
    log << what;
    states << cur;
    if (cur != expected)
        errors << QStringLiteral("after %1: keys %2, expected %3").arg(what, show(cur), show(expected));
    m_prev = cur;
}

QList<QVariant> Recorder::keys() const
{
    QList<QVariant> r;
    for (int i = 0; i < m_model->rowCount(); ++i)
        r << m_model->data(m_model->index(i, 0), deltalist::LeasingListModel::KeyRole);
    return r;
}
QList<qint64> Recorder::intKeys() const
{
    QList<qint64> r;
    for (const QVariant &k : keys())
        r << (k.isValid() ? k.toLongLong() : -999999);
    return r;
}
QStringList Recorder::stringKeys() const
{
    QStringList r;
    for (const QVariant &k : keys())
        r << k.toString();
    return r;
}
void Recorder::clear()
{
    log.clear();
    errors.clear();
    states.clear();
    m_prev = keys();
}

// ---- FlatFixture -----------------------------------------------------------------------------------------------

namespace {
FlatFixture build(dltest_ctl *ctl, dl_list *list, bool withTester)
{
    FlatFixture f;
    f.ctl = ctl;
    f.model = new deltalist::ViewModelListModel(list, countingFactory());
    pump();  // the first reload
    if (withTester)
        f.tester = new QAbstractItemModelTester(f.model, QAbstractItemModelTester::FailureReportingMode::QtTest, f.model);
    f.rec = new Recorder(f.model);
    return f;
}
}

FlatFixture FlatFixture::ints(const QList<qint64> &keys, bool withTester)
{
    dl_list *list = nullptr;
    dltest_ctl *ctl = dltest_flat_new(i64(keys), keys.size(), &list);
    return build(ctl, list, withTester);
}
FlatFixture FlatFixture::strings(const QStringList &keys, bool withTester)
{
    QList<QByteArray> bytes;
    QList<const char *> ptrs;
    for (const QString &k : keys)
        bytes << k.toUtf8();
    for (const QByteArray &b : bytes)
        ptrs << b.constData();
    dl_list *list = nullptr;
    dltest_ctl *ctl = dltest_flat_new_strings(ptrs.constData(), ptrs.size(), &list);
    return build(ctl, list, withTester);
}
FlatFixture FlatFixture::range(int n, bool withTester)
{
    dl_list *list = nullptr;
    dltest_ctl *ctl = dltest_flat_range_new(n, &list);
    return build(ctl, list, withTester);
}
FlatFixture FlatFixture::soft(const QList<qint64> &keys, const QList<bool> &loaded, bool withTester)
{
    QList<uint8_t> flags;
    for (bool b : loaded)
        flags << (b ? 1 : 0);
    dl_list *list = nullptr;
    dltest_ctl *ctl = dltest_flat_new_soft(i64(keys), flags.constData(), keys.size(), &list);
    return build(ctl, list, withTester);
}
FlatFixture FlatFixture::softEmpty(int count, bool withTester)
{
    dl_list *list = nullptr;
    dltest_ctl *ctl = dltest_soft_new(count, &list);
    return build(ctl, list, withTester);
}
FlatFixture FlatFixture::emptyRow(bool withTester)
{
    dl_list *list = nullptr;
    dltest_ctl *ctl = dltest_empty_row_new(&list);
    return build(ctl, list, withTester);
}
FlatFixture FlatFixture::failing(const char *message)
{
    dl_list *list = nullptr;
    dltest_ctl *ctl = dltest_failing_new(message, &list);
    return build(ctl, list, false);
}

FlatFixture &FlatFixture::operator=(FlatFixture &&o) noexcept
{
    if (this != &o) {
        destroyModel();
        if (ctl)
            dltest_ctl_release(ctl);
        ctl = std::exchange(o.ctl, nullptr);
        model = std::exchange(o.model, nullptr);
        tester = std::exchange(o.tester, nullptr);
        rec = std::exchange(o.rec, nullptr);
    }
    return *this;
}

FlatFixture::~FlatFixture()
{
    destroyModel();
    if (ctl)
        dltest_ctl_release(ctl);
}

void FlatFixture::destroyModel()
{
    delete model;  // the tester and recorder are its children
    model = nullptr;
    tester = nullptr;
    rec = nullptr;
}

int FlatFixture::insert(int index, const QList<qint64> &keys) const
{
    return dltest_flat_insert(ctl, index, i64(keys), keys.size());
}
int FlatFixture::set(const QList<qint64> &keys) const
{
    return dltest_flat_set(ctl, i64(keys), keys.size());
}
int FlatFixture::reload(const QList<qint64> &keys) const
{
    return dltest_flat_reload(ctl, i64(keys), keys.size());
}
QList<qint64> FlatFixture::softRequests() const
{
    QList<qint64> out(256);
    const qint64 n = dltest_soft_requests(ctl, i64(out), out.size());
    out.resize(qMin<qint64>(n, out.size()));
    return out;
}

} // namespace dlt
