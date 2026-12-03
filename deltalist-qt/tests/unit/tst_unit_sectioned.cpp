// SectionedDeltaListModel over the fake sectioned ABI, watched by QAbstractItemModelTester. No row is leased except
// where stated, so the outstanding leases are the section header leases: one per section. A section with no items
// has one empty section row.
#include "fake_abi.h"

#include <deltalist/qt/DeltaListRow.h>
#include <deltalist/qt/SectionedDeltaListModel.h>

#include <QAbstractItemModelTester>
#include <QSignalSpy>
#include <QtTest>

#include <functional>
#include <memory>

using deltalist::SectionedDeltaListModel;
using M = SectionedDeltaListModel;
using dlfake::Section;

namespace {

class Header : public QObject
{
public:
    explicit Header(qint64 k) : key(k) {}
    qint64 key;
};

std::vector<Section> mixedSections()
{
    return {{1, {10, 11}}, {2, {}}, {3, {30}}, {4, {40, 41, 42}}, {5, {}}};
}

struct Fixture {
    dl_slist list;
    M *model = nullptr;
    std::unique_ptr<QAbstractItemModelTester> tester;

    explicit Fixture(std::vector<Section> sections, bool insideCollect = false)
        : list(std::move(sections))
    {
        list.reloadOnCollect = insideCollect;
        model = new M(&list, [](int, dl_handle *h) { return new Header(dlfake::leaseKey(h)); });
        tester = std::make_unique<QAbstractItemModelTester>(model, QAbstractItemModelTester::FailureReportingMode::QtTest);
        if (!insideCollect)
            list.deliver();
    }
    ~Fixture()
    {
        tester.reset();
        delete model;
    }

    // The flattened roles, per-section accessors and header leases against the fake's state.
    // Use through CHECK_MATCHES so that a failure stops the test.
    void check() const
    {
        const M &m = *model;
        int row = 0;
        for (int s = 0; s < int(list.sections.size()); ++s) {
            const Section &sec = list.sections[s];
            const QString name = QString::number(sec.key);
            QCOMPARE(m.sectionKey(s), name);
            QCOMPARE(m.itemCount(s), int(sec.items.size()));
            QCOMPARE(m.headerKind(s), dlfake::kHeaderKind);
            auto *header = static_cast<Header *>(model->headerAt(s));
            QVERIFY(header);
            QCOMPARE(header->key, qint64(sec.key));
            QCOMPARE(model->headerForSection(name), header);
            if (sec.items.empty()) {
                QVERIFY(row < m.rowCount());
                const QModelIndex idx = m.index(row);
                QVERIFY(!m.data(idx, M::KeyRole).isValid());
                QCOMPARE(m.data(idx, M::KindRole).toInt(), int(M::EmptySectionKind));
                QCOMPARE(m.data(idx, M::SectionRole).toString(), name);
                QCOMPARE(m.data(idx, M::SectionIndexRole).toInt(), s);
                QVERIFY(m.data(idx, M::LoadedRole).toBool());
                QVERIFY(!m.data(idx, M::RowRole).value<QObject *>());
                QVERIFY(m.isEmptySectionRow(row));
                QVERIFY(m.isRowLoaded(row));
                QCOMPARE(m.rowKind(row), int(M::EmptySectionKind));
                QVERIFY(!m.rowKey(row).isValid());
                QCOMPARE(m.sectionOfRow(row), s);
                QCOMPARE(m.itemOfRow(row), -1);
                QCOMPARE(m.rowOf(s, 0), -1);
                ++row;
            }
            for (int i = 0; i < int(sec.items.size()); ++i, ++row) {
                QVERIFY(row < m.rowCount());
                const QModelIndex idx = m.index(row);
                QCOMPARE(m.data(idx, M::KeyRole).toLongLong(), qint64(sec.items[i]));
                QCOMPARE(m.data(idx, M::KindRole).toInt(), dlfake::kRowKind);
                QCOMPARE(m.data(idx, M::SectionRole).toString(), name);
                QCOMPARE(m.data(idx, M::SectionIndexRole).toInt(), s);
                QVERIFY(m.data(idx, M::LoadedRole).toBool());
                QVERIFY(!m.isEmptySectionRow(row));
                QCOMPARE(m.sectionOfRow(row), s);
                QCOMPARE(m.itemOfRow(row), i);
                QCOMPARE(m.rowOf(s, i), row);
            }
        }
        QCOMPARE(m.rowCount(), row);
        QCOMPARE(m.sectionCount(), int(list.sections.size()));
        QCOMPARE(dlfake::counters().outstanding(), int(list.sections.size()));
    }
};

#define CHECK_MATCHES(f)              \
    do {                              \
        (f).check();                  \
        if (QTest::currentTestFailed()) \
            return;                   \
    } while (false)

} // namespace

