#include "DemoObjects.h"
#include "SelfTest.h"

#include <deltalist/qt/Runtime.h>
#include <deltalist/qt/SectionedDeltaListModel.h>
#include <deltalist/qt/ViewModelListModel.h>

#include <QCommandLineParser>
#include <QGuiApplication>
#include <QQmlApplicationEngine>
#include <QQuickStyle>
#include <QQuickWindow>

int main(int argc, char *argv[])
{
    // The offscreen platform has no GPU surface; grabWindow() needs the software renderer there.
    if (qgetenv("QT_QPA_PLATFORM") == "offscreen" && qEnvironmentVariableIsEmpty("QT_QUICK_BACKEND"))
        qputenv("QT_QUICK_BACKEND", "software");

    QGuiApplication app(argc, argv);
    QQuickStyle::setStyle(QStringLiteral("Fusion"));

    QCommandLineParser parser;
    parser.addHelpOption();
    const QCommandLineOption selfTest(QStringLiteral("self-test"),
                                      QStringLiteral("Drive every screen, save a PNG of each into <dir>, and exit."),
                                      QStringLiteral("dir"));
    parser.addOption(selfTest);
    parser.process(app);
    if (parser.isSet(selfTest))
        captureWarnings();  // before the QML loads

    deltalist::Runtime::initialize();

    const auto rowFactory = [](int kind, dl_handle *item) -> QObject * { return new DemoRow(kind, item); };
    const auto headerFactory = [](int, dl_handle *header) -> QObject * { return new DemoHeader(header); };

    // Declared before the engine, so the engine (and its DeltaListRows) is destroyed first.
    // Each model owns the dl_list / dl_slist it is given.
    deltalist::ViewModelListModel flat(demo_flat_list(), rowFactory);
    deltalist::ViewModelListModel paginated(demo_paginated_list(), rowFactory);
    deltalist::ViewModelListModel emptyRow(demo_empty_row_list(), rowFactory);
    deltalist::SectionedDeltaListModel sectioned(demo_sectioned_list(), headerFactory, rowFactory);
    DemoActions actions;

    QQmlApplicationEngine engine;
    engine.setInitialProperties({
        {QStringLiteral("flatModel"), QVariant::fromValue<QObject *>(&flat)},
        {QStringLiteral("paginatedModel"), QVariant::fromValue<QObject *>(&paginated)},
        {QStringLiteral("emptyRowModel"), QVariant::fromValue<QObject *>(&emptyRow)},
        {QStringLiteral("sectionedModel"), QVariant::fromValue<QObject *>(&sectioned)},
        {QStringLiteral("actions"), QVariant::fromValue<QObject *>(&actions)},
    });
    engine.loadFromModule("DeltaListDemo", "Main");
    auto *window = engine.rootObjects().isEmpty() ? nullptr : qobject_cast<QQuickWindow *>(engine.rootObjects().first());
    if (!window)
        return 1;

    if (parser.isSet(selfTest))
        return runSelfTest(window, &actions, &paginated, parser.value(selfTest));
    return app.exec();
}
