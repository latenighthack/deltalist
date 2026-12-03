#pragma once

#include <QString>

namespace deltalist {
class LeasingListModel;
}
class DemoActions;
class QQuickWindow;

// Counts Qt and QML warnings from here on; runSelfTest fails when there were any.
void captureWarnings();
// Shows each screen, checks its rows, writes <dir>/{flat,paginated,sectioned,sectioned-empty,empty-row}.png. Returns the exit code.
int runSelfTest(QQuickWindow *window, DemoActions *actions, const deltalist::LeasingListModel *paginated,
                const QString &dir);
