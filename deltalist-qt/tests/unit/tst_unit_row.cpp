// DeltaListRow inside an offscreen QQuickView ListView, over a ViewModelListModel on the fake flat ABI.
// Every case runs with ListView.reuseItems off and on.
#include "fake_abi.h"

#include <deltalist/qt/DeltaListRow.h>
#include <deltalist/qt/ViewModelListModel.h>

#include <QQmlContext>
#include <QQmlEngine>
#include <QQmlProperty>
#include <QQuickItem>
#include <QQuickView>
#include <QtGui/qaccessible.h>
#include <QtQml/QQmlExtensionPlugin>
#include <QtTest>

#include <memory>

Q_IMPORT_QML_PLUGIN(DeltaListPlugin)

using deltalist::DeltaListRow;
using deltalist::ViewModelListModel;

namespace {

int g_created = 0;
int g_deleted = 0;

class RowObject : public QObject
{
public:
    RowObject() { ++g_created; }
    ~RowObject() override { ++g_deleted; }
};

int outstanding() { return dlfake::counters().outstanding(); }

void flush()
{
    QCoreApplication::processEvents();
    QCoreApplication::sendPostedEvents(nullptr, QEvent::DeferredDelete);
}

void collect(QQuickItem *item, const QString &name, QList<QQuickItem *> &out)
{
    if (item->objectName() == name)
        out << item;
    for (QQuickItem *child : item->childItems())
        collect(child, name, out);
}

// Five loaded rows (keys 1..5) and one unloaded slot (key 6) at index 5, all on screen.
struct Scene {
    dl_list list{{1, 2, 3, 4, 5, 6}};
    ViewModelListModel *model = nullptr;
    std::unique_ptr<QQuickView> view;

    explicit Scene(bool reuse, int extraRows = 0)
    {
        list.entries[5].loaded = false;
        for (int i = 0; i < extraRows; ++i)
            list.entries.push_back({100 + i});
        model = new ViewModelListModel(&list, [](int, dl_handle *) { return new RowObject; });
        view = std::make_unique<QQuickView>();
        view->engine()->addImportPath(QStringLiteral(DELTALIST_QML_IMPORT_DIR));
        view->rootContext()->setContextProperty(QStringLiteral("fm"), model);
        view->rootContext()->setContextProperty(QStringLiteral("reuse"), reuse);
        view->setResizeMode(QQuickView::SizeRootObjectToView);
        view->resize(200, 400);
        view->setSource(QUrl::fromLocalFile(QStringLiteral(UNIT_QML_DIR "/rows.qml")));
        view->show();
        flush();
    }
    ~Scene()
    {
        view.reset();
        delete model;
        flush();
    }
    QList<QQuickItem *> items(const QString &name) const
    {
        QList<QQuickItem *> out;
        if (view->rootObject())
            collect(view->rootObject(), name, out);
        return out;
    }
    QObject *row(qint64 key) const { return model->rowForKey(QVariant::fromValue<qint64>(key)); }
    template<typename Fn>
    void delta(Fn change)
    {
        list.begin();
        change();
        list.end();
        // The ListView lays out lazily; force it so that delegates follow before the assertions.
        for (QQuickItem *lv : items(QStringLiteral("list")))
            QMetaObject::invokeMethod(lv, "forceLayout");
        flush();
    }
};

void addReuseRows()
{
    QTest::addColumn<bool>("reuse");
    QTest::newRow("reuseItems false") << false;
    QTest::newRow("reuseItems true") << true;
}

} // namespace

class UnitRow : public QObject
{
    Q_OBJECT
private Q_SLOTS:
    void init()
    {
        dlfake::reset();
        g_created = g_deleted = 0;
    }
    // Runs after the Scene is gone: nothing may be left behind.
    void cleanup()
    {
        flush();
        QCOMPARE(dlfake::counters().doubleReleased, 0);
        QCOMPARE(outstanding(), 0);
        QCOMPARE(DeltaListRow::liveLeases(), 0);
        QCOMPARE(g_deleted, g_created);
    }

    void mountedRowsHoldOneLeaseEach_data() { addReuseRows(); }
    void mountedRowsHoldOneLeaseEach()
    {
        QFETCH(bool, reuse);
        Scene s(reuse);
        QVERIFY2(s.view->rootObject(), "rows.qml did not load");
        QTRY_COMPARE(s.items("delegate").size(), 6);
        QCOMPARE(outstanding(), 5);
        QCOMPARE(dlfake::counters().acquired, 5);
        QCOMPARE(DeltaListRow::liveLeases(), 5);
        QCOMPARE(g_created, 5);
        for (qint64 key = 1; key <= 5; ++key)
            QVERIFY(s.row(key));
    }

    void unloadedSlotRequestsOnCreationAndAfterEachDelta_data() { addReuseRows(); }
    void unloadedSlotRequestsOnCreationAndAfterEachDelta()
    {
        QFETCH(bool, reuse);
        Scene s(reuse);
        QTRY_COMPARE(s.items("delegate").size(), 6);
        const int initial = dlfake::requestCount(5);
        QVERIFY(initial >= 1);
        QCOMPARE(int(dlfake::requests().size()), initial);  // only the unloaded slot is requested
        for (int i = 1; i <= 2; ++i) {
            s.delta([] {});
            QCOMPARE(dlfake::requestCount(5), initial + i);
        }
    }

    void moveKeepsRowObject_data() { addReuseRows(); }
    void moveKeepsRowObject()
    {
        QFETCH(bool, reuse);
        Scene s(reuse);
        QTRY_COMPARE(s.items("delegate").size(), 6);
        QObject *first = s.row(1);
        QVERIFY(first);
        dlfake::clearLeaseLog();
        s.delta([&] { s.list.move(0, 4); });
        QCOMPARE(s.row(1), first);
        QCOMPARE(g_created, 5);
        QCOMPARE(g_deleted, 0);
        QVERIFY(dlfake::leaseLog().empty());
        QCOMPARE(outstanding(), 5);
    }

