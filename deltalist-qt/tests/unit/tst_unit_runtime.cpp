// deltalist::Runtime and the post function it gives dl_runtime_init, against the fake ABI. No QTEST_MAIN: the tests
// create and destroy the application themselves. The stress test runs DELTALIST_SHUTDOWN_CYCLES cycles (default 3000),
// or, when DELTALIST_SHUTDOWN_SECONDS is set, as many cycles as fit in that many seconds.

#include "fake_abi.h"

#include <deltalist/qt/Runtime.h>

#include <QCoreApplication>
#include <QElapsedTimer>
#include <QGuiApplication>
#include <QTest>
#include <QThread>

#include <atomic>
#include <chrono>
#include <memory>
#include <thread>
#include <vector>

namespace {

// gui: a QGuiApplication, whose destructor tears the event dispatcher down differently.
std::unique_ptr<QCoreApplication> makeApp(bool gui = false)
{
    static int argc = 1;
    static char name[] = "tst_unit_runtime";
    static char *argv[] = {name, nullptr};
    if (gui)
        return std::make_unique<QGuiApplication>(argc, argv);
    return std::make_unique<QCoreApplication>(argc, argv);
}

QThread *g_guiThread = nullptr;
std::atomic<int> g_ran{0};
std::atomic<int> g_ranOffGuiThread{0};

// What gets posted: counts itself in `arg` (an atomic<int>, or g_ran if null).
void count(void *arg)
{
    if (QThread::currentThread() != g_guiThread)
        ++g_ranOffGuiThread;
    ++*(arg ? static_cast<std::atomic<int> *>(arg) : &g_ran);
}

void postFromWorker(void *arg = nullptr)
{
    std::thread([arg] { dlfake::postFn()(&count, arg); }).join();
}

} // namespace

class TstUnitRuntime : public QObject
{
    Q_OBJECT

    std::unique_ptr<QCoreApplication> m_app;

private slots:
    void initTestCase()
    {
        m_app = makeApp();
        g_guiThread = QThread::currentThread();
        QVERIFY(!deltalist::Runtime::isInitialized());
        deltalist::Runtime::initialize();
        QVERIFY(deltalist::Runtime::isInitialized());
        QVERIFY(dlfake::postFn() != nullptr);
    }

    void init()
    {
        if (!m_app)
            m_app = makeApp();
        QCoreApplication::processEvents();
        g_ran = 0;
        g_ranOffGuiThread = 0;
    }

    void runsPostsFromManyThreadsOnTheGuiThread()
    {
        constexpr int kThreads = 8, kPosts = 500;
        std::vector<std::thread> workers;
        for (int t = 0; t < kThreads; ++t) {
            workers.emplace_back([] {
                for (int i = 0; i < kPosts; ++i)
                    dlfake::postFn()(&count, nullptr);
            });
        }
        for (auto &w : workers)
            w.join();
        QCOMPARE(g_ran.load(), 0);  // queued, never run on the caller's stack
        QTRY_COMPARE(g_ran.load(), kThreads * kPosts);
        QCOMPARE(g_ranOffGuiThread.load(), 0);
    }

    void queuesAPostMadeOnTheGuiThread()
    {
        dlfake::postFn()(&count, nullptr);
        QCOMPARE(g_ran.load(), 0);
        QTRY_COMPARE(g_ran.load(), 1);
    }

    void discardsQueuedWorkAndKeepsLaterPostsForANewApplication()
    {
        std::atomic<int> queuedAtDestruction{0};
        std::atomic<int> postedWithoutApp{0};
        postFromWorker(&queuedAtDestruction);
        m_app.reset();
        postFromWorker(&postedWithoutApp);
        QCOMPARE(postedWithoutApp.load(), 0);

        m_app = makeApp();
        std::atomic<int> postedToNewApp{0};
        postFromWorker(&postedToNewApp);
        QTRY_COMPARE(postedToNewApp.load(), 1);
        QCOMPARE(postedWithoutApp.load(), 1);
        QCOMPARE(queuedAtDestruction.load(), 0);
        QCOMPARE(g_ranOffGuiThread.load(), 0);
    }

