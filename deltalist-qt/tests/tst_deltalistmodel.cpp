// DeltaListModel / ViewModelListModel against the scripted flat lists of libdeltalist_demo: every callback maps to the
// matching QAbstractItemModelTester-clean notification, reads during a delta return running-coordinate values.
#include "DlTestSupport.h"

using namespace dlt;
using deltalist::LeasingListModel;

#define VERIFY_CLEAN(f) QVERIFY2((f).rec->errors.isEmpty(), qPrintable((f).rec->errors.join(QLatin1Char('\n'))))

class tst_DeltaListModel : public QObject
{
    Q_OBJECT
private slots:
    void cleanup() { DLT_VERIFY_NO_LEASES(); }

    void initialReload()
    {
        auto f = FlatFixture::ints({10, 20, 30});
        QCOMPARE(f.model->rowCount(), 3);
        QCOMPARE(f.model->count(), 3);
        QCOMPARE(f.rec->intKeys(), (QList<qint64>{10, 20, 30}));
        for (int i = 0; i < 3; ++i) {
            const QModelIndex idx = f.model->index(i);
            QCOMPARE(f.model->data(idx, LeasingListModel::KindRole).toInt(), 0);
            QCOMPARE(f.model->data(idx, LeasingListModel::LoadedRole).toBool(), true);
            QVERIFY(f.model->data(idx, LeasingListModel::RowRole).value<QObject *>() == nullptr);
        }
        QVERIFY(f.model->view() != nullptr);
        QCOMPARE(dltest_live_leases(), qint64(0));  // reading roles never pins
    }

    void roleNamesAndBounds()
    {
        auto f = FlatFixture::ints({1, 2});
        const auto names = f.model->roleNames();
        QCOMPARE(names.value(LeasingListModel::KindRole), QByteArray("kind"));
        QCOMPARE(names.value(LeasingListModel::KeyRole), QByteArray("key"));
        QCOMPARE(names.value(LeasingListModel::LoadedRole), QByteArray("loaded"));
        QCOMPARE(names.value(LeasingListModel::RowRole), QByteArray("row"));
        QVERIFY(!f.model->data(QModelIndex(), LeasingListModel::KeyRole).isValid());
        QVERIFY(!f.model->data(f.model->index(1), Qt::DisplayRole).isValid());
        QCOMPARE(f.model->rowCount(f.model->index(0)), 0);  // flat: no children
        QCOMPARE(f.model->rowKey(5), QVariant());
        QCOMPARE(f.model->rowKind(5), -1);
        QVERIFY(!f.model->isRowLoaded(5));
        QVERIFY(f.model->acquireRow(5) == nullptr);
    }

    void insert_data()
    {
        QTest::addColumn<int>("index");
        QTest::addColumn<QList<qint64>>("keys");
        QTest::addColumn<QStringList>("log");
        QTest::addColumn<QList<qint64>>("expected");
        QTest::newRow("head") << 0 << QList<qint64>{100} << QStringList{"ins(0,0)"} << QList<qint64>{100, 0, 1, 2, 3};
        QTest::newRow("middle") << 2 << QList<qint64>{100, 101} << QStringList{"ins(2,3)"} << QList<qint64>{0, 1, 100, 101, 2, 3};
        QTest::newRow("tail") << 4 << QList<qint64>{100, 101, 102} << QStringList{"ins(4,6)"} << QList<qint64>{0, 1, 2, 3, 100, 101, 102};
    }
    void insert()
    {
        QFETCH(int, index);
        QFETCH(QList<qint64>, keys);
        QFETCH(QStringList, log);
        QFETCH(QList<qint64>, expected);
        auto f = FlatFixture::ints({0, 1, 2, 3});
        QCOMPARE(f.insert(index, keys), 0);
        QCOMPARE(f.rows(), 4);  // delivered on a later pump, never inside the call
        pump();
        QCOMPARE(f.rec->log, log);
        QCOMPARE(f.rec->intKeys(), expected);
        VERIFY_CLEAN(f);
    }

