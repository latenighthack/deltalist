#include <deltalist/qt/Runtime.h>

#include <QCoreApplication>
#include <QMetaObject>
#include <QThread>
#include <QtGlobal>
#include <atomic>
#include <deltalist.h>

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

// dl_post_fn: called from any thread.
void post(void (*run)(void *), void *arg)
{
    if (QCoreApplication *app = QCoreApplication::instance())
        QMetaObject::invokeMethod(app, [run, arg] { run(arg); }, Qt::QueuedConnection);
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
    dl_runtime_init(&post, nullptr);
    g_initialized.store(true);
}

bool Runtime::isInitialized()
{
    return g_initialized.load();
}

} // namespace deltalist