class UnitSectioned : public QObject
{
    Q_OBJECT
private Q_SLOTS:
    void init() { dlfake::reset(); }
    // Runs after the fixture is gone.
    void cleanup()
    {
        QCOMPARE(dlfake::counters().doubleReleased, 0);
        QCOMPARE(dlfake::counters().released, dlfake::counters().acquired);
        QCOMPARE(dlfake::counters().viewsReleased, 1);
        QCOMPARE(dlfake::counters().listsReleased, 1);
    }

    void initialLoad_data()
    {
        QTest::addColumn<bool>("insideCollect");
        QTest::newRow("after collect returns") << false;
        QTest::newRow("from inside collect") << true;
    }
    void initialLoad()
    {
        QFETCH(bool, insideCollect);
        Fixture f({{1, {10, 11}}, {2, {}}, {3, {30}}}, insideCollect);
        QCOMPARE(f.model->count(), 4);  // three items and one empty section row
        CHECK_MATCHES(f);
        QCOMPARE(dlfake::counters().acquired, 3);
    }

    void sectionInsertAndRemove()
    {
        Fixture f({{1, {10, 11}}, {3, {30}}});
        QSignalSpy counts(f.model, &M::countChanged);
        QSignalSpy applied(f.model, &M::deltaApplied);
        QSignalSpy resets(f.model, &QAbstractItemModel::modelReset);
        f.list.begin();
        f.list.insertSections(1, {{2, {20, 21, 22}}});
        CHECK_MATCHES(f);
        f.list.end();
        QCOMPARE(counts.size(), 1);
        QCOMPARE(applied.size(), 1);

        f.list.begin();
        f.list.insertSections(0, {{6, {}}});  // empty section
        CHECK_MATCHES(f);
        f.list.insertSections(4, {{4, {}}, {5, {50}}});  // two at the end, one empty
        CHECK_MATCHES(f);
        f.list.end();

        f.list.begin();
        f.list.removeSections(0, 1);  // empty
        CHECK_MATCHES(f);
        f.list.removeSections(1, 1);  // non-empty
        CHECK_MATCHES(f);
        f.list.removeSections(1, 3);  // a range with an empty section in it
        CHECK_MATCHES(f);
        f.list.end();
        QCOMPARE(resets.size(), 0);
    }

    void sectionMove_data()
    {
        QTest::addColumn<int>("from");
        QTest::addColumn<int>("to");
        for (int from = 0; from < 5; ++from)
            for (int to = 0; to < 5; ++to)
                QTest::addRow("%d to %d", from, to) << from << to;
    }
    void sectionMove()
    {
        QFETCH(int, from);
        QFETCH(int, to);
        Fixture f(mixedSections());
        QSignalSpy resets(f.model, &QAbstractItemModel::modelReset);
        f.list.begin();
        f.list.moveSection(from, to);
        f.list.end();
        CHECK_MATCHES(f);
        QCOMPARE(resets.size(), 0);
    }

    void itemOperations()
    {
        Fixture f({{1, {10, 11, 12}}, {2, {20, 21}}, {3, {}}});
        QSignalSpy resets(f.model, &QAbstractItemModel::modelReset);
        f.list.begin();
        f.list.insertItems(1, 1, {100, 101});
        CHECK_MATCHES(f);
        f.list.removeItems(1, 0, 1);
        CHECK_MATCHES(f);
        // forward, back, no-op, adjacent both ways
        for (auto [from, to] : {std::pair{0, 2}, {2, 0}, {1, 1}, {0, 1}, {1, 0}}) {
            f.list.moveItem(1, from, to);
            CHECK_MATCHES(f);
        }
        QSignalSpy changed(f.model, &QAbstractItemModel::dataChanged);
        f.list.updateItems(1, 1, 2);
        QCOMPARE(changed.size(), 1);
        QCOMPARE(changed[0][0].value<QModelIndex>().row(), 4);
        QCOMPARE(changed[0][1].value<QModelIndex>().row(), 5);
        CHECK_MATCHES(f);
        f.list.insertItems(2, 0, {300});  // into an empty section
        CHECK_MATCHES(f);
        f.list.removeItems(0, 0, 3);  // everything from the first
        CHECK_MATCHES(f);
        f.list.end();
        QCOMPARE(resets.size(), 0);
    }