    void remove_data()
    {
        QTest::addColumn<int>("index");
        QTest::addColumn<int>("n");
        QTest::addColumn<QStringList>("log");
        QTest::addColumn<QList<qint64>>("expected");
        QTest::newRow("head") << 0 << 1 << QStringList{"rem(0,0)"} << QList<qint64>{1, 2, 3, 4};
        QTest::newRow("middle range") << 1 << 3 << QStringList{"rem(1,3)"} << QList<qint64>{0, 4};
        QTest::newRow("tail") << 4 << 1 << QStringList{"rem(4,4)"} << QList<qint64>{0, 1, 2, 3};
        QTest::newRow("all") << 0 << 5 << QStringList{"rem(0,4)"} << QList<qint64>{};
    }
    void remove()
    {
        QFETCH(int, index);
        QFETCH(int, n);
        QFETCH(QStringList, log);
        QFETCH(QList<qint64>, expected);
        auto f = FlatFixture::ints({0, 1, 2, 3, 4});
        QCOMPARE(f.remove(index, n), 0);
        pump();
        QCOMPARE(f.rec->log, log);
        QCOMPARE(f.rec->intKeys(), expected);
        VERIFY_CLEAN(f);
    }

    void invalidScriptCallsChangeNothing()
    {
        auto f = FlatFixture::ints({0, 1});
        QCOMPARE(f.remove(0, 9), -1);
        pump();
        QVERIFY(f.rec->log.isEmpty());
    }

    // Every (from, to) pair of a 6 item list: the destination of beginMoveRows is in coordinates before the move.
    void moveEveryPair_data()
    {
        QTest::addColumn<int>("from");
        QTest::addColumn<int>("to");
        for (int from = 0; from < 6; ++from)
            for (int to = 0; to < 6; ++to)
                if (from != to)
                    QTest::addRow("%d->%d", from, to) << from << to;
    }
    void moveEveryPair()
    {
        QFETCH(int, from);
        QFETCH(int, to);
        auto f = FlatFixture::ints({0, 1, 2, 3, 4, 5});
        QCOMPARE(f.move(from, to), 0);
        pump();
        const int dest = to > from ? to + 1 : to;
        QCOMPARE(f.rec->log, QStringList{QStringLiteral("mov(%1,%1->%2)").arg(from).arg(dest)});
        QList<qint64> expected = {0, 1, 2, 3, 4, 5};
        expected.insert(to, expected.takeAt(from));
        QCOMPARE(f.rec->intKeys(), expected);
        QCOMPARE(f.rows(), 6);
        VERIFY_CLEAN(f);
    }

    void moveRangeUpIsSplitIntoSingleMoves()
    {
        // [0..7]: the three items at 4..6 move to index 1: three single moves, each in running coordinates.
        auto f = FlatFixture::range(8);
        QCOMPARE(f.moveRange(4, 3, 1), 0);
        pump();
        QCOMPARE(f.rec->log, (QStringList{"mov(4,4->1)", "mov(5,5->2)", "mov(6,6->3)"}));
        QCOMPARE(f.rec->states.size(), 3);
        QCOMPARE(f.rec->states.at(0), (QList<QVariant>{0, 4, 1, 2, 3, 5, 6, 7}));  // running coordinates after each callback
        QCOMPARE(f.rec->states.at(1), (QList<QVariant>{0, 4, 5, 1, 2, 3, 6, 7}));
        QCOMPARE(f.rec->states.at(2), (QList<QVariant>{0, 4, 5, 6, 1, 2, 3, 7}));
        QCOMPARE(f.rec->intKeys(), (QList<qint64>{0, 4, 5, 6, 1, 2, 3, 7}));
        VERIFY_CLEAN(f);
    }

    void moveRangeDownIsSplitIntoSingleMoves()
    {
        // The three items at 1..3 move to index 4 (after removal): a forward block move, split into single moves.
        auto f = FlatFixture::range(8);
        QCOMPARE(f.moveRange(1, 3, 4), 0);
        pump();
        QCOMPARE(f.rec->log, (QStringList{"mov(1,1->7)", "mov(1,1->7)", "mov(1,1->7)"}));
        QCOMPARE(f.rec->intKeys(), (QList<qint64>{0, 4, 5, 6, 1, 2, 3, 7}));
        QVERIFY(f.rec->errors.isEmpty());
        QCOMPARE(f.rec->states.size(), 3);
    }

    void moveRangeOfOneIsOneMove()
    {
        auto f = FlatFixture::range(6);
        QCOMPARE(f.moveRange(1, 1, 4), 0);
        pump();
        QCOMPARE(f.rec->log, QStringList{"mov(1,1->5)"});
        VERIFY_CLEAN(f);
    }

