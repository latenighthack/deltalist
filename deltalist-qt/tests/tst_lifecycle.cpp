// Lifecycle: DeltaListRow lease handling (without QML), model destruction during and between deltas, failing sources.
// Every test ends with no live leases (dltest_live_leases() and DeltaListRow::liveLeases() are 0) and no live row objects.
#include "DlTestSupport.h"

#include <deltalist/qt/Runtime.h>

#include <QPointer>
#include <QQmlParserStatus>

using namespace dlt;
using deltalist::DeltaListRow;
using deltalist::LeasingListModel;
using deltalist::SectionedDeltaListModel;
using deltalist::ViewModelListModel;

namespace {

std::unique_ptr<DeltaListRow> mount(LeasingListModel *model, int index)
{
    auto row = std::make_unique<DeltaListRow>();
    row->setModel(model);
    row->setIndex(index);
    static_cast<QQmlParserStatus *>(row.get())->componentComplete();
    return row;
}

// Builds a list model + controller without the fixture's tester/recorder.
struct Bare {
    dltest_ctl *ctl = nullptr;
    QPointer<ViewModelListModel> model;
    explicit Bare(int n)
    {
        dl_list *list = nullptr;
        ctl = dltest_flat_range_new(n, &list);
        model = new ViewModelListModel(list, countingFactory());
        pump();
    }
    ~Bare()
    {
        delete model.data();
        if (ctl)
            dltest_ctl_release(ctl);
    }
};

} // namespace

class tst_Lifecycle : public QObject
{
    Q_OBJECT
private slots:
    void init() { CountingRow::reset(); }
    void cleanup()
    {
        DLT_VERIFY_NO_LEASES();
        QCOMPARE(CountingRow::live.load(), 0);
    }

    // ---- Runtime -------------------------------------------------------------------------------------------------

    void runtimeDeliversDeltasPostedFromAWorkerThread()
    {
        QVERIFY(deltalist::Runtime::isInitialized());
        // The paginated demo list fetches on Dispatchers.Default, so the loaded page reaches the model through the
        // installed post function, called off the GUI thread.
        demo_reset();
        {
            ViewModelListModel model(demo_paginated_list(), countingFactory());
            QVERIFY(pumpUntil([&] { return model.rowCount() > 0; }));
            model.request(0);
            QVERIFY(pumpUntil([&] { return model.data(model.index(0), LeasingListModel::LoadedRole).toBool(); }));
        }
        demo_reset();
    }

    // ---- DeltaListRow --------------------------------------------------------------------------------------------

    void rowAcquiresOnCompleteAndReleasesOnDestruction()
    {
        Bare b(3);
        QCOMPARE(dltest_live_leases(), qint64(0));
        {
            auto row = mount(b.model, 1);
            QVERIFY(row->loaded());
            QCOMPARE(row->key().toLongLong(), qint64(1));
            QCOMPARE(row->kind(), 0);
            QVERIFY(row->value() != nullptr);
            QCOMPARE(row->count(), 3);
            QCOMPARE(dltest_live_leases(), qint64(1));
            QCOMPARE(DeltaListRow::liveLeases(), 1);
            QCOMPARE(b.model->data(b.model->index(1), LeasingListModel::RowRole).value<QObject *>(), row->value());
        }
        QCOMPARE(dltest_live_leases(), qint64(0));  // the delegate went away: the lease is released at once
        QCOMPARE(DeltaListRow::liveLeases(), 0);
        QVERIFY(b.model->data(b.model->index(1), LeasingListModel::RowRole).value<QObject *>() == nullptr);
    }

    void rowDoesNothingUntilComplete()
    {
        Bare b(2);
        DeltaListRow row;
        row.setModel(b.model);
        row.setIndex(0);
        QVERIFY(!row.loaded());
        QCOMPARE(dltest_live_leases(), qint64(0));
        static_cast<QQmlParserStatus *>(&row)->componentComplete();
        QVERIFY(row.loaded());
        QCOMPARE(dltest_live_leases(), qint64(1));
    }