    void sectionUpdatedAndPaging()
    {
        Fixture f({{1, {10}}, {2, {20}}});
        QSignalSpy headers(f.model, &M::headersChanged);
        QSignalSpy resets(f.model, &QAbstractItemModel::modelReset);
        f.model->requestMore(1);
        QCOMPARE(dlfake::requestCount(1, 1), 1);

        const int acquired = dlfake::counters().acquired;
        f.list.begin();
        f.list.updateSection(1, {20, 21, 22});  // growth
        f.list.end();
        QCOMPARE(dlfake::counters().acquired, acquired + 1);  // the successor header lease
        QCOMPARE(headers.size(), 1);
        CHECK_MATCHES(f);

        f.list.begin();
        f.list.updateSection(0, {});  // shrink to 0
        f.list.end();
        CHECK_MATCHES(f);
        f.model->requestMore(0);
        QCOMPARE(dlfake::requestCount(0, 0), 1);

        f.list.begin();
        f.list.updateSection(0, {5, 6});  // growth from 0
        CHECK_MATCHES(f);
        f.list.updateSection(1, {20});  // shrink
        f.list.end();
        CHECK_MATCHES(f);
        QCOMPARE(resets.size(), 0);
    }

    void reload()
    {
        Fixture f({{1, {10}}, {2, {20, 21}}});
        QSignalSpy resets(f.model, &QAbstractItemModel::modelReset);
        f.list.sections = {{9, {90}}, {8, {}}, {7, {70, 71}}};
        f.list.deliver();
        QCOMPARE(resets.size(), 1);
        CHECK_MATCHES(f);
    }

    // The structural notifications of each transition between an empty section and one with items.
    void emptyRowTransitions()
    {
        Fixture f({{1, {10}}, {2, {}}, {3, {30}}});
        QStringList log;
        connect(f.model, &QAbstractItemModel::rowsInserted, this, [&](const QModelIndex &, int a, int b) {
            log << QStringLiteral("ins(%1,%2)").arg(a).arg(b);
        });
        connect(f.model, &QAbstractItemModel::rowsRemoved, this, [&](const QModelIndex &, int a, int b) {
            log << QStringLiteral("rem(%1,%2)").arg(a).arg(b);
        });
        connect(f.model, &QAbstractItemModel::dataChanged, this,
                [&](const QModelIndex &a, const QModelIndex &b, const QList<int> &roles) {
                    log << QStringLiteral("chg(%1,%2)/%3").arg(a.row()).arg(b.row()).arg(roles.size());
                });
        QSignalSpy counts(f.model, &M::countChanged);
        QSignalSpy headers(f.model, &M::headersChanged);
        const auto step = [&](const std::function<void()> &op, const QStringList &expected) {
            log.clear();
            f.list.begin();
            op();
            f.list.end();
            QCOMPARE(log, expected);
            f.check();
        };
        step([&] { f.list.insertItems(1, 0, {20, 21}); }, {"rem(1,1)", "ins(1,2)"});
        if (QTest::currentTestFailed())
            return;
        QCOMPARE(counts.size(), 1);
        step([&] { f.list.removeItems(1, 0, 1); }, {"rem(1,1)"});  // one item left: no empty row
        step([&] { f.list.removeItems(1, 0, 1); }, {"rem(1,1)", "ins(1,1)"});
        QCOMPARE(counts.size(), 2);  // the last step kept the count
        step([&] { f.list.updateSection(1, {}); }, {"chg(1,1)/3"});  // header update of an empty section
        QCOMPARE(headers.size(), 1);
        step([&] { f.list.updateSection(1, {20, 21, 22}); }, {"rem(1,1)", "ins(1,3)"});
        step([&] { f.list.updateSection(1, {}); }, {"rem(1,3)", "ins(1,1)"});
    }

