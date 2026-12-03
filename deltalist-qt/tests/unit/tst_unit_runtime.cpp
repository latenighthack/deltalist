// deltalist::Runtime and the post function it gives dl_runtime_init, against the fake ABI. No QTEST_MAIN: the tests
// create and destroy the application themselves. DELTALIST_SHUTDOWN_CYCLES overrides the stress test's cycle count.

#include "fake_abi.h"

#include <deltalist/qt/Runtime.h>

#include <QCoreApplication>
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

    // Workers post without pause while the application is destroyed and created again. Passing means no crash.
    void survivesPostsWhileTheApplicationIsDestroyed()
    {
        const int cycles = qEnvironmentVariableIsSet("DELTALIST_SHUTDOWN_CYCLES")
            ? qEnvironmentVariableIntValue("DELTALIST_SHUTDOWN_CYCLES")
            : 300;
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
        for (int i = 0; i < cycles; ++i) {
            if (!m_app)
                m_app = makeApp(i % 2);
            QCoreApplication::processEvents();
            m_app.reset();
        }
        stop = true;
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