    void rowKeepsItsValueThroughMoves()
    {
        Bare b(5);
        std::vector<std::unique_ptr<DeltaListRow>> rows;
        for (int i = 0; i < 5; ++i)
            rows.push_back(mount(b.model, i));
        QList<QObject *> values;
        for (auto &r : rows)
            values << r->value();
        QCOMPARE(dltest_live_leases(), qint64(5));
        const int createdBefore = CountingRow::created.load();
        // What a view does on a move: the delegates' indexes follow their rows.
        QList<int> order = {0, 1, 2, 3, 4};  // order[row] = original item
        connect(b.model, &QAbstractItemModel::rowsMoved, this, [&](const QModelIndex &, int s, int, const QModelIndex &, int d) {
            order.move(s, d > s ? d - 1 : d);
            for (int row = 0; row < order.size(); ++row)
                rows[order[row]]->setIndex(row);
        });
        QCOMPARE(dltest_flat_move(b.ctl, 0, 3), 0);
        pump();
        QCOMPARE(dltest_flat_move(b.ctl, 4, 1), 0);
        pump();
        QCOMPARE(dltest_flat_move_range(b.ctl, 3, 2, 0), 0);
        pump();
        for (int i = 0; i < 5; ++i) {
            QCOMPARE(rows[i]->value(), values[i]);
            QCOMPARE(rows[i]->key().toLongLong(), qint64(i));
            QCOMPARE(b.model->rowKey(rows[i]->index()).toLongLong(), qint64(i));
        }
        QCOMPARE(CountingRow::created.load(), createdBefore);  // no row object was rebuilt
        QCOMPARE(dltest_live_leases(), qint64(5));              // and no lease was reacquired
        disconnect(b.model, nullptr, this, nullptr);
    }

    void rowAcquiresSuccessorBeforeReleasingTheOldLease()
    {
        Bare b(4);
        auto row = mount(b.model, 0);
        QObject *first = row->value();
        QCOMPARE(dltest_live_leases(), qint64(1));
        CountingRow::reset();
        QSignalSpy valueChanged(row.get(), &DeltaListRow::valueChanged);
        row->setIndex(2);  // a recycled delegate showing a different item
        QCOMPARE(row->key().toLongLong(), qint64(2));
        QCOMPARE(CountingRow::leasesAtCreate, QList<qint64>{2});  // the factory ran while both leases were held
        QCOMPARE(dltest_live_leases(), qint64(1));                 // then the old one was released
        QCOMPARE(valueChanged.count(), 1);
        QVERIFY(row->value() != first);
        pump();  // the old row object is deleteLater()'d
        QCOMPARE(CountingRow::live.load(), 1);
        QCOMPARE(DeltaListRow::liveLeases(), 1);
    }

    void rowLeavingTheModelRangeReleases()
    {
        Bare b(2);
        auto row = mount(b.model, 1);
        QCOMPARE(dltest_live_leases(), qint64(1));
        row->setIndex(7);  // out of range: nothing to show
        QVERIFY(!row->loaded());
        QVERIFY(row->value() == nullptr);
        QCOMPARE(dltest_live_leases(), qint64(0));
        row->setIndex(0);
        QCOMPARE(dltest_live_leases(), qint64(1));
        row->setModel(nullptr);
        QCOMPARE(dltest_live_leases(), qint64(0));
    }

    void rowOfARemovedItemFollowsTheListOnDeltaApplied()
    {
        Bare b(3);
        auto row = mount(b.model, 1);  // key 1
        QCOMPARE(row->key().toLongLong(), qint64(1));
        QCOMPARE(dltest_flat_remove(b.ctl, 1, 1), 0);
        pump();  // the delegate's index (1) is now a different item: it syncs on deltaApplied
        QCOMPARE(row->key().toLongLong(), qint64(2));
        QCOMPARE(dltest_live_leases(), qint64(1));
        QCOMPARE(dltest_flat_remove(b.ctl, 1, 1), 0);
        pump();  // index 1 is past the end
        QVERIFY(!row->loaded());
        QCOMPARE(dltest_live_leases(), qint64(0));
    }

