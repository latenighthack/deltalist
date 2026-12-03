#include "SelfTest.h"

#include "DemoObjects.h"

#include <deltalist/qt/DeltaListRow.h>
#include <deltalist/qt/SectionedDeltaListModel.h>

#include <QDir>
#include <QEventLoop>
#include <QImage>
#include <QQuickItem>
#include <QQuickWindow>
#include <QTimer>

#include <cstdio>

namespace {

int warnings = 0;
int failures = 0;
QtMessageHandler previousHandler = nullptr;

void countingHandler(QtMsgType type, const QMessageLogContext &context, const QString &message)
{
    // qt.qpa.fonts only reports how long the offscreen platform took to find a font.
    if (type != QtDebugMsg && type != QtInfoMsg && qstrcmp(context.category, "qt.qpa.fonts") != 0)
        ++warnings;
    previousHandler(type, context, message);
}

void pump(int milliseconds)
{
    QEventLoop loop;
    QTimer::singleShot(milliseconds, &loop, &QEventLoop::quit);
    loop.exec();
}

// Delegates (by objectName) that are on screen; those a ListView keeps in its cache buffer do not count.
int visibleRows(QQuickItem *item, const QString &name)
{
    if (!item->isVisible())
        return 0;
    int n = 0;
    if (item->objectName() == name) {
        QRectF area = item->mapRectToScene(item->boundingRect());
        for (QQuickItem *p = item->parentItem(); p; p = p->parentItem()) {
            if (p->clip())
                area &= p->mapRectToScene(p->boundingRect());
        }
        n = area.height() > 1 ? 1 : 0;
    }
    const auto children = item->childItems();
    for (QQuickItem *child : children)
        n += visibleRows(child, name);
    return n;
}

// Whether the header of the section with this `section` role string is on screen.
bool headerVisible(QQuickItem *item, const QString &section)
{
    if (item->objectName() == QLatin1String("sectionHeader") && item->property("section").toString() == section
        && visibleRows(item, item->objectName()) > 0)
        return true;
    const auto children = item->childItems();
    for (QQuickItem *child : children) {
        if (headerVisible(child, section))
            return true;
    }
    return false;
}

// Whether an item row (on screen or in the cache buffer) shows this text.
bool hasRowText(QQuickItem *item, const QString &text)
{
    if (item->isVisible() && item->objectName() == QLatin1String("itemRow") && item->property("text").toString() == text)
        return true;
    const auto children = item->childItems();
    for (QQuickItem *child : children) {
        if (hasRowText(child, text))
            return true;
    }
    return false;
}

void check(bool ok, const char *what)
{
    std::printf("%s %s\n", ok ? "ok  " : "FAIL", what);
    if (!ok)
        ++failures;
}

void report(QQuickWindow *window, const char *screen)
{
    QQuickItem *root = window->contentItem();
    std::printf("%s: items=%d placeholders=%d emptyRows=%d emptySections=%d headers=%d leases=%d\n", screen,
                visibleRows(root, QStringLiteral("itemRow")), visibleRows(root, QStringLiteral("placeholderRow")),
                visibleRows(root, QStringLiteral("emptyRow")), visibleRows(root, QStringLiteral("emptySectionRow")),
                visibleRows(root, QStringLiteral("sectionHeader")),
                deltalist::DeltaListRow::liveLeases());
}

void shot(QQuickWindow *window, const QString &dir, const char *name)
{
    const QString path = QDir(dir).filePath(QLatin1String(name) + QLatin1String(".png"));
    const QImage image = window->grabWindow();
    check(!image.isNull() && image.save(path), qPrintable(QLatin1String("saved ") + path));
}

// Rows loaded from the start of the list.
int loadedPrefix(const deltalist::LeasingListModel *model)
{
    int n = 0;
    while (n < model->count() && model->isRowLoaded(n))
        ++n;
    return n;
}

} // namespace

void captureWarnings()
{
    previousHandler = qInstallMessageHandler(countingHandler);
}