    void updateIsDataChanged()
    {
        auto f = FlatFixture::ints({5, 6, 7});
        QSignalSpy applied(f.model, &LeasingListModel::deltaApplied);
        dl_lease *before = f.model->acquireRow(1);
        QVERIFY(before != nullptr);
        QCOMPARE(leasedItem(before), (std::pair<qint64, qint64>{6, 0}));
        QCOMPARE(f.update(1), 0);
        pump();
        QCOMPARE(itemAt(f.model, 1), (std::pair<qint64, qint64>{6, 1}));     // a re-acquired lease has the new version
        QCOMPARE(leasedItem(before), (std::pair<qint64, qint64>{6, 0}));     // the held one keeps its item
        dl_lease_release(before);
        QCOMPARE(f.rec->log, QStringList{"chg(1,1)"});
        QCOMPARE(f.rec->intKeys(), (QList<qint64>{5, 6, 7}));  // same key, different version
        QCOMPARE(applied.count(), 1);
        VERIFY_CLEAN(f);
    }

    void updateDataChangedCarriesTheItemRoles()
    {
        // A DelegateChooser on `kind` only re-chooses when the roles include it (an empty list is ignored).
        auto f = FlatFixture::softEmpty(4);
        QList<int> roles;
        connect(f.model, &QAbstractItemModel::dataChanged, this, [&](const QModelIndex &, const QModelIndex &, const QList<int> &r) { roles = r; });
        QCOMPARE(dltest_soft_load(f.ctl, 1, 1), 0);
        pump();
        disconnect(f.model, nullptr, this, nullptr);
        for (int role : {int(LeasingListModel::KindRole), int(LeasingListModel::KeyRole), int(LeasingListModel::LoadedRole), int(LeasingListModel::RowRole)})
            QVERIFY2(roles.contains(role), qPrintable(QString::number(role)));
        roles.clear();
        auto g = FlatFixture::ints({1, 2});
        connect(g.model, &QAbstractItemModel::dataChanged, this, [&](const QModelIndex &, const QModelIndex &, const QList<int> &r) { roles = r; });
        g.update(0);
        pump();
        disconnect(g.model, nullptr, this, nullptr);
        QVERIFY(roles.contains(LeasingListModel::KindRole));
    }

    void setRemovesAndInsertsTheMiddle()
    {
        auto f = FlatFixture::range(8);
        QCOMPARE(f.set({0, 9, 10, 7}), 0);
        pump();
        QCOMPARE(f.rec->log, (QStringList{"rem(1,6)", "ins(1,2)"}));
        // Reads between the two callbacks see the list after the first only.
        QCOMPARE(f.rec->states.at(0), (QList<QVariant>{0, 7}));
        QCOMPARE(f.rec->states.at(1), (QList<QVariant>{0, 9, 10, 7}));
        VERIFY_CLEAN(f);
    }

    void reloadIsAModelReset()
    {
        auto f = FlatFixture::range(4);
        QSignalSpy count(f.model, &LeasingListModel::countChanged);
        QSignalSpy reset(f.model, &QAbstractItemModel::modelReset);
        QCOMPARE(f.reload({4, 5}), 0);
        pump();
        QCOMPARE(f.rec->log, QStringList{"reset"});
        QCOMPARE(reset.count(), 1);
        QCOMPARE(count.count(), 1);
        QCOMPARE(f.rec->intKeys(), (QList<qint64>{4, 5}));
        QCOMPARE(f.reload({7, 8}), 0);  // same size: still a reset (the rows may all be different), no countChanged
        pump();
        QCOMPARE(reset.count(), 2);
        QCOMPARE(count.count(), 1);
        QCOMPARE(f.rec->intKeys(), (QList<qint64>{7, 8}));
        VERIFY_CLEAN(f);
    }

    void countChangedAndDeltaAppliedOncePerDelta()
    {
        auto f = FlatFixture::range(8);
        QSignalSpy count(f.model, &LeasingListModel::countChanged);
        QSignalSpy applied(f.model, &LeasingListModel::deltaApplied);
        f.set({0, 9, 10, 7});  // two callbacks, one delta, net -4
        pump();
        QCOMPARE(f.rec->log.size(), 2);
        QCOMPARE(applied.count(), 1);
        QCOMPARE(count.count(), 1);
        f.set({0, 5, 6, 7});  // two callbacks, count unchanged
        pump();
        QCOMPARE(applied.count(), 2);
        QCOMPARE(count.count(), 1);
        QCOMPARE(f.model->count(), 4);
        f.moveRange(2, 2, 0);  // two single moves, one delta
        pump();
        QCOMPARE(applied.count(), 3);
        VERIFY_CLEAN(f);
    }