    void softRowRequestsOnCreationAndAfterEachDelta()
    {
        auto f = FlatFixture::softEmpty(6, false);
        auto row = mount(f.model, 2);
        QVERIFY(!row->loaded());
        QCOMPARE(row->kind(), -1);
        QVERIFY(row->value() == nullptr);
        QCOMPARE(f.softRequests(), QList<qint64>{2});  // on creation
        QCOMPARE(dltest_live_leases(), qint64(0));
        // A delta that loads other slots leaves this one unloaded: it asks again.
        QCOMPARE(dltest_soft_load(f.ctl, 4, 1), 0);
        pump();
        QCOMPARE(f.softRequests(), (QList<qint64>{2, 2}));
        QCOMPARE(dltest_soft_load(f.ctl, 0, 1), 0);
        pump();
        QCOMPARE(f.softRequests(), (QList<qint64>{2, 2, 2}));
        // Loading it hands over a lease and stops requests.
        QCOMPARE(dltest_soft_load(f.ctl, 2, 1), 0);
        pump();
        QVERIFY(row->loaded());
        QCOMPARE(row->kind(), 0);
        QCOMPARE(row->key().toLongLong(), qint64(2));
        QVERIFY(row->value() != nullptr);
        QCOMPARE(dltest_live_leases(), qint64(1));
        QCOMPARE(f.softRequests().size(), 3);
    }

    void rowsReleaseWhenTheModelIsDestroyed()
    {
        auto *b = new Bare(4);
        auto r0 = mount(b->model, 0);
        auto r3 = mount(b->model, 3);
        QCOMPARE(dltest_live_leases(), qint64(2));
        QSignalSpy modelChanged(r0.get(), &DeltaListRow::modelChanged);
        delete b;
        QCOMPARE(dltest_live_leases(), qint64(0));  // released before the view went away
        QCOMPARE(DeltaListRow::liveLeases(), 0);
        QVERIFY(r0->model() == nullptr);
        QVERIFY(!r0->loaded());
        QVERIFY(r3->value() == nullptr);
        QCOMPARE(modelChanged.count(), 1);
        r0->setIndex(1);  // harmless
        r3.reset();
        r0.reset();
    }

    void rowsReleaseBeforeTheModelWhenDestroyedAfterIt()
    {
        auto *b = new Bare(2);
        auto row = mount(b->model, 0);
        row.reset();
        QCOMPARE(dltest_live_leases(), qint64(0));
        delete b;
    }

    // ---- model destruction ---------------------------------------------------------------------------------------

    void deleteLaterFromRowsInserted()
    {
        auto f = FlatFixture::ints({0, 1, 2});
        QPointer<ViewModelListModel> model = f.model;
        auto row = mount(f.model, 1);
        connect(f.model, &QAbstractItemModel::rowsInserted, this, [&] { f.model->deleteLater(); });
        QCOMPARE(f.insert(1, {50, 51}), 0);
        pump();
        QVERIFY(model.isNull());
        f.model = nullptr;
        QCOMPARE(dltest_live_leases(), qint64(0));
        QVERIFY(!row->loaded());
        QCOMPARE(f.update(0), 0);  // the controller outlives the model; later deltas reach nobody
        pump();
    }

