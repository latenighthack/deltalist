// DeltaListModel over the fake flat ABI, watched by QAbstractItemModelTester.
#include "fake_abi.h"

#include <deltalist/qt/DeltaListModel.h>

#include <QAbstractItemModelTester>
#include <QSignalSpy>
#include <QtTest>

#include <memory>

using deltalist::DeltaListModel;

namespace {

struct Fixture {
    dl_list list;
    DeltaListModel *model;
    std::unique_ptr<QAbstractItemModelTester> tester;

    explicit Fixture(const std::vector<int64_t> &keys = {0, 1, 2, 3, 4})
        : list(keys)
        , model(new DeltaListModel(&list))
        , tester(std::make_unique<QAbstractItemModelTester>(model, QAbstractItemModelTester::FailureReportingMode::QtTest))
    {
    }
    ~Fixture()
    {
        tester.reset();
        delete model;
    }
};

std::vector<int64_t> modelKeys(const DeltaListModel &m)
{
    std::vector<int64_t> r;
    for (int i = 0; i < m.rowCount(); ++i) {
        const QVariant k = m.data(m.index(i), DeltaListModel::KeyRole);
        r.push_back(k.isValid() ? k.toLongLong() : -1);
    }
    return r;
}

} // namespace

class UnitListModel : public QObject
{
    Q_OBJECT
private Q_SLOTS:
    void init() { dlfake::reset(); }
    void cleanup() { QCOMPARE(dlfake::counters().doubleReleased, 0); }

    void initialLoad_data()
    {
        QTest::addColumn<bool>("insideCollect");
        QTest::newRow("from inside collect") << true;
        QTest::newRow("after collect returns") << false;
    }
    void initialLoad()
    {
        QFETCH(bool, insideCollect);
        dl_list list({7, 8, 9});
        list.reloadOnCollect = insideCollect;
        DeltaListModel model(&list);
        QAbstractItemModelTester tester(&model, QAbstractItemModelTester::FailureReportingMode::QtTest);
        if (!insideCollect) {
            QCOMPARE(model.count(), 0);
            list.deliver();
        }
        QCOMPARE(model.count(), 3);
        QCOMPARE(modelKeys(model), list.keys());
        QCOMPARE(model.data(model.index(0), DeltaListModel::KindRole).toInt(), dlfake::kRowKind);
        QVERIFY(model.data(model.index(0), DeltaListModel::LoadedRole).toBool());
    }

    void insertAndRemove()
    {
        Fixture f;
        QSignalSpy inserted(f.model, &QAbstractItemModel::rowsInserted);
        QSignalSpy removed(f.model, &QAbstractItemModel::rowsRemoved);
        f.list.begin();
        f.list.insert(2, {10, 11});
        f.list.end();
        QCOMPARE(modelKeys(*f.model), f.list.keys());
        QCOMPARE(inserted.size(), 1);
        QCOMPARE(inserted[0][1].toInt(), 2);
        QCOMPARE(inserted[0][2].toInt(), 3);
        f.list.begin();
        f.list.remove(1, 3);
        f.list.end();
        QCOMPARE(modelKeys(*f.model), f.list.keys());
        QCOMPARE(removed.size(), 1);
        QCOMPARE(removed[0][1].toInt(), 1);
        QCOMPARE(removed[0][2].toInt(), 3);
    }

    void singleMove_data()
    {
        QTest::addColumn<int>("from");
        QTest::addColumn<int>("to");
        for (int from = 0; from < 5; ++from)
            for (int to = 0; to < 5; ++to)
                QTest::addRow("%d to %d", from, to) << from << to;
    }
    void singleMove()
    {
        QFETCH(int, from);
        QFETCH(int, to);
        Fixture f;
        QSignalSpy moved(f.model, &QAbstractItemModel::rowsMoved);
        QSignalSpy resets(f.model, &QAbstractItemModel::modelReset);
        QSignalSpy applied(f.model, &DeltaListModel::deltaApplied);
        f.list.begin();
        f.list.move(from, to);
        f.list.end();
        QCOMPARE(modelKeys(*f.model), f.list.keys());
        QCOMPARE(moved.size(), from == to ? 0 : 1);
        QCOMPARE(resets.size(), 0);
        QCOMPARE(applied.size(), 1);
    }

    // A multi-item move arrives as single moves in one delta.
    void multiItemMove()
    {
        Fixture f;
        QSignalSpy moved(f.model, &QAbstractItemModel::rowsMoved);
        QSignalSpy applied(f.model, &DeltaListModel::deltaApplied);
        f.list.begin();
        for (int i = 0; i < 3; ++i) {
            f.list.move(0, 4);
            QCOMPARE(modelKeys(*f.model), f.list.keys());
        }
        f.list.end();
        QCOMPARE(f.list.keys(), (std::vector<int64_t>{3, 4, 0, 1, 2}));
        QCOMPARE(moved.size(), 3);
        QCOMPARE(applied.size(), 1);
    }

    void mixedDelta()
    {
        Fixture f;
        QSignalSpy resets(f.model, &QAbstractItemModel::modelReset);
        QSignalSpy applied(f.model, &DeltaListModel::deltaApplied);
        f.list.begin();
        f.list.insert(0, {20, 21, 22});
        QCOMPARE(modelKeys(*f.model), f.list.keys());
        f.list.move(4, 0);
        QCOMPARE(modelKeys(*f.model), f.list.keys());
        f.list.remove(2, 1);
        QCOMPARE(modelKeys(*f.model), f.list.keys());
        f.list.update(0, 2);
        QCOMPARE(applied.size(), 0);
        f.list.end();
        QCOMPARE(modelKeys(*f.model), f.list.keys());
        QCOMPARE(resets.size(), 0);
        QCOMPARE(applied.size(), 1);
    }