    void stringKeys()
    {
        auto f = FlatFixture::strings({"a", "b", "c"});
        QCOMPARE(f.rec->stringKeys(), (QStringList{"a", "b", "c"}));
        QCOMPARE(f.rec->keys().first().typeId(), int(QMetaType::QString));
        const char *x = "x", *y = "yy";
        const char *const ins[] = {x, y};
        QCOMPARE(dltest_flat_insert_strings(f.ctl, 1, ins, 2), 0);
        pump();
        QCOMPARE(f.rec->log, QStringList{"ins(1,2)"});
        QCOMPARE(f.rec->stringKeys(), (QStringList{"a", "x", "yy", "b", "c"}));
        QCOMPARE(f.move(0, 4), 0);
        pump();
        QCOMPARE(f.rec->stringKeys(), (QStringList{"x", "yy", "b", "c", "a"}));
        const char *const next[] = {"x", "q", "a"};
        QCOMPARE(dltest_flat_set_strings(f.ctl, next, 3), 0);
        pump();
        QCOMPARE(f.rec->stringKeys(), (QStringList{"x", "q", "a"}));
        QCOMPARE(f.remove(1, 1), 0);
        pump();
        QCOMPARE(f.rec->stringKeys(), (QStringList{"x", "a"}));
        VERIFY_CLEAN(f);
    }

    void unicodeStringKeys()
    {
        auto f = FlatFixture::strings({QString::fromUtf8("caf\xc3\xa9"), QString::fromUtf8("\xe2\x82\xac"), QStringLiteral("a b")});
        QCOMPARE(f.rec->stringKeys(), (QStringList{QString::fromUtf8("caf\xc3\xa9"), QString::fromUtf8("\xe2\x82\xac"), QStringLiteral("a b")}));
    }

    void readsInsideNotificationsSeeRunningCoordinates()
    {
        // Slots connected to the completed signals read keys of the affected rows and of their neighbours.
        auto f = FlatFixture::range(6);
        QStringList problems;
        auto keyAt = [&](int row) { return f.model->data(f.model->index(row), LeasingListModel::KeyRole).toLongLong(); };
        connect(f.model, &QAbstractItemModel::rowsInserted, this, [&](const QModelIndex &, int a, int b) {
            if (f.model->rowCount() != 8) problems << "insert: rowCount";
            if (keyAt(a) != 100 || keyAt(b) != 101) problems << "insert: new rows";
            if (keyAt(a - 1) != 1 || keyAt(b + 1) != 2) problems << "insert: neighbours";
        });
        f.insert(2, {100, 101});
        pump();
        disconnect(f.model, nullptr, this, nullptr);

        connect(f.model, &QAbstractItemModel::rowsRemoved, this, [&](const QModelIndex &, int a, int b) {
            if (f.model->rowCount() != 5) problems << "remove: rowCount";
            if (a != 1 || b != 3) problems << "remove: range";
            if (keyAt(0) != 0 || keyAt(a) != 2 || keyAt(a + 1) != 3 || keyAt(4) != 5) problems << "remove: neighbours";
        });
        f.remove(1, 3);
        pump();
        disconnect(f.model, nullptr, this, nullptr);

        connect(f.model, &QAbstractItemModel::rowsMoved, this, [&](const QModelIndex &, int s, int e, const QModelIndex &, int d) {
            if (s != 4 || e != 4 || d != 1) problems << "move: signal args";
            if (keyAt(1) != 5 || keyAt(2) != 2 || keyAt(0) != 0 || keyAt(4) != 4) problems << "move: running order";  // [0,5,2,3,4]
        });
        f.move(4, 1);
        pump();
        disconnect(f.model, nullptr, this, nullptr);

        connect(f.model, &QAbstractItemModel::dataChanged, this, [&](const QModelIndex &tl, const QModelIndex &br) {
            if (tl.row() != 2 || br.row() != 2) problems << "update: range";
            if (keyAt(2) != 2) problems << "update: key";
        });
        f.update(2);
        pump();
        disconnect(f.model, nullptr, this, nullptr);
        QVERIFY2(problems.isEmpty(), qPrintable(problems.join(QLatin1Char(','))));
        QCOMPARE(f.rec->intKeys(), (QList<qint64>{0, 5, 2, 3, 4}));
        VERIFY_CLEAN(f);
    }