    void deleteLaterFromEverySignalIncludingAboutToBe_data()
    {
        QTest::addColumn<QString>("signal");
        QTest::newRow("rowsAboutToBeInserted") << "rowsAboutToBeInserted";
        QTest::newRow("rowsInserted") << "rowsInserted";
        QTest::newRow("rowsAboutToBeRemoved") << "rowsAboutToBeRemoved";
        QTest::newRow("rowsRemoved") << "rowsRemoved";
        QTest::newRow("rowsAboutToBeMoved") << "rowsAboutToBeMoved";
        QTest::newRow("rowsMoved") << "rowsMoved";
        QTest::newRow("dataChanged") << "dataChanged";
        QTest::newRow("modelAboutToBeReset") << "modelAboutToBeReset";
        QTest::newRow("modelReset") << "modelReset";
        QTest::newRow("countChanged") << "countChanged";
        QTest::newRow("deltaApplied") << "deltaApplied";
    }
    void deleteLaterFromEverySignalIncludingAboutToBe()
    {
        QFETCH(QString, signal);
        auto f = FlatFixture::range(6);
        QPointer<ViewModelListModel> model = f.model;
        auto row = mount(f.model, 2);
        const QMetaObject *mo = f.model->metaObject();
        static const QHash<QString, QByteArray> signatures = {
            {"rowsAboutToBeInserted", "rowsAboutToBeInserted(QModelIndex,int,int)"},
            {"rowsInserted", "rowsInserted(QModelIndex,int,int)"},
            {"rowsAboutToBeRemoved", "rowsAboutToBeRemoved(QModelIndex,int,int)"},
            {"rowsRemoved", "rowsRemoved(QModelIndex,int,int)"},
            {"rowsAboutToBeMoved", "rowsAboutToBeMoved(QModelIndex,int,int,QModelIndex,int)"},
            {"rowsMoved", "rowsMoved(QModelIndex,int,int,QModelIndex,int)"},
            {"dataChanged", "dataChanged(QModelIndex,QModelIndex,QList<int>)"},
            {"modelAboutToBeReset", "modelAboutToBeReset()"},
            {"modelReset", "modelReset()"},
            {"countChanged", "countChanged()"},
            {"deltaApplied", "deltaApplied()"},
        };
        const QMetaMethod sig = mo->method(mo->indexOfSignal(signatures.value(signal).constData()));
        QVERIFY2(sig.isValid(), qPrintable(signal));
        const QMetaMethod slot = metaObject()->method(metaObject()->indexOfSlot("killModel()"));
        m_victim = f.model;
        connect(f.model, sig, this, slot);
        if (signal.contains(QLatin1String("Inserted")))
            f.insert(1, {70});
        else if (signal.contains(QLatin1String("Removed")))
            f.remove(1, 2);
        else if (signal.contains(QLatin1String("Moved")))
            f.move(0, 4);
        else if (signal == QLatin1String("dataChanged"))
            f.update(3);
        else if (signal.contains(QLatin1String("Reset")))
            f.reload({1, 2, 3});
        else
            f.insert(0, {80});  // countChanged, deltaApplied
        pump();
        QVERIFY(model.isNull());
        f.model = nullptr;
        QCOMPARE(dltest_live_leases(), qint64(0));
    }

    void deleteDirectlyFromCompletedSignals_data()
    {
        QTest::addColumn<QString>("signal");
        QTest::newRow("rowsInserted") << "rowsInserted";
        QTest::newRow("rowsRemoved") << "rowsRemoved";
        QTest::newRow("rowsMoved") << "rowsMoved";
        QTest::newRow("dataChanged") << "dataChanged";
        QTest::newRow("modelReset") << "modelReset";
        QTest::newRow("countChanged") << "countChanged";
        QTest::newRow("deltaApplied") << "deltaApplied";
    }
    void deleteDirectlyFromCompletedSignals()
    {
        QFETCH(QString, signal);
        // No tester: it would also be listening (it is deleted with the model, which is fine, but keep this minimal).
        auto f = FlatFixture::ints({0, 1, 2, 3, 4, 5}, false);
        QPointer<ViewModelListModel> model = f.model;
        auto row = mount(f.model, 2);
        QCOMPARE(dltest_live_leases(), qint64(1));
        int calls = 0;
        auto kill = [&] {
            ++calls;
            delete f.model;
        };
        if (signal == QLatin1String("rowsInserted"))
            connect(f.model, &QAbstractItemModel::rowsInserted, this, kill);
        else if (signal == QLatin1String("rowsRemoved"))
            connect(f.model, &QAbstractItemModel::rowsRemoved, this, kill);
        else if (signal == QLatin1String("rowsMoved"))
            connect(f.model, &QAbstractItemModel::rowsMoved, this, kill);
        else if (signal == QLatin1String("dataChanged"))
            connect(f.model, &QAbstractItemModel::dataChanged, this, kill);
        else if (signal == QLatin1String("modelReset"))
            connect(f.model, &QAbstractItemModel::modelReset, this, kill);
        else if (signal == QLatin1String("countChanged"))
            connect(f.model, &LeasingListModel::countChanged, this, kill);
        else
            connect(f.model, &LeasingListModel::deltaApplied, this, kill);
        // One delta of several callbacks (remove then insert), so there is a callback left when the model dies; for the
        // single-callback signals a different change is used.
        if (signal == QLatin1String("rowsMoved"))
            f.moveRange(0, 2, 3);
        else if (signal == QLatin1String("dataChanged"))
            f.update(0);
        else if (signal == QLatin1String("modelReset"))
            f.reload({9});
        else
            f.set({0, 1, 20, 21, 5});  // remove(2,3) insert(2,2)
        pump();
        QVERIFY(model.isNull());
        QCOMPARE(calls, 1);
        f.model = nullptr;
        QCOMPARE(dltest_live_leases(), qint64(0));
        pump();
    }