int runSelfTest(QQuickWindow *window, DemoActions *actions, const deltalist::LeasingListModel *paginated,
                const QString &dir)
{
    QDir().mkpath(dir);
    QQuickItem *root = window->contentItem();
    const auto rows = [root](const char *name) { return visibleRows(root, QLatin1String(name)); };
    const auto show = [window](int screen) {
        window->setProperty("screen", screen);
        pump(300);
    };
    pump(500);

    // Flat
    show(0);
    actions->flatAdd();
    actions->flatBatchAdd();
    pump(300);
    actions->flatInsertBefore(0);
    actions->flatInsertAfter(0);
    actions->flatRemove(0);
    pump(500);
    report(window, "flat");
    check(rows("itemRow") == 7, "flat shows 7 rows");
    check(hasRowText(root, QStringLiteral("Batch 6")), "flat rows show item titles");
    shot(window, dir, "flat");

    // Paginated: once the first pages have loaded, scroll so that the end of the loaded rows is on screen, with
    // placeholders below it while the next page is pending (the source takes 500 ms per page).
    show(1);
    pump(1500);
    report(window, "paginated, first page");
    check(rows("itemRow") > 0, "paginated shows loaded rows");
    check(hasRowText(root, QStringLiteral("Number 1")), "paginated rows show numbers");
    const int loaded = loadedPrefix(paginated);
    std::printf("paginated: %d rows loaded\n", loaded);
    QMetaObject::invokeMethod(window, "scrollPaginatedTo", Q_ARG(QVariant, loaded - 8));
    pump(50);
    report(window, "paginated, at the loaded boundary");
    check(rows("itemRow") > 0 && rows("placeholderRow") > 0, "paginated shows loaded rows and placeholders together");
    shot(window, dir, "paginated");
    // The delegates on screen must be swapped in place as their slots load.
    for (int i = 0; i < 100 && rows("placeholderRow") > 0; ++i)
        pump(200);
    report(window, "paginated, after loading");
    check(rows("placeholderRow") == 0 && rows("itemRow") > 0, "placeholders were replaced by items");
    shot(window, dir, "paginated-loaded");
    actions->toggleDivisor(2);
    pump(1500);
    report(window, "paginated, evens hidden");
    check(rows("itemRow") > 0, "paginated shows rows with a filter");
    actions->toggleDivisor(2);
    pump(500);

    // Sectioned
    show(2);
    actions->addSection();
    pump(300);
    actions->addItem(0);
    actions->moveSection(3, 0);
    pump(500);
    report(window, "sectioned");
    check(rows("itemRow") == 9, "sectioned shows 9 rows");
    check(rows("sectionHeader") >= 4, "sectioned shows section headers");
    check(hasRowText(root, QStringLiteral("Recent 1")), "sectioned rows show item titles");
    auto *titled =
        qobject_cast<deltalist::SectionedDeltaListModel *>(window->property("sectionedModel").value<QObject *>());
    bool headerTitles = titled && titled->sectionCount() == 4;
    QStringList titles;
    for (int i = 0; titled && i < titled->sectionCount(); ++i) {
        const QObject *header = titled->headerAt(i);
        titles << (header ? header->property("title").toString() : QString());
    }
    // The added section was moved to the front.
    headerTitles = headerTitles && titles == QStringList{QStringLiteral("Section 1"), QStringLiteral("Favorites"),
                                                         QStringLiteral("Recent"), QStringLiteral("All Items")};
    check(headerTitles, "section headers show their titles");
    shot(window, dir, "sectioned");
    actions->removeSection(0);
    pump(500);
    report(window, "sectioned, first section removed");
    check(rows("itemRow") == 8, "sectioned shows 8 rows");
    // Emptying a section keeps its header on screen, above the empty section row.
    const auto *sectioned =
        qobject_cast<deltalist::SectionedDeltaListModel *>(window->property("sectionedModel").value<QObject *>());
    check(sectioned && sectioned->sectionCount() > 0, "sectioned model has a section");
    if (sectioned && sectioned->sectionCount() > 0) {
        const QString section = sectioned->sectionKey(0);
        const int removed = sectioned->itemCount(0);
        for (int i = removed; i > 0; --i)
            actions->removeItem(0, 0);
        pump(500);
        report(window, "sectioned, first section emptied");
        check(removed > 0 && sectioned->itemCount(0) == 0, "the first section was emptied");
        check(headerVisible(root, section), "the emptied section keeps its header on screen");
        check(rows("emptySectionRow") == 1 && rows("itemRow") == 8 - removed, "the emptied section shows its empty row");
        shot(window, dir, "sectioned-empty");
        actions->addItem(0);
        pump(500);
        check(rows("emptySectionRow") == 0 && headerVisible(root, section), "adding replaces the empty section row");
    }

    // Empty row (shares its items with the flat list)
    show(3);
    actions->flatClear();
    pump(500);
    report(window, "empty row");
    check(rows("emptyRow") == 1 && rows("itemRow") == 0, "empty list shows the empty row");
    shot(window, dir, "empty-row");
    actions->flatAdd();
    pump(500);
    check(rows("emptyRow") == 0 && rows("itemRow") == 1, "adding replaces the empty row");

    check(warnings == 0, "no Qt or QML warnings");
    std::printf("self-test: %d failure(s), %d warning(s)\n", failures, warnings);
    std::fflush(stdout);
    return failures == 0 ? 0 : 1;
}