    void readsBetweenCallbacksOfOneDelta()
    {
        // A delta of several callbacks: a slot on the first sees the list after the first only (not the final one).
        auto f = FlatFixture::range(6);
        QList<QList<qint64>> seen;
        auto snapshot = [&] {
            QList<qint64> keys;
            for (int i = 0; i < f.model->rowCount(); ++i)
                keys << f.model->data(f.model->index(i), LeasingListModel::KeyRole).toLongLong();
            seen << keys;
        };
        connect(f.model, &QAbstractItemModel::rowsRemoved, this, snapshot);
        connect(f.model, &QAbstractItemModel::rowsInserted, this, snapshot);
        f.set({0, 1, 20, 21, 22, 5});  // remove(2,3) then insert(2,3)
        pump();
        disconnect(f.model, nullptr, this, nullptr);
        QCOMPARE(seen.size(), 2);
        QCOMPARE(seen.at(0), (QList<qint64>{0, 1, 5}));
        QCOMPARE(seen.at(1), (QList<qint64>{0, 1, 20, 21, 22, 5}));
        VERIFY_CLEAN(f);
    }

    void aboutToBeSignalsReadPostCallbackRows()
    {
        // Documented behaviour: reads in rowsAboutToBe... see the ABI's post-callback rows.
        auto f = FlatFixture::ints({0, 1, 2});
        qint64 inAbout = -1;
        connect(f.model, &QAbstractItemModel::rowsAboutToBeInserted, this, [&] {
            inAbout = f.model->data(f.model->index(1), LeasingListModel::KeyRole).toLongLong();
        });
        f.insert(1, {50});
        pump();
        disconnect(f.model, nullptr, this, nullptr);
        QCOMPARE(inAbout, qint64(50));
        VERIFY_CLEAN(f);
    }

    void softSlotsRoles()
    {
        auto f = FlatFixture::soft({10, 11, 12, 13}, {true, false, true, false});
        QCOMPARE(f.rows(), 4);
        const QList<bool> loaded = {true, false, true, false};
        for (int i = 0; i < 4; ++i) {
            const QModelIndex idx = f.model->index(i);
            QCOMPARE(f.model->data(idx, LeasingListModel::LoadedRole).toBool(), loaded[i]);
            QCOMPARE(f.model->data(idx, LeasingListModel::KindRole).toInt(), loaded[i] ? 0 : -1);
            QCOMPARE(f.model->data(idx, LeasingListModel::KeyRole).isValid(), loaded[i]);
            QCOMPARE(f.model->isRowLoaded(i), loaded[i]);
        }
        QVERIFY(f.model->acquireRow(1) == nullptr);  // an unloaded slot has nothing to lease
        QVERIFY(f.softRequests().isEmpty());          // reading roles never requests
        QCOMPARE(dltest_live_leases(), qint64(0));
        VERIFY_CLEAN(f);
    }

    void softLoadIsDataChanged()
    {
        auto f = FlatFixture::softEmpty(6);
        QVERIFY(f.rec->keys().at(0) == QVariant());
        QCOMPARE(dltest_soft_load(f.ctl, 1, 2), 0);
        pump();
        QCOMPARE(f.rec->log, QStringList{"chg(1,2)"});
        QCOMPARE(f.model->data(f.model->index(1), LeasingListModel::KeyRole).toLongLong(), qint64(1));
        QCOMPARE(f.model->data(f.model->index(2), LeasingListModel::LoadedRole).toBool(), true);
        QCOMPARE(f.model->data(f.model->index(3), LeasingListModel::LoadedRole).toBool(), false);
        VERIFY_CLEAN(f);
    }

    void requestAndRequestVisibleRecordWithoutAcquiring()
    {
        auto f = FlatFixture::softEmpty(8);
        f.model->requestVisible(2, 4);
        QCOMPARE(f.softRequests(), (QList<qint64>{2, 3, 4}));
        dltest_soft_clear_requests(f.ctl);
        f.model->request(6);
        f.model->requestRow(7);
        QCOMPARE(f.softRequests(), (QList<qint64>{6, 7}));
        f.model->request(99);  // out of range: ignored by the adapter
        QCOMPARE(f.softRequests().size(), 2);
        QCOMPARE(dltest_live_leases(), qint64(0));
        // loading the requested slots (as the source would) is a data change
        QCOMPARE(dltest_soft_load_requested(f.ctl), qint64(2));
        pump();
        QVERIFY(f.softRequests().isEmpty());
        QCOMPARE(f.model->data(f.model->index(6), LeasingListModel::LoadedRole).toBool(), true);
        VERIFY_CLEAN(f);
    }