    void emptyRowIsNeverLeasedOrRequested()
    {
        Fixture f({{1, {}}});
        const int acquired = dlfake::counters().acquired;
        QCOMPARE(f.model->rowCount(), 1);
        QVERIFY(!f.model->acquireRow(0));
        f.model->requestRow(0);
        QCOMPARE(dlfake::requests().size(), size_t(0));

        deltalist::DeltaListRow row;
        row.setModel(f.model);
        row.setIndex(0);
        static_cast<QQmlParserStatus *>(&row)->componentComplete();
        QVERIFY(!row.loaded());
        QVERIFY(!row.value());
        QVERIFY(!row.key().isValid());
        QCOMPARE(dlfake::counters().acquired, acquired);
        QCOMPARE(dlfake::requests().size(), size_t(0));

        // The row at that index becomes an item, is leased, and goes back to the empty row.
        f.list.begin();
        f.list.insertItems(0, 0, {10});
        f.list.end();
        QVERIFY(row.loaded());
        QCOMPARE(dlfake::counters().outstanding(), 2);
        f.list.begin();
        f.list.removeItems(0, 0, 1);
        f.list.end();
        QVERIFY(!row.loaded());
        QCOMPARE(dlfake::requests().size(), size_t(0));
        CHECK_MATCHES(f);  // only the header lease is left

        // Requesting more of an empty section is still how a paged one starts.
        f.model->requestMore(0);
        QCOMPARE(dlfake::requestCount(0, 0), 1);
    }

    void deleteWhileFillingAnEmptySection_data()
    {
        QTest::addColumn<bool>("onInsert");
        QTest::newRow("on removing the empty row") << false;
        QTest::newRow("on inserting the items") << true;
    }
    void deleteWhileFillingAnEmptySection()
    {
        QFETCH(bool, onInsert);
        Fixture f({{1, {}}});
        f.tester.reset();
        const auto destroy = [&] {
            delete f.model;
            f.model = nullptr;
        };
        if (onInsert)
            connect(f.model, &QAbstractItemModel::rowsInserted, this, destroy);
        else
            connect(f.model, &QAbstractItemModel::rowsRemoved, this, destroy);
        f.list.begin();
        f.list.insertItems(0, 0, {11});
        QVERIFY(!f.model);
        f.list.end();
    }

    void failed()
    {
        Fixture f({{1, {10}}});
        QSignalSpy spy(f.model, &M::failed);
        f.list.fail("boom");
        QCOMPARE(spy.size(), 1);
        QCOMPARE(spy[0][0].toString(), QStringLiteral("boom"));
        QCOMPARE(spy[0][1].toInt(), int(DL_ERROR_EXCEPTION));
        QCOMPARE(dlfake::counters().errorsReleased, 1);
        CHECK_MATCHES(f);
    }

    void inconsistentDeltaResets()
    {
        Fixture f({{1, {10}}, {2, {20}}});
        QSignalSpy resets(f.model, &QAbstractItemModel::modelReset);
        f.list.begin();
        f.list.sections[0].items = {10, 11};
        f.list.sendItems(0, DL_ITEMS_REMOVE, 5, 9);  // out of range for the section's one item
        f.list.end();
        QCOMPARE(resets.size(), 1);
        CHECK_MATCHES(f);
    }

    void deleteFromRowsInsertedMidDelta()
    {
        Fixture f({{1, {10}}});
        CHECK_MATCHES(f);
        f.tester.reset();
        connect(f.model, &QAbstractItemModel::rowsInserted, this, [&] {
            delete f.model;  // direct, not deleteLater
            f.model = nullptr;
        });
        f.list.begin();
        f.list.insertItems(0, 1, {11});
        QVERIFY(!f.model);
        f.list.end();  // not delivered: the view is released
    }

    void rowAccessorsAndRowLeases()
    {
        Fixture f({{1, {10}}});
        const auto names = f.model->roleNames().values();
        for (const char *name : {"kind", "key", "loaded", "row", "section", "sectionIndex"})
            QVERIFY2(names.contains(name), name);
        QVERIFY(!f.model->headerAt(5));
        QVERIFY(!f.model->isEmptySectionRow(0));
        QVERIFY(!f.model->isEmptySectionRow(1));
        QCOMPARE(f.model->headerKind(5), -1);
        QCOMPARE(f.model->sectionOfRow(1), -1);
        QCOMPARE(f.model->rowKind(0), dlfake::kRowKind);
        dl_lease *lease = f.model->acquireRow(0);
        QVERIFY(lease);
        QCOMPARE(dlfake::leaseKey(dl_lease_item(lease)), int64_t(10));
        dl_lease_release(lease);
        CHECK_MATCHES(f);
    }
};

QTEST_MAIN(UnitSectioned)
#include "tst_unit_sectioned.moc"