    void loadingAPlaceholderAcquires_data() { addReuseRows(); }
    void loadingAPlaceholderAcquires()
    {
        QFETCH(bool, reuse);
        Scene s(reuse);
        QTRY_COMPARE(s.items("delegate").size(), 6);
        QVERIFY(!s.row(6));
        dlfake::clearLeaseLog();
        s.delta([&] {
            s.list.entries[5].loaded = true;
            s.list.update(5, 1);
        });
        QCOMPARE(dlfake::leaseLog(), (std::vector<std::string>{"A6"}));
        QCOMPARE(outstanding(), 6);
        QVERIFY(s.row(6));
    }

    void removingARowReleasesAndDeletes_data() { addReuseRows(); }
    void removingARowReleasesAndDeletes()
    {
        QFETCH(bool, reuse);
        Scene s(reuse);
        QTRY_COMPARE(s.items("delegate").size(), 6);
        QPointer<QObject> second = s.row(2);
        QVERIFY(second);
        dlfake::clearLeaseLog();
        s.delta([&] { s.list.remove(1, 1); });
        QTRY_VERIFY((flush(), second.isNull()));
        QCOMPARE(dlfake::leaseLog(), (std::vector<std::string>{"R2"}));
        QCOMPARE(outstanding(), 4);
        QCOMPARE(DeltaListRow::liveLeases(), 4);
        QCOMPARE(g_deleted, 1);
    }

    void newKeyAcquiresBeforeReleasing_data() { addReuseRows(); }
    void newKeyAcquiresBeforeReleasing()
    {
        QFETCH(bool, reuse);
        Scene s(reuse);
        QTRY_COMPARE(s.items("delegate").size(), 6);
        QPointer<QObject> old = s.row(2);
        dlfake::clearLeaseLog();
        s.delta([&] {
            s.list.entries[1].key = 99;
            s.list.update(1, 1);
        });
        QCOMPARE(dlfake::leaseLog(), (std::vector<std::string>{"A99", "R2"}));
        QVERIFY(s.row(99));
        QVERIFY(!s.row(2));
        QTRY_VERIFY((flush(), old.isNull()));
        QCOMPARE(outstanding(), 5);
    }

    void unloadingReleasesAndRequests_data() { addReuseRows(); }
    void unloadingReleasesAndRequests()
    {
        QFETCH(bool, reuse);
        Scene s(reuse);
        QTRY_COMPARE(s.items("delegate").size(), 6);
        QPointer<QObject> old = s.row(2);
        const int requests = dlfake::requestCount(1);
        dlfake::clearLeaseLog();
        s.delta([&] {
            s.list.entries[1].loaded = false;
            s.list.update(1, 1);
        });
        QCOMPARE(dlfake::leaseLog(), (std::vector<std::string>{"R2"}));
        QVERIFY(dlfake::requestCount(1) > requests);
        QTRY_VERIFY((flush(), old.isNull()));
        QCOMPARE(outstanding(), 4);
    }

    // Scrolls far enough that delegates are destroyed (or pooled and reused).
    void scrollingKeepsLeasesBalanced_data() { addReuseRows(); }
    void scrollingKeepsLeasesBalanced()
    {
        QFETCH(bool, reuse);
        Scene s(reuse, 100);
        QTRY_VERIFY(!s.items("list").isEmpty() && !s.items("delegate").isEmpty());
        QQuickItem *lv = s.items("list").first();
        for (int target : {50, 105, 0}) {
            QMetaObject::invokeMethod(lv, "positionViewAtIndex", Q_ARG(int, target), Q_ARG(int, 0 /* Beginning */));
            QMetaObject::invokeMethod(lv, "forceLayout");
            flush();
            QCOMPARE(DeltaListRow::liveLeases(), outstanding());
            QVERIFY2(outstanding() <= 50, qPrintable(QString::number(outstanding())));
        }
        QVERIFY(s.row(1));
    }

    void deletingTheModelReleasesEverything_data() { addReuseRows(); }
    void deletingTheModelReleasesEverything()
    {
        QFETCH(bool, reuse);
        Scene s(reuse);
        QTRY_COMPARE(s.items("delegate").size(), 6);
        QCOMPARE(outstanding(), 5);
        delete s.model;
        s.model = nullptr;
        flush();
        QCOMPARE(outstanding(), 0);
        QCOMPARE(DeltaListRow::liveLeases(), 0);
        QCOMPARE(dlfake::counters().doubleReleased, 0);
        QCOMPARE(g_created, 5);
        QCOMPARE(g_deleted, 5);
        QCOMPARE(dlfake::counters().viewsReleased, 1);
        QCOMPARE(dlfake::counters().listsReleased, 1);
    }

    void accessibleRoleDefault_data() { addReuseRows(); }
    void accessibleRoleDefault()
    {
        QFETCH(bool, reuse);
        Scene s(reuse);
        QTRY_COMPARE(s.items("delegate").size(), 6);
        const auto role = [](QQuickItem *item) {
            return QQmlProperty(item, QStringLiteral("Accessible.role"), qmlContext(item)).read().toInt();
        };
        for (QQuickItem *delegate : s.items("delegate"))
            QCOMPARE(role(delegate), int(QAccessible::ListItem));
        QCOMPARE(s.items("buttonDelegate").size(), 1);
        QCOMPARE(role(s.items("buttonDelegate").first()), int(QAccessible::Button));
    }
};

QTEST_MAIN(UnitRow)
#include "tst_unit_row.moc"
