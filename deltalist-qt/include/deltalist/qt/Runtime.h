#pragma once

namespace deltalist {

// The Qt host side of dl_runtime_init: the counterpart of WinUI's DeltaListRuntime.Initialize. C++ only, not a QML type.
//
// Who calls it: the app, or basekit's basekit::Runtime on behalf of a basekit app (such an app does not call it itself).
// Nothing else calls dl_runtime_init in that process.
//
// When: on the GUI (application) thread, after the QGuiApplication exists (a QCoreApplication is enough), and before any
// other dl_ call, so before the first model is created.
//
// How often: once per process, even if the application object is destroyed and created again.
class Runtime
{
public:
    Runtime() = delete;

    // Calls dl_runtime_init with a post function that queues run(arg) on the application's thread
    // (Qt::QueuedConnection). The post function may be called from any thread. It posts to a QObject of its own that is
    // created here and deliberately never destroyed, not to the application object.
    //
    // Shutdown: work still queued when the application object is destroyed is discarded and never runs, and so is work
    // posted while it is being destroyed (from its post routines to its destroyed() signal). Posting stays safe from
    // any thread throughout. Work posted while there is no application object stays queued: it runs only if a new
    // application object is created on the same thread and processes events, and otherwise never runs.
    //
    // Calling it a second time, with no QCoreApplication, or off the application's thread is a programming error: a
    // debug build (of this library) aborts with a message; a release build logs a qWarning and does nothing.
    static void initialize();

    // Whether initialize() has run dl_runtime_init. Callable from any thread.
    static bool isInitialized();
};

} // namespace deltalist