    void emptyRowIsAnOrdinaryRowOfKindOne()
    {
        auto f = FlatFixture::emptyRow();
        QCOMPARE(f.rows(), 1);
        QCOMPARE(f.model->data(f.model->index(0), LeasingListModel::KindRole).toInt(), 1);
        QCOMPARE(f.model->data(f.model->index(0), LeasingListModel::KeyRole).toString(), QStringLiteral("empty-row"));
        QVERIFY(f.model->isRowLoaded(0));
        QCOMPARE(f.insert(0, {5, 6}), 0);  // the empty row is replaced (delivered as a reload)
        pump();
        QCOMPARE(f.rec->log, QStringList{"reset"});
        QCOMPARE(f.rec->intKeys(), (QList<qint64>{5, 6}));
        QCOMPARE(f.model->data(f.model->index(0), LeasingListModel::KindRole).toInt(), 0);
        QCOMPARE(f.remove(0, 2), 0);
        pump();
        QCOMPARE(f.rows(), 1);
        QCOMPARE(f.model->data(f.model->index(0), LeasingListModel::KindRole).toInt(), 1);
        QCOMPARE(f.model->data(f.model->index(0), LeasingListModel::KeyRole).toString(), QStringLiteral("empty-row"));
        VERIFY_CLEAN(f);
    }

    void rowObjectsOnlyForMountedRows()
    {
        // `row` is null until a DeltaListRow registers an object under the key.
        auto f = FlatFixture::ints({1, 2});
        QObject obj;
        QSignalSpy registry(f.model, &LeasingListModel::rowRegistryChanged);
        QSignalSpy changed(f.model, &QAbstractItemModel::dataChanged);
        f.model->registerRow(QVariant::fromValue<qint64>(2), &obj, 1);
        QCOMPARE(registry.count(), 1);
        QCOMPARE(changed.count(), 1);
        QCOMPARE(f.model->data(f.model->index(1), LeasingListModel::RowRole).value<QObject *>(), &obj);
        QVERIFY(f.model->data(f.model->index(0), LeasingListModel::RowRole).value<QObject *>() == nullptr);
        f.model->unregisterRow(QVariant::fromValue<qint64>(2), &obj, 1);
        QVERIFY(f.model->data(f.model->index(1), LeasingListModel::RowRole).value<QObject *>() == nullptr);
    }

    void failedSourceEmitsFailed()
    {
        auto f = FlatFixture::failing("boom from source");
        QSignalSpy failed(f.model, &deltalist::DeltaListModel::failed);
        QCOMPARE(dltest_fail(f.ctl), 0);
        pump();
        QCOMPARE(failed.count(), 1);
        QVERIFY(failed.first().at(0).toString().contains(QStringLiteral("boom from source")));
        pump();
        QCOMPARE(failed.count(), 1);  // once
    }

    void nullSourceIsAnEmptyModel()
    {
        deltalist::DeltaListModel model(nullptr);
        QCOMPARE(model.rowCount(), 0);
        QVERIFY(model.view() == nullptr);
        model.requestVisible(0, 3);  // no-ops
        model.request(0);
    }

    void manyDeltasInOnePump()
    {
        // Several deltas queued before one pump arrive in order, each as its own begin/end.
        auto f = FlatFixture::ints({0, 1, 2});
        QSignalSpy applied(f.model, &LeasingListModel::deltaApplied);
        f.insert(3, {3});
        f.insert(0, {-1});
        f.remove(1, 1);
        f.move(0, 2);
        pump();
        QCOMPARE(applied.count(), 4);
        QCOMPARE(f.rec->log, (QStringList{"ins(3,3)", "ins(0,0)", "rem(1,1)", "mov(0,0->3)"}));
        QCOMPARE(f.rec->intKeys(), (QList<qint64>{1, 2, -1, 3}));
        VERIFY_CLEAN(f);
    }

    void largeListUsesNoLeases()
    {
        auto f = FlatFixture::range(10000, false);
        QCOMPARE(f.rows(), 10000);
        QCOMPARE(f.model->data(f.model->index(9999), LeasingListModel::KeyRole).toLongLong(), qint64(9999));
        f.move(0, 9999);
        pump();
        QCOMPARE(f.model->data(f.model->index(9999), LeasingListModel::KeyRole).toLongLong(), qint64(0));
        QCOMPARE(dltest_live_leases(), qint64(0));
    }
};

DLT_TEST_MAIN(tst_DeltaListModel)
#include "tst_deltalistmodel.moc"
