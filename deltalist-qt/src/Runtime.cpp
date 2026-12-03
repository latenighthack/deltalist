#include <deltalist/qt/Runtime.h>

#include <QCoreApplication>
#include <QMetaObject>
#include <QThread>
#include <QtGlobal>
#include <atomic>
#include <deltalist.h>
#include <mutex>

namespace deltalist {

namespace {

std::atomic<bool> g_claimed{false};      // one caller gets to run dl_runtime_init
std::atomic<bool> g_initialized{false};  // dl_runtime_init has returned

// Aborts in debug builds; release builds only log.
void misuse(const char *message)
{
    Q_ASSERT_X(false, "deltalist::Runtime::initialize", message);
    qWarning("deltalist::Runtime::initialize: %s; ignored", message);
}

// The receiver of every post: it lives in the application's thread and is never destroyed (and has no parent), so it
// outlives any worker's post. QCoreApplication::instance() as the receiver could be destroyed under the caller.
std::atomic<QObject *> g_poster{nullptr};

// A permanent receiver is not enough: QCoreApplication::postEvent itself reads the application object (to compress
// events, when the receiver already has some queued) and the thread's event dispatcher (to wake it), neither in step
// with their destruction. So nothing is posted while the application object is being destroyed.
struct Gate {
    std::mutex mutex;  // held across each post
    bool closed = false;
};
Gate &gate()
{
    static Gate *const g = new Gate;  // leaked: workers may still post during static destruction
    return *g;
}

void setGateClosed(bool closed)
{
    const std::lock_guard lock(gate().mutex);  // closing waits for the posts in progress
    gate().closed = closed;
}

// Runs for the current application object and for every later one (qAddPreRoutine).
void watchApplication()
{
    setGateClosed(false);
    // Post routines run first thing in the application's destructor, before it tears anything down.
    qAddPostRoutine([] { setGateClosed(true); });
    // destroyed() comes from ~QObject: instance() and the dispatcher are null by then, so posting is safe again.
    QObject::connect(QCoreApplication::instance(), &QObject::destroyed, [] { setGateClosed(false); });
}

// dl_post_fn: called from any thread.
void post(void (*run)(void *), void *arg)
{
    const std::lock_guard lock(gate().mutex);
    if (gate().closed)
        return;  // it would be discarded with the rest of the application's queued events
    QMetaObject::invokeMethod(g_poster.load(std::memory_order_acquire), [run, arg] { run(arg); }, Qt::QueuedConnection);
}

} // namespace

void Runtime::initialize()
{
    const QCoreApplication *app = QCoreApplication::instance();
    if (!app) {
        misuse("there is no QCoreApplication; create it first");
        return;
    }
    if (QThread::currentThread() != app->thread()) {
        misuse("called off the application's thread");
        return;
    }
    if (g_claimed.exchange(true)) {
        misuse("already initialized; dl_runtime_init runs once per process");
        return;
    }
    g_poster.store(new QObject, std::memory_order_release);  // leaked on purpose, see g_poster
    qAddPreRoutine(&watchApplication);  // also runs it now
    dl_runtime_init(&post, nullptr);
    g_initialized.store(true);
}

bool Runtime::isInitialized()
{
    return g_initialized.load();
}

} // namespace deltalist