    void updateNamesTheRoles()
    {
        Fixture f;
        QSignalSpy changed(f.model, &QAbstractItemModel::dataChanged);
        f.list.begin();
        f.list.update(1, 2);
        f.list.end();
        QCOMPARE(changed.size(), 1);
        QCOMPARE(changed[0][0].value<QModelIndex>().row(), 1);
        QCOMPARE(changed[0][1].value<QModelIndex>().row(), 2);
        const auto roles = changed[0][2].value<QList<int>>();
        for (int role : {DeltaListModel::KindRole, DeltaListModel::KeyRole, DeltaListModel::LoadedRole, DeltaListModel::RowRole})
            QVERIFY2(roles.contains(role), qPrintable(QString::number(role)));
    }

    void reloadWithSameCountResets()
    {
        Fixture f;
        QSignalSpy resets(f.model, &QAbstractItemModel::modelReset);
        QSignalSpy counts(f.model, &DeltaListModel::countChanged);
        f.list.entries[0].key = 99;
        f.list.deliver();
        QCOMPARE(resets.size(), 1);
        QCOMPARE(counts.size(), 0);
        QCOMPARE(modelKeys(*f.model), f.list.keys());
    }

    void unloadedSlot()
    {
        Fixture f;
        f.list.entries[1].loaded = false;
        f.list.begin();
        f.list.update(1, 1);
        f.list.end();
        const QModelIndex idx = f.model->index(1);
        QCOMPARE(f.model->data(idx, DeltaListModel::KindRole).toInt(), -1);
        QCOMPARE(f.model->data(idx, DeltaListModel::LoadedRole).toBool(), false);
        QVERIFY(!f.model->data(idx, DeltaListModel::KeyRole).isValid());
        // Reading roles neither pins nor requests.
        QCOMPARE(dlfake::counters().acquired, 0);
        QVERIFY(dlfake::requests().empty());
    }

    void rowRegistry()
    {
        Fixture f;
        QObject row;
        QSignalSpy changed(f.model, &QAbstractItemModel::dataChanged);
        const QVariant key = QVariant::fromValue<qint64>(2);
        f.model->registerRow(key, &row, 2);
        QCOMPARE(f.model->data(f.model->index(2), DeltaListModel::RowRole).value<QObject *>(), &row);
        QCOMPARE(f.model->rowForKey(key), &row);
        QCOMPARE(changed.size(), 1);
        f.model->unregisterRow(key, &row, 2);
        QCOMPARE(f.model->data(f.model->index(2), DeltaListModel::RowRole).value<QObject *>(), nullptr);
        QCOMPARE(changed.size(), 2);
    }

    void failedDeliversMessageAndReleasesError()
    {
        Fixture f;
        QSignalSpy failed(f.model, &DeltaListModel::failed);
        f.list.fail("boom", DL_ERROR_CANCELLED);
        QCOMPARE(failed.size(), 1);
        QCOMPARE(failed[0][0].toString(), QStringLiteral("boom"));
        QCOMPARE(failed[0][1].toInt(), int(DL_ERROR_CANCELLED));
        QCOMPARE(dlfake::counters().errorsReleased, 1);
    }

    void countChanged()
    {
        Fixture f;
        QSignalSpy counts(f.model, &DeltaListModel::countChanged);
        f.list.begin();
        f.list.insert(0, {10});
        f.list.insert(0, {11});
        QCOMPARE(counts.size(), 0);  // only once the delta is complete
        f.list.end();
        QCOMPARE(counts.size(), 1);
        QCOMPARE(f.model->count(), 7);
        f.list.begin();
        f.list.move(0, 3);
        f.list.end();
        QCOMPARE(counts.size(), 1);
        f.list.begin();
        f.list.remove(0, 7);
        f.list.end();
        QCOMPARE(counts.size(), 2);
        QCOMPARE(f.model->count(), 0);
    }

    void deleteReleasesViewAndListOnce()
    {
        dl_list list({1, 2});
        auto *model = new DeltaListModel(&list);
        QCOMPARE(dlfake::counters().viewsReleased, 0);
        delete model;
        QCOMPARE(dlfake::counters().viewsReleased, 1);
        QCOMPARE(dlfake::counters().listsReleased, 1);
    }

    void deleteFromSlot_data()
    {
        QTest::addColumn<int>("signal");
        QTest::newRow("rowsInserted") << 0;
        QTest::newRow("rowsMoved") << 1;
        QTest::newRow("deltaApplied") << 2;
    }
    void deleteFromSlot()
    {
        QFETCH(int, signal);
        dl_list list({0, 1, 2, 3});
        QPointer<DeltaListModel> model = new DeltaListModel(&list);
        auto kill = [&] { delete model.data(); };
        switch (signal) {
        case 0: connect(model, &QAbstractItemModel::rowsInserted, this, kill); break;
        case 1: connect(model, &QAbstractItemModel::rowsMoved, this, kill); break;
        default: connect(model, &DeltaListModel::deltaApplied, this, kill); break;
        }
        list.begin();
        if (signal == 1)
            list.move(0, 2);
        else
            list.insert(1, {50});
        list.end();  // not delivered if the view is already released
        QVERIFY(!model);
        QCOMPARE(dlfake::counters().viewsReleased, 1);
        QCOMPARE(dlfake::counters().listsReleased, 1);
    }
};

QTEST_GUILESS_MAIN(UnitListModel)
#include "tst_unit_listmodel.moc"