    // Runtime's gate depends on the order in which Qt tears an application down, which Qt does not document: post
    // routines run while instance() and the GUI thread's event dispatcher are still set; both are null by the time
    // the application's destroyed() is emitted; pre routines run again for each new application. This checks that
    // order directly, for both application types, so a Qt release that changes it fails here every time.
    void qtTearsDownInTheOrderTheGateReliesOn()
    {
        static int preRoutineRuns = 0;
        static bool registered = false;
        if (!registered) {
            registered = true;
            qAddPreRoutine([] { ++preRoutineRuns; });  // also runs now, for the current application
        }
        for (const bool gui : {false, true}) {
            m_app.reset();
            const int preBefore = preRoutineRuns;
            m_app = makeApp(gui);
            QCOMPARE(preRoutineRuns, preBefore + 1);

            static QCoreApplication *s_app = nullptr;
            static bool s_postRoutineRan = false, s_instanceSetInPostRoutine = false,
                        s_dispatcherSetInPostRoutine = false;
            s_app = m_app.get();
            s_postRoutineRan = s_instanceSetInPostRoutine = s_dispatcherSetInPostRoutine = false;
            qAddPostRoutine([] {
                s_postRoutineRan = true;
                s_instanceSetInPostRoutine = QCoreApplication::instance() == s_app;
                s_dispatcherSetInPostRoutine = QThread::currentThread()->eventDispatcher() != nullptr;
            });
            bool destroyedEmitted = false, postRoutineRanBeforeDestroyed = false, instanceNullAtDestroyed = false,
                 dispatcherNullAtDestroyed = false;
            QObject::connect(m_app.get(), &QObject::destroyed, [&] {
                destroyedEmitted = true;
                postRoutineRanBeforeDestroyed = s_postRoutineRan;
                instanceNullAtDestroyed = QCoreApplication::instance() == nullptr;
                dispatcherNullAtDestroyed = QThread::currentThread()->eventDispatcher() == nullptr;
            });
            m_app.reset();

            QVERIFY(destroyedEmitted);
            QVERIFY2(postRoutineRanBeforeDestroyed, gui ? "QGuiApplication" : "QCoreApplication");
            QVERIFY2(s_instanceSetInPostRoutine, gui ? "QGuiApplication" : "QCoreApplication");
            QVERIFY2(s_dispatcherSetInPostRoutine, gui ? "QGuiApplication" : "QCoreApplication");
            QVERIFY2(instanceNullAtDestroyed, gui ? "QGuiApplication" : "QCoreApplication");
            QVERIFY2(dispatcherNullAtDestroyed, gui ? "QGuiApplication" : "QCoreApplication");
        }
        m_app = makeApp();
    }

    // Workers post without pause while the application is destroyed and created again. Passing means no crash.
    // Runtime's gate relies on Qt's undocumented teardown order (post routines, then the application's destroyed()),
    // so this test guards against a Qt release that changes it. The default run is short; the race is rare, and the
    // ctest entry tst_unit_runtime_shutdown_stress runs this case for a fixed time to catch it reliably.
    void survivesPostsWhileTheApplicationIsDestroyed()
    {
        const int cycles = qEnvironmentVariableIsSet("DELTALIST_SHUTDOWN_CYCLES")
            ? qEnvironmentVariableIntValue("DELTALIST_SHUTDOWN_CYCLES")
            : 3000;
        const qint64 budgetMs = qEnvironmentVariableIntValue("DELTALIST_SHUTDOWN_SECONDS") * qint64(1000);
        QElapsedTimer elapsed;
        elapsed.start();
        std::atomic<bool> stop{false};
        std::vector<std::thread> workers;
        for (int t = 0; t < 6; ++t) {
            workers.emplace_back([&stop] {
                while (!stop) {
                    dlfake::postFn()(&count, nullptr);
                    std::this_thread::sleep_for(std::chrono::microseconds(20));  // bounds the queue
                }
            });
        }
        int i = 0;
        for (; budgetMs > 0 ? elapsed.elapsed() < budgetMs : i < cycles; ++i) {
            if (!m_app)
                m_app = makeApp(i % 2);
            QCoreApplication::processEvents();
            m_app.reset();
        }
        stop = true;
        qInfo("Qt %s: %d application cycles in %lld ms", qVersion(), i, elapsed.elapsed());
        for (auto &w : workers)
            w.join();

        m_app = makeApp();
        const int before = g_ran;
        postFromWorker();
        QTRY_VERIFY(g_ran > before);
        QCOMPARE(g_ranOffGuiThread.load(), 0);
    }

    void cleanupTestCase() { m_app.reset(); }
};

QTEST_APPLESS_MAIN(TstUnitRuntime)
#include "tst_unit_runtime.moc"
