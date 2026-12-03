#pragma once

#include <QCoreApplication>
#include <QMetaObject>
#include <deltalist.h>

// The host side of dl_runtime_init for a Qt app (the app owns this, not deltalist-qt). Call once, on the GUI thread,
// after the QGuiApplication exists and before any other dl_ or demo_ call.
inline void initDeltaListRuntime()
{
    dl_runtime_init(
        [](void (*run)(void *), void *arg) {
            // Called from any thread. Work posted while the app is shutting down is dropped.
            if (QCoreApplication *app = QCoreApplication::instance())
                QMetaObject::invokeMethod(app, [run, arg] { run(arg); }, Qt::QueuedConnection);
        },
        nullptr);
}