    void deleteFromTheFirstCallbackOfADeltaDropsTheRest()
    {
        auto f = FlatFixture::range(8, false);
        int removedSignals = 0, insertedSignals = 0;
        QPointer<ViewModelListModel> model = f.model;
        connect(f.model, &QAbstractItemModel::rowsRemoved, this, [&] {
            ++removedSignals;
            delete f.model;
        });
        connect(f.model, &QAbstractItemModel::rowsInserted, this, [&] { ++insertedSignals; });
        f.set({0, 9, 10, 7});
        pump();
        QVERIFY(model.isNull());
        QCOMPARE(removedSignals, 1);
        QCOMPARE(insertedSignals, 0);  // no callback reached the model after it was released
        f.model = nullptr;
    }

    void destroyBeforeAPendingCallbackIsPumped()
    {
        // View release during a pending callback: mutate, destroy the model, then pump. Nothing is delivered.
        auto f = FlatFixture::range(6);
        QSignalSpy destroyed(f.model, &QObject::destroyed);
        auto r0 = mount(f.model, 0);
        auto r4 = mount(f.model, 4);
        QCOMPARE(dltest_live_leases(), qint64(2));
        QCOMPARE(f.insert(2, {100}), 0);
        QCOMPARE(f.remove(0, 1), 0);
        QCOMPARE(f.move(1, 3), 0);
        f.destroyModel();
        QCOMPARE(destroyed.count(), 1);
        QCOMPARE(dltest_live_leases(), qint64(0));
        pump();
        QCOMPARE(dltest_live_leases(), qint64(0));
        QVERIFY(!r0->loaded());
        QVERIFY(!r4->loaded());
        // Later deltas go nowhere either.
        QCOMPARE(f.insert(0, {5}), 0);
        pump();
    }

    void destroyBeforeTheFirstReloadIsDelivered()
    {
        Bare b(0);  // (already pumped); build a fresh one without pumping
        dl_list *list = nullptr;
        dltest_ctl *ctl = dltest_flat_range_new(20, &list);
        auto *model = new ViewModelListModel(list, countingFactory());
        delete model;  // the initial reload is still queued
        pump();
        dltest_ctl_release(ctl);
    }

    void destroyWithSoftRequestsPending()
    {
        auto f = FlatFixture::softEmpty(10, false);
        auto row = mount(f.model, 3);
        QCOMPARE(f.softRequests(), QList<qint64>{3});
        f.destroyModel();
        QCOMPARE(dltest_soft_load_requested(f.ctl), qint64(1));  // loads slot 3 for nobody
        pump();
        QCOMPARE(dltest_live_leases(), qint64(0));
    }

    void failingSourceThenDestroy()
    {
        auto f = FlatFixture::failing("kaboom");
        QSignalSpy failed(f.model, &deltalist::DeltaListModel::failed);
        QCOMPARE(dltest_fail(f.ctl), 0);
        pump();
        QCOMPARE(failed.count(), 1);
        QCOMPARE(failed.first().at(0).toString().contains(QStringLiteral("kaboom")), true);
        QVERIFY(failed.first().at(1).canConvert<int>());
        f.destroyModel();
        pump();
    }

    void deleteModelInsideFailedSlot()
    {
        auto f = FlatFixture::failing("gone");
        QPointer<ViewModelListModel> model = f.model;
        connect(f.model, &deltalist::DeltaListModel::failed, this, [&] { delete f.model; });
        QCOMPARE(dltest_fail(f.ctl), 0);
        pump();
        QVERIFY(model.isNull());
        f.model = nullptr;
    }

    // ---- sectioned ----------------------------------------------------------------------------------------------

