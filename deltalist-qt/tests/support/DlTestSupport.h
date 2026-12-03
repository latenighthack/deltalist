#pragma once
// Test support for the deltalist-qt suites (not part of the library): runtime initialisation, pump(),
// a model-signal recorder with a running-state checker, a counting row factory, and scripted-list fixtures.

#include <QAbstractItemModelTester>
#include <QList>
#include <QObject>
#include <QStringList>
#include <QVariant>
#include <QtTest>
#include <atomic>
#include <functional>
#include <memory>

#include <deltalist/qt/DeltaListModel.h>
#include <deltalist/qt/DeltaListRow.h>
#include <deltalist/qt/SectionedDeltaListModel.h>
#include <deltalist/qt/ViewModelListModel.h>
#include <deltalist_demo.h>

namespace dlt {

// Calls deltalist::Runtime::initialize() unless it already ran (main thread, the application object must exist).
void initRuntime();

// Processes events (including deferred deletes) until two passes in a row run no task the runtime posted, bounded.
void pump();
// Pumps (bounded) until `cond` holds; returns whether it did.
bool pumpUntil(const std::function<bool()> &cond, int timeoutMs = 5000);

// Objects built by the counting factories: live / created counts, and what dltest_live_leases() was at each creation.
class CountingRow : public QObject
{
    Q_OBJECT
    Q_PROPERTY(int kind READ kind CONSTANT)
    Q_PROPERTY(int serial READ serial CONSTANT)
    Q_PROPERTY(qint64 itemKey READ itemKey CONSTANT)
public:
    explicit CountingRow(int kind, dl_handle *item, QObject *parent = nullptr);
    ~CountingRow() override;
    int kind() const { return m_kind; }
    int serial() const { return m_serial; }
    qint64 itemKey() const { return m_itemKey; }  // read from the lease's item at creation; -1 if not an int-keyed item

    static std::atomic<int> live;
    static std::atomic<int> created;
    static QList<qint64> leasesAtCreate;  // dltest_live_leases() inside each factory call (UI thread only)
    static void reset();                  // clears leasesAtCreate
private:
    int m_kind;
    int m_serial;
    qint64 m_itemKey;
};

// The same for section header objects (kept apart so row and header counts do not mix).
class CountingHeader : public QObject
{
    Q_OBJECT
    Q_PROPERTY(int serial READ serial CONSTANT)
public:
    explicit CountingHeader(int kind, QObject *parent = nullptr);
    ~CountingHeader() override;
    int serial() const { return m_serial; }
    int kind() const { return m_kind; }
    static std::atomic<int> live;
    static std::atomic<int> created;
private:
    int m_kind;
    int m_serial;
};
deltalist::SectionedDeltaListModel::ObjectFactory countingHeaderFactory();

deltalist::ViewModelListModel::RowFactory countingFactory();
deltalist::SectionedDeltaListModel::ObjectFactory countingObjectFactory();

// Everything a model reports, as strings, in order:
//   reset | ins(a,b) | rem(a,b) | mov(start,end->dest) (Qt coordinates) | chg(a,b)
// At every one of those the recorder reads the model's keys back (KeyRole) and checks they equal the previous keys with
// exactly that one operation applied: the "reads during a delta return running coordinates" check. Violations land in
// `errors` (assert it is empty).
class Recorder : public QObject
{
    Q_OBJECT
public:
    explicit Recorder(QAbstractItemModel *model);
    QStringList log;
    QStringList errors;
    QList<QList<QVariant>> states;  // the key list at each recorded signal
    QList<QVariant> keys() const;   // the model's current keys
    QList<qint64> intKeys() const;
    QStringList stringKeys() const;
    void clear();                   // log, errors and states; the baseline keys are re-read
private:
    void finish(const QString &what, const QList<QVariant> &expected);  // logs, compares the current keys, advances
    QAbstractItemModel *m_model;
    QList<QVariant> m_prev;
};

// A scripted flat list wrapped in a ViewModelListModel + QAbstractItemModelTester + Recorder.
struct FlatFixture
{
    dltest_ctl *ctl = nullptr;
    deltalist::ViewModelListModel *model = nullptr;
    QAbstractItemModelTester *tester = nullptr;
    Recorder *rec = nullptr;

    static FlatFixture ints(const QList<qint64> &keys, bool withTester = true);
    static FlatFixture strings(const QStringList &keys, bool withTester = true);
    static FlatFixture range(int n, bool withTester = true);
    static FlatFixture soft(const QList<qint64> &keys, const QList<bool> &loaded, bool withTester = true);
    static FlatFixture softEmpty(int count, bool withTester = true);
    static FlatFixture emptyRow(bool withTester = true);
    static FlatFixture failing(const char *message);

    FlatFixture() = default;
    FlatFixture(const FlatFixture &) = delete;
    FlatFixture(FlatFixture &&o) noexcept { *this = std::move(o); }
    FlatFixture &operator=(FlatFixture &&o) noexcept;
    ~FlatFixture();
    void destroyModel();  // deletes the model now (the controller stays)

    int insert(int index, const QList<qint64> &keys) const;
    int remove(int index, int n) const { return dltest_flat_remove(ctl, index, n); }
    int move(int from, int to) const { return dltest_flat_move(ctl, from, to); }
    int moveRange(int from, int count, int to) const { return dltest_flat_move_range(ctl, from, count, to); }
    int update(int index) const { return dltest_flat_update(ctl, index); }
    int set(const QList<qint64> &keys) const;
    int reload(const QList<qint64> &keys) const;
    QList<qint64> softRequests() const;
    int rows() const { return model ? model->rowCount() : 0; }
};

// QList<qint64> (long long) and int64_t (long on Linux) are distinct types: view the keys as int64_t.
inline const int64_t *i64(const QList<qint64> &v) { return reinterpret_cast<const int64_t *>(v.constData()); }
inline int64_t *i64(QList<qint64> &v) { return reinterpret_cast<int64_t *>(v.data()); }

// The scripted item a lease (not null) refers to, as {key, version}; {-1, -1} when it is not an int-keyed item.
std::pair<qint64, qint64> leasedItem(dl_lease *lease);
// Acquires the lease of a model row, reads its item and releases it; {-1, -1} when the row has no lease.
std::pair<qint64, qint64> itemAt(deltalist::LeasingListModel *model, int row);

QList<qint64> iota(qint64 from, qint64 count);
QString show(const QList<qint64> &v);
QString show(const QList<QVariant> &v);

} // namespace dlt

// After everything is destroyed and pumped nothing is leased: every suite's cleanup() ends with this.
#define DLT_VERIFY_NO_LEASES() \
    do { \
        dlt::pump(); \
        QCOMPARE(dltest_live_leases(), qint64(0)); \
        QCOMPARE(deltalist::DeltaListRow::liveLeases(), 0); \
    } while (false)

// main() for the C++ suites: a QGuiApplication (DeltaListRow is a QQuickItem) with the runtime initialised first.
#define DLT_TEST_MAIN(TestClass) \
    int main(int argc, char **argv) \
    { \
        QGuiApplication app(argc, argv); \
        dlt::initRuntime(); \
        TestClass tc; \
        return QTest::qExec(&tc, argc, argv); \
    }