    void sectionedDeleteLaterAndDirectDelete_data()
    {
        QTest::addColumn<QString>("signal");
        QTest::addColumn<bool>("direct");
        QTest::newRow("rowsInserted deleteLater") << "rowsInserted" << false;
        QTest::newRow("rowsInserted direct") << "rowsInserted" << true;
        QTest::newRow("rowsRemoved direct") << "rowsRemoved" << true;
        QTest::newRow("headersChanged deleteLater") << "headersChanged" << false;
        QTest::newRow("headersChanged direct") << "headersChanged" << true;
        QTest::newRow("deltaApplied direct") << "deltaApplied" << true;
        QTest::newRow("countChanged direct") << "countChanged" << true;
    }
    void sectionedDeleteLaterAndDirectDelete()
    {
        QFETCH(QString, signal);
        QFETCH(bool, direct);
        CountingHeader::live = 0;
        dl_slist *list = nullptr;
        dltest_ctl *ctl = dltest_sectioned_new(&list);
        auto *model = new SectionedDeltaListModel(list, countingHeaderFactory(), countingObjectFactory());
        pump();
        QPointer<SectionedDeltaListModel> guard = model;
        const int64_t s1[] = {10, 11, 12}, s2[] = {20, 21};
        QCOMPARE(dltest_sections_insert(ctl, 0, 1, s1, 3), 0);
        QCOMPARE(dltest_sections_insert(ctl, 1, 2, s2, 2), 0);
        pump();
        model->headerAt(0);
        model->headerAt(1);
        auto row = mount(model, 3);
        QCOMPARE(dltest_live_leases(), qint64(1));
        QCOMPARE(CountingHeader::live.load(), 2);
        auto kill = [&] {
            if (direct)
                delete model;
            else
                model->deleteLater();
        };
        if (signal == QLatin1String("rowsInserted"))
            connect(model, &QAbstractItemModel::rowsInserted, this, kill);
        else if (signal == QLatin1String("rowsRemoved"))
            connect(model, &QAbstractItemModel::rowsRemoved, this, kill);
        else if (signal == QLatin1String("headersChanged"))
            connect(model, &SectionedDeltaListModel::headersChanged, this, kill);
        else if (signal == QLatin1String("countChanged"))
            connect(model, &LeasingListModel::countChanged, this, kill);
        else
            connect(model, &LeasingListModel::deltaApplied, this, kill);
        if (signal == QLatin1String("rowsRemoved")) {
            QCOMPARE(dltest_sections_remove(ctl, 0, 1), 0);
        } else {
            const int64_t s3[] = {30, 31};
            QCOMPARE(dltest_sections_insert(ctl, 1, 3, s3, 2), 0);
        }
        pump();
        QVERIFY(guard.isNull());
        QCOMPARE(dltest_live_leases(), qint64(0));
        QCOMPARE(CountingHeader::live.load(), 0);
        QVERIFY(!row->loaded());
        dltest_ctl_release(ctl);
    }

    void sectionedDestroyBeforePendingCallbacksArePumped()
    {
        CountingHeader::live = 0;
        dl_slist *list = nullptr;
        dltest_ctl *ctl = dltest_sectioned_new(&list);
        auto *model = new SectionedDeltaListModel(list, countingHeaderFactory(), countingObjectFactory());
        pump();
        const int64_t s1[] = {10, 11}, s2[] = {20};
        dltest_sections_insert(ctl, 0, 1, s1, 2);
        pump();
        model->headerAt(0);
        auto row = mount(model, 1);
        QCOMPARE(dltest_live_leases(), qint64(1));
        dltest_sections_insert(ctl, 1, 2, s2, 1);
        dltest_sections_remove(ctl, 0, 1);
        delete model;
        QCOMPARE(dltest_live_leases(), qint64(0));
        pump();
        QCOMPARE(CountingHeader::live.load(), 0);
        QCOMPARE(dltest_live_leases(), qint64(0));
        dltest_ctl_release(ctl);
    }

public slots:
    void killModel()
    {
        if (m_victim)
            m_victim->deleteLater();
    }

private:
    QPointer<QObject> m_victim;
};

DLT_TEST_MAIN(tst_Lifecycle)
#include "tst_lifecycle.moc"
