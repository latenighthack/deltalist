// SectionedDeltaListModel against the scripted sectioned lists of libdeltalist_demo: flattened rows, the `section` and
// `sectionIndex` roles, header leases, paging, reload.
#include "DlTestSupport.h"

#include <QHash>

using namespace dlt;
using deltalist::LeasingListModel;
using deltalist::SectionedDeltaListModel;

namespace {

struct Sec {
    qint64 key;
    QList<qint64> items;    // the loaded prefix (what the model shows)
    QList<qint64> pending;  // paged-out items, in order
};

// One sectioned model with a shadow of what it must show. Item and section keys of a sectioned list are opaque ids, so
// the shadow identifies things by the test's own keys and learns the opaque values the first time it sees them; the
// check then insists they are stable (an item or section keeps its key through moves and updates).
struct SecFixture
{
    dltest_ctl *ctl = nullptr;
    SectionedDeltaListModel *model = nullptr;
    QAbstractItemModelTester *tester = nullptr;
    Recorder *rec = nullptr;
    QList<Sec> shadow;
    QHash<qint64, QString> sectionOpaque;
    QHash<qint64, QVariant> itemOpaque;

    SecFixture(bool withTester = true)
    {
        dl_slist *list = nullptr;
        ctl = dltest_sectioned_new(&list);
        model = new SectionedDeltaListModel(list, countingHeaderFactory(), countingObjectFactory());
        pump();
        if (withTester)
            tester = new QAbstractItemModelTester(model, QAbstractItemModelTester::FailureReportingMode::QtTest, model);
        rec = new Recorder(model);
    }
    SecFixture(const SecFixture &) = delete;
    ~SecFixture()
    {
        delete model;
        if (ctl)
            dltest_ctl_release(ctl);
    }

    // ---- scripted operations, mirrored into the shadow ----
    int insertSection(int index, qint64 key, const QList<qint64> &items, int loaded = -1)
    {
        int r;
        if (loaded < 0) {
            r = dltest_sections_insert(ctl, index, key, i64(items), items.size());
            shadow.insert(index, {key, items, {}});
        } else {
            r = dltest_sections_insert_paged(ctl, index, key, i64(items), items.size(), loaded);
            shadow.insert(index, {key, items.mid(0, loaded), items.mid(loaded)});
        }
        return r;
    }
    int removeSections(int index, int count)
    {
        for (int i = 0; i < count; ++i) {
            sectionOpaque.remove(shadow[index].key);
            for (qint64 k : shadow[index].items)
                itemOpaque.remove(k);
            shadow.removeAt(index);
        }
        return dltest_sections_remove(ctl, index, count);
    }
    int moveSection(int from, int to)
    {
        shadow.move(from, to);
        return dltest_sections_move(ctl, from, to);
    }
    int updateHeader(int section) { return dltest_section_header_update(ctl, section); }
    int insertItems(int section, int index, const QList<qint64> &keys)
    {
        for (int i = 0; i < keys.size(); ++i)
            shadow[section].items.insert(index + i, keys[i]);
        return dltest_section_items_insert(ctl, section, index, i64(keys), keys.size());
    }
    int removeItems(int section, int index, int n)
    {
        for (int i = 0; i < n; ++i)
            itemOpaque.remove(shadow[section].items.takeAt(index));
        return dltest_section_items_remove(ctl, section, index, n);
    }
    int moveItems(int section, int from, int count, int to)
    {
        QList<qint64> &items = shadow[section].items;
        const QList<qint64> moved = items.mid(from, count);
        items.remove(from, count);
        for (int i = 0; i < count; ++i)
            items.insert(to + i, moved[i]);
        return dltest_section_items_move(ctl, section, from, count, to);
    }
    int updateItem(int section, int index) { return dltest_section_items_update(ctl, section, index); }
    int loadMore(int section, int count)
    {
        Sec &s = shadow[section];
        for (int i = 0; i < count && !s.pending.isEmpty(); ++i)
            s.items << s.pending.takeFirst();
        return dltest_sectioned_load(ctl, section, count);
    }
    int reload()
    {
        sectionOpaque.clear();
        itemOpaque.clear();  // a reload may issue new ids
        return dltest_sectioned_reload(ctl);
    }

    int totalRows() const
    {
        int n = 0;
        for (const Sec &s : shadow)
            n += qMax<qsizetype>(s.items.size(), 1);  // a section with no items has the empty section row
        return n;
    }

    // Empty when the model matches the shadow.
    QString mismatch()
    {
        QStringList bad;
        if (model->sectionCount() != shadow.size())
            return QStringLiteral("sectionCount %1, expected %2").arg(model->sectionCount()).arg(shadow.size());
        if (model->rowCount() != totalRows())
            return QStringLiteral("rowCount %1, expected %2").arg(model->rowCount()).arg(totalRows());
        QSet<QString> seenSections;
        QSet<QString> seenItems;
        int row = 0;
        for (int s = 0; s < shadow.size(); ++s) {
            const Sec &sec = shadow[s];
            const QString skey = model->sectionKey(s);
            if (!sectionOpaque.contains(sec.key))
                sectionOpaque.insert(sec.key, skey);
            if (sectionOpaque.value(sec.key) != skey)
                bad << QStringLiteral("section %1 key changed %2 -> %3").arg(sec.key).arg(sectionOpaque.value(sec.key), skey);
            if (skey.isEmpty() || seenSections.contains(skey))
                bad << QStringLiteral("section %1 key not unique: '%2'").arg(s).arg(skey);
            seenSections.insert(skey);
            if (model->itemCount(s) != sec.items.size())
                bad << QStringLiteral("itemCount(%1) %2, expected %3").arg(s).arg(model->itemCount(s)).arg(sec.items.size());
            if (model->headerKind(s) != 0)
                bad << QStringLiteral("headerKind(%1) %2").arg(s).arg(model->headerKind(s));
            if (sec.items.isEmpty()) {
                const QModelIndex idx = model->index(row);
                if (!model->isEmptySectionRow(row) || model->data(idx, LeasingListModel::KindRole).toInt() != SectionedDeltaListModel::EmptySectionKind
                    || !model->data(idx, LeasingListModel::LoadedRole).toBool() || model->data(idx, LeasingListModel::KeyRole).isValid()
                    || model->acquireRow(row) != nullptr)
                    bad << QStringLiteral("row %1 is not an empty section row").arg(row);
                if (model->data(idx, SectionedDeltaListModel::SectionRole).toString() != skey
                    || model->data(idx, SectionedDeltaListModel::SectionIndexRole).toInt() != s)
                    bad << QStringLiteral("empty row %1 section roles").arg(row);
                if (model->sectionOfRow(row) != s || model->itemOfRow(row) != -1 || model->rowOf(s, 0) != -1)
                    bad << QStringLiteral("empty row %1 mapping").arg(row);
                ++row;
            }
            for (int i = 0; i < sec.items.size(); ++i, ++row) {
                const QModelIndex idx = model->index(row);
                const QVariant k = model->data(idx, LeasingListModel::KeyRole);
                const qint64 mine = sec.items[i];
                if (!itemOpaque.contains(mine))
                    itemOpaque.insert(mine, k);
                if (itemOpaque.value(mine) != k)
                    bad << QStringLiteral("row %1 (item %2) key %3, expected %4").arg(row).arg(mine).arg(k.toString(), itemOpaque.value(mine).toString());
                if (!k.isValid() || seenItems.contains(k.toString()))
                    bad << QStringLiteral("row %1 key not unique/valid").arg(row);
                seenItems.insert(k.toString());
                if (model->data(idx, SectionedDeltaListModel::SectionRole).toString() != skey)
                    bad << QStringLiteral("row %1 section role '%2', expected '%3'").arg(row).arg(model->data(idx, SectionedDeltaListModel::SectionRole).toString(), skey);
                if (model->data(idx, SectionedDeltaListModel::SectionIndexRole).toInt() != s)
                    bad << QStringLiteral("row %1 sectionIndex %2, expected %3").arg(row).arg(model->data(idx, SectionedDeltaListModel::SectionIndexRole).toInt()).arg(s);
                if (model->data(idx, LeasingListModel::KindRole).toInt() != 0 || !model->data(idx, LeasingListModel::LoadedRole).toBool())
                    bad << QStringLiteral("row %1 kind/loaded").arg(row);
                if (model->isEmptySectionRow(row) || model->sectionOfRow(row) != s || model->itemOfRow(row) != i || model->rowOf(s, i) != row)
                    bad << QStringLiteral("row %1 mapping (%2,%3)").arg(row).arg(model->sectionOfRow(row)).arg(model->itemOfRow(row));
            }
        }
        if (model->sectionOfRow(row) != -1 || model->rowOf(0, 1000) != -1)
            bad << QStringLiteral("out of range mapping");
        return bad.join(QLatin1Char('\n'));
    }
};

#define VERIFY_SEC(f) \
    do { \
        const QString m_ = (f).mismatch(); \
        QVERIFY2(m_.isEmpty(), qPrintable(m_)); \
        QVERIFY2((f).rec->errors.isEmpty(), qPrintable((f).rec->errors.join(QLatin1Char('\n')))); \
    } while (false)

QStringList rowLog(const SecFixture &f)
{
    QStringList r;
    for (const QString &s : f.rec->log)
        if (!s.endsWith(QLatin1Char('r')))  // role-restricted dataChanged (sectionIndex) is checked separately
            r << s;
    return r;
}
} // namespace

class tst_SectionedModel : public QObject
{
    Q_OBJECT
private slots:
    void init()
    {
        CountingHeader::live = 0;
        CountingRow::reset();
    }
    void cleanup()
    {
        DLT_VERIFY_NO_LEASES();
        QCOMPARE(CountingHeader::live.load(), 0);
        QCOMPARE(CountingRow::live.load(), 0);
    }

    void emptyList()
    {
        SecFixture f;
        QCOMPARE(f.model->rowCount(), 0);
        QCOMPARE(f.model->sectionCount(), 0);
        QVERIFY(f.model->headerAt(0) == nullptr);
        QCOMPARE(f.model->headerKind(0), -1);
        QCOMPARE(f.model->sectionKey(3), QString());
        VERIFY_SEC(f);
    }

    void sectionInsertFlattensItems()
    {
        SecFixture f;
        QCOMPARE(f.insertSection(0, 1, {10, 11, 12}), 0);
        pump();
        QCOMPARE(rowLog(f), QStringList{"ins(0,2)"});
        VERIFY_SEC(f);
        QCOMPARE(f.insertSection(1, 2, {20, 21}), 0);
        pump();
        QCOMPARE(rowLog(f), (QStringList{"ins(0,2)", "ins(3,4)"}));
        VERIFY_SEC(f);
        QCOMPARE(f.model->rowCount(), 5);
        QCOMPARE(f.model->data(f.model->index(0), SectionedDeltaListModel::SectionRole).toString(),
                 f.model->data(f.model->index(2), SectionedDeltaListModel::SectionRole).toString());
        QVERIFY(f.model->data(f.model->index(2), SectionedDeltaListModel::SectionRole).toString()
                != f.model->data(f.model->index(3), SectionedDeltaListModel::SectionRole).toString());
    }

    void sectionInsertInTheMiddleShiftsSectionIndexOfLaterSections()
    {
        SecFixture f;
        f.insertSection(0, 1, {10, 11});
        f.insertSection(1, 3, {30});
        pump();
        f.rec->clear();
        QCOMPARE(f.insertSection(1, 2, {20, 21, 22}), 0);
        pump();
        QCOMPARE(f.rec->log, (QStringList{"ins(2,4)", "chg(5,5)r"}));  // later section: sectionIndex 1 -> 2
        VERIFY_SEC(f);
        QCOMPARE(f.model->data(f.model->index(5), SectionedDeltaListModel::SectionIndexRole).toInt(), 2);
    }

    void sectionWithoutItemsHasOneEmptyRow()
    {
        SecFixture f;
        f.insertSection(0, 1, {});
        pump();
        QCOMPARE(f.model->rowCount(), 1);
        QCOMPARE(f.model->count(), 1);
        QCOMPARE(f.model->sectionCount(), 1);
        QCOMPARE(f.model->itemCount(0), 0);
        QCOMPARE(rowLog(f), QStringList{"ins(0,0)"});
        QVERIFY(f.model->headerAt(0) != nullptr);
        VERIFY_SEC(f);
        f.rec->clear();
        QCOMPARE(f.insertItems(0, 0, {10, 11}), 0);  // the items replace the empty row
        pump();
        QCOMPARE(f.rec->log, (QStringList{"rem(0,0)", "ins(0,1)"}));
        VERIFY_SEC(f);
        f.rec->clear();
        QCOMPARE(f.removeItems(0, 0, 2), 0);  // and come back
        pump();
        QCOMPARE(f.rec->log, (QStringList{"rem(0,1)", "ins(0,0)"}));
        VERIFY_SEC(f);
        QCOMPARE(dltest_live_leases(), qint64(0));
    }

    void emptySectionsThroughSectionChanges()
    {
        SecFixture f;
        f.insertSection(0, 1, {});
        f.insertSection(1, 2, {20, 21});
        f.insertSection(2, 3, {});
        pump();
        VERIFY_SEC(f);
        f.rec->clear();
        f.insertSection(0, 4, {});  // an empty section in front: later sectionIndex roles shift
        pump();
        QCOMPARE(f.rec->log, (QStringList{"ins(0,0)", "chg(1,4)r"}));
        VERIFY_SEC(f);
        f.rec->clear();
        QCOMPARE(f.updateHeader(1), 0);  // header update of an empty section: its empty row changes
        pump();
        QCOMPARE(f.rec->log, QStringList{"chg(1,1)"});
        VERIFY_SEC(f);
        f.rec->clear();
        QCOMPARE(f.moveSection(3, 0), 0);
        pump();
        QCOMPARE(rowLog(f), QStringList{"mov(4,4->0)"});
        VERIFY_SEC(f);
        f.rec->clear();
        f.removeSections(0, 2);
        pump();
        QCOMPARE(rowLog(f), QStringList{"rem(0,1)"});
        VERIFY_SEC(f);
        QCOMPARE(f.reload(), 0);
        pump();
        VERIFY_SEC(f);
        QCOMPARE(f.model->rowCount(), 3);
    }

    void pagedSectionGrowsFromNothingLoaded()
    {
        SecFixture f;
        QCOMPARE(f.insertSection(0, 1, {10, 11, 12}, 0), 0);
        f.insertSection(1, 2, {20});
        pump();
        QCOMPARE(f.model->itemCount(0), 0);
        QVERIFY(f.model->isEmptySectionRow(0));
        VERIFY_SEC(f);
        dltest_sectioned_clear_requests(f.ctl);
        f.model->requestRow(0);  // the empty row is not a slot
        int64_t sections[4], indexes[4];
        QCOMPARE(dltest_sectioned_requests(f.ctl, sections, indexes, 4), qint64(0));
        f.model->requestMore(0);
        QCOMPARE(dltest_sectioned_requests(f.ctl, sections, indexes, 4), qint64(1));
        QCOMPARE(indexes[0], qint64(0));
        f.rec->clear();
        QCOMPARE(f.loadMore(0, 2), 0);
        pump();
        QCOMPARE(rowLog(f), (QStringList{"rem(0,0)", "ins(0,1)"}));
        VERIFY_SEC(f);
        QCOMPARE(dltest_live_leases(), qint64(0));
    }

    void sectionRemove_data()
    {
        QTest::addColumn<int>("index");
        QTest::addColumn<int>("count");
        QTest::addColumn<QStringList>("log");
        QTest::newRow("first") << 0 << 1 << QStringList{"rem(0,1)"};
        QTest::newRow("middle") << 1 << 1 << QStringList{"rem(2,4)"};
        QTest::newRow("last") << 2 << 1 << QStringList{"rem(5,6)"};
        QTest::newRow("two") << 0 << 2 << QStringList{"rem(0,4)"};
        QTest::newRow("all") << 0 << 3 << QStringList{"rem(0,6)"};
    }
    void sectionRemove()
    {
        QFETCH(int, index);
        QFETCH(int, count);
        QFETCH(QStringList, log);
        SecFixture f;
        f.insertSection(0, 1, {10, 11});
        f.insertSection(1, 2, {20, 21, 22});
        f.insertSection(2, 3, {30, 31});
        pump();
        VERIFY_SEC(f);
        f.rec->clear();
        QCOMPARE(f.removeSections(index, count), 0);
        pump();
        QCOMPARE(rowLog(f), log);
        VERIFY_SEC(f);
    }

    void sectionMoveBothDirections_data()
    {
        QTest::addColumn<int>("from");
        QTest::addColumn<int>("to");
        for (int from = 0; from < 4; ++from)
            for (int to = 0; to < 4; ++to)
                if (from != to)
                    QTest::addRow("%d->%d", from, to) << from << to;
    }
    void sectionMoveBothDirections()
    {
        QFETCH(int, from);
        QFETCH(int, to);
        SecFixture f;
        f.insertSection(0, 1, {10, 11});
        f.insertSection(1, 2, {20, 21, 22});
        f.insertSection(2, 3, {});  // an empty section moves its empty row
        f.insertSection(3, 4, {40});
        pump();
        VERIFY_SEC(f);
        f.rec->clear();
        QCOMPARE(f.moveSection(from, to), 0);
        pump();
        VERIFY_SEC(f);  // rows, section and sectionIndex roles, stable keys; every notification read back
        QCOMPARE(rowLog(f).size(), 1);
        QVERIFY(rowLog(f).first().startsWith(QLatin1String("mov(")));
    }

    void sectionMoveKeepsRowObjects()
    {
        // Rows of a moved section keep their identity: the model moves them, nothing is removed and re-inserted.
        SecFixture f;
        f.insertSection(0, 1, {10, 11});
        f.insertSection(1, 2, {20, 21});
        pump();
        f.rec->clear();
        QCOMPARE(f.moveSection(0, 1), 0);
        pump();
        QCOMPARE(rowLog(f), QStringList{"mov(0,1->4)"});
        VERIFY_SEC(f);
    }

    void headerUpdateKeepsRowsAndReplacesTheHeaderObject()
    {
        SecFixture f;
        f.insertSection(0, 1, {10, 11});
        f.insertSection(1, 2, {20});
        pump();
        QObject *h0 = f.model->headerAt(0);
        QObject *h1 = f.model->headerAt(1);
        QVERIFY(h0 && h1 && h0 != h1);
        QCOMPARE(CountingHeader::live.load(), 2);
        QSignalSpy headers(f.model, &SectionedDeltaListModel::headersChanged);
        f.rec->clear();
        QCOMPARE(f.updateHeader(0), 0);
        pump();
        QCOMPARE(f.rec->log, QStringList{"chg(0,1)"});
        QVERIFY(headers.count() >= 1);
        VERIFY_SEC(f);
        QCOMPARE(CountingHeader::live.load(), 1);  // the old header object was deleted with its lease; built again on demand
        QVERIFY(f.model->headerAt(0) != nullptr);
        QCOMPARE(f.model->headerAt(1), h1);
        QCOMPARE(CountingHeader::live.load(), 2);
    }

    void itemOps()
    {
        SecFixture f;
        f.insertSection(0, 1, {10, 11, 12});
        f.insertSection(1, 2, {20, 21});
        pump();
        f.rec->clear();

        QCOMPARE(f.insertItems(1, 1, {25, 26}), 0);
        pump();
        QCOMPARE(rowLog(f), QStringList{"ins(4,5)"});
        VERIFY_SEC(f);

        f.rec->clear();
        QCOMPARE(f.removeItems(0, 0, 2), 0);
        pump();
        QCOMPARE(rowLog(f), QStringList{"rem(0,1)"});
        VERIFY_SEC(f);

        f.rec->clear();
        QCOMPARE(f.moveItems(1, 0, 1, 2), 0);  // down inside section 1 (rows 1..4)
        pump();
        QCOMPARE(rowLog(f).size(), 1);
        QVERIFY(rowLog(f).first().startsWith(QLatin1String("mov(")));
        VERIFY_SEC(f);

        f.rec->clear();
        QCOMPARE(f.moveItems(1, 3, 1, 0), 0);  // up
        pump();
        QCOMPARE(rowLog(f).size(), 1);
        VERIFY_SEC(f);

        f.rec->clear();
        QCOMPARE(f.updateItem(1, 1), 0);
        pump();
        QCOMPARE(f.rec->log, QStringList{"chg(2,2)"});
        VERIFY_SEC(f);
    }

    void itemAndPagedUpdatesCarryTheItemRoles()
    {
        SecFixture f;
        f.insertSection(0, 1, {10, 11, 12, 13}, 2);
        pump();
        QList<QList<int>> seen;
        connect(f.model, &QAbstractItemModel::dataChanged, this, [&](const QModelIndex &, const QModelIndex &, const QList<int> &r) { seen << r; });
        f.updateItem(0, 0);
        f.loadMore(0, 1);  // section_updated: the kept rows refresh
        pump();
        disconnect(f.model, nullptr, this, nullptr);
        QVERIFY(seen.size() >= 2);
        for (const QList<int> &r : seen)
            QVERIFY(r.contains(LeasingListModel::KindRole));
    }

    void itemMoveRangeForwardIsSplitIntoSingleMoves()
    {
        SecFixture f;
        f.insertSection(0, 1, {10, 11, 12, 13, 14, 15});
        pump();
        f.rec->clear();
        QCOMPARE(f.moveItems(0, 1, 3, 3), 0);  // items 11,12,13 behind 14,15 (index 3 after removal)
        pump();
        QCOMPARE(rowLog(f).size(), 3);          // split into single moves
        QCOMPARE(f.mismatch(), QString());      // the final rows are right
        // (unlike the flat list, the sectioned running coordinates agree for this forward move)
        QVERIFY(f.rec->errors.isEmpty());
    }

    void itemMoveRangeIsSplitIntoSingleMoves()
    {
        // Upward block move (to < from): each single move is correct in running coordinates.
        SecFixture f;
        f.insertSection(0, 1, {10, 11, 12, 13, 14, 15});
        f.insertSection(1, 2, {20});
        pump();
        f.rec->clear();
        QCOMPARE(f.moveItems(0, 3, 2, 0), 0);  // items 13,14 to the front
        pump();
        QCOMPARE(rowLog(f), (QStringList{"mov(3,3->0)", "mov(4,4->1)"}));
        VERIFY_SEC(f);
    }

    void itemOpsAcrossSectionBoundariesKeepSectionRoles()
    {
        SecFixture f;
        f.insertSection(0, 1, {10});
        f.insertSection(1, 2, {20});
        f.insertSection(2, 3, {30});
        pump();
        f.insertItems(0, 1, {11, 12});  // grows the first section; later sections shift down
        pump();
        VERIFY_SEC(f);
        f.removeItems(1, 0, 1);  // empties the middle section: one empty section row
        pump();
        VERIFY_SEC(f);
        QCOMPARE(f.model->sectionCount(), 3);
        QCOMPARE(f.model->itemCount(1), 0);
        QVERIFY(f.model->headerAt(1) != nullptr);
        f.insertItems(1, 0, {21});
        pump();
        VERIFY_SEC(f);
    }

    void pagedSectionGrowsThroughRequestMore()
    {
        SecFixture f;
        QCOMPARE(f.insertSection(0, 1, {10, 11, 12, 13, 14, 15, 16, 17}, 3), 0);
        f.insertSection(1, 2, {20, 21});
        pump();
        QCOMPARE(f.model->itemCount(0), 3);  // the loaded prefix only
        VERIFY_SEC(f);
        dltest_sectioned_clear_requests(f.ctl);
        f.model->requestMore(0);
        int64_t sections[4], indexes[4];
        QCOMPARE(dltest_sectioned_requests(f.ctl, sections, indexes, 4), qint64(1));
        QCOMPARE(sections[0], qint64(0));
        QCOMPARE(indexes[0], qint64(3));
        QCOMPARE(dltest_live_leases(), qint64(0));  // requesting never acquires
        f.rec->clear();
        QCOMPARE(dltest_sectioned_load_requested(f.ctl, 3), qint64(1));
        f.shadow[0].items << f.shadow[0].pending.takeFirst() << f.shadow[0].pending.takeFirst() << f.shadow[0].pending.takeFirst();
        pump();
        QCOMPARE(f.model->itemCount(0), 6);
        QCOMPARE(f.rec->log, (QStringList{"ins(3,5)", "chg(0,2)"}));  // section_updated: new rows after the loaded prefix, the kept rows refresh
        VERIFY_SEC(f);
        QCOMPARE(f.loadMore(0, 5), 0);  // the rest (two more)
        pump();
        QCOMPARE(f.model->itemCount(0), 8);
        VERIFY_SEC(f);
        f.model->requestMore(0);  // fully loaded: a request past the end
        f.model->requestMore(9);  // out of range: ignored
    }

    void reloadResetsAndRebuildsHeaders()
    {
        SecFixture f;
        f.insertSection(0, 1, {10, 11});
        f.insertSection(1, 2, {20});
        pump();
        QObject *before = f.model->headerAt(0);
        QVERIFY(before);
        QCOMPARE(CountingHeader::live.load(), 1);
        f.rec->clear();
        QCOMPARE(f.reload(), 0);
        pump();
        QCOMPARE(f.rec->log, QStringList{"reset"});
        VERIFY_SEC(f);
        QCOMPARE(CountingHeader::live.load(), 0);  // the old header objects went with their leases
        QObject *after = f.model->headerAt(0);
        QVERIFY(after);
        QCOMPARE(CountingHeader::live.load(), 1);
    }

    void headerObjectsAreBuiltLazilyOnePerSection()
    {
        SecFixture f;
        f.insertSection(0, 1, {10});
        f.insertSection(1, 2, {20});
        f.insertSection(2, 3, {30});
        pump();
        QCOMPARE(CountingHeader::live.load(), 0);  // nothing asked for yet
        QObject *a = f.model->headerAt(1);
        QVERIFY(a);
        QCOMPARE(f.model->headerAt(1), a);  // cached
        QCOMPARE(CountingHeader::live.load(), 1);
        QCOMPARE(f.model->headerForSection(f.model->sectionKey(1)), a);
        QVERIFY(f.model->headerForSection(QStringLiteral("no such section")) == nullptr);
        QCOMPARE(f.model->headerAt(0) != nullptr && f.model->headerAt(2) != nullptr, true);
        QCOMPARE(CountingHeader::live.load(), 3);
    }

    void headerLeasesAreReleasedWhenSectionsLeave()
    {
        SecFixture f;
        for (int s = 0; s < 4; ++s)
            f.insertSection(s, s + 1, {qint64(s * 10 + 1), qint64(s * 10 + 2)});
        pump();
        for (int s = 0; s < 4; ++s)
            QVERIFY(f.model->headerAt(s));
        QCOMPARE(CountingHeader::live.load(), 4);
        f.removeSections(1, 1);
        pump();
        QCOMPARE(CountingHeader::live.load(), 3);
        f.removeSections(0, 2);
        pump();
        QCOMPARE(CountingHeader::live.load(), 1);
        VERIFY_SEC(f);
        f.removeSections(0, 1);
        pump();
        QCOMPARE(CountingHeader::live.load(), 0);
        QCOMPARE(f.model->sectionCount(), 0);
    }

    void headersGoWithTheModel()
    {
        auto *f = new SecFixture(false);
        f->insertSection(0, 1, {10});
        f->insertSection(1, 2, {20});
        pump();
        f->model->headerAt(0);
        f->model->headerAt(1);
        QCOMPARE(CountingHeader::live.load(), 2);
        delete f;
        pump();
        QCOMPARE(CountingHeader::live.load(), 0);
    }

    void sectionedRowsLeaseThroughDeltaListRow()
    {
        SecFixture f(false);
        f.insertSection(0, 1, {10, 11});
        f.insertSection(1, 2, {20});
        pump();
        deltalist::DeltaListRow row;
        row.setModel(f.model);
        row.setIndex(2);
        static_cast<QQmlParserStatus *>(&row)->componentComplete();
        QVERIFY(row.loaded());
        QVERIFY(row.value() != nullptr);
        QCOMPARE(dltest_live_leases(), qint64(1));
        const QVariant key = row.key();
        QCOMPARE(key, f.model->rowKey(2));
        QCOMPARE(row.kind(), 0);
        QCOMPARE(row.value()->property("itemKey").toLongLong(), qint64(20));
        QCOMPARE(itemAt(f.model, 0), (std::pair<qint64, qint64>{10, 0}));
        QCOMPARE(itemAt(f.model, 1), (std::pair<qint64, qint64>{11, 0}));
        QCOMPARE(itemAt(f.model, 2), (std::pair<qint64, qint64>{20, 0}));
        // The section moves to the front: the row's item is now at index 0; the index follows, lease and value stay.
        QObject *value = row.value();
        QCOMPARE(f.moveSection(1, 0), 0);
        connect(f.model, &QAbstractItemModel::rowsMoved, &row, [&] { row.setIndex(0); });
        pump();
        QCOMPARE(row.value(), value);
        QCOMPARE(row.key(), key);
        QCOMPARE(dltest_live_leases(), qint64(1));
        QCOMPARE(f.mismatch(), QString());
        QCOMPARE(itemAt(f.model, 0), (std::pair<qint64, qint64>{20, 0}));
        QCOMPARE(f.updateItem(1, 1), 0);
        pump();
        QCOMPARE(itemAt(f.model, 2), (std::pair<qint64, qint64>{11, 1}));
    }

    void failedSourceEmitsFailed()
    {
        dl_slist *list = nullptr;
        dltest_ctl *ctl = dltest_sectioned_failing_new("sections broke", &list);
        auto *model = new SectionedDeltaListModel(list);
        pump();
        QSignalSpy failed(model, &SectionedDeltaListModel::failed);
        QCOMPARE(dltest_sectioned_fail(ctl), 0);
        pump();
        QCOMPARE(failed.count(), 1);
        QVERIFY(failed.first().at(0).toString().contains(QStringLiteral("sections broke")));
        delete model;
        dltest_ctl_release(ctl);
    }

    void nullSourceIsEmpty()
    {
        SectionedDeltaListModel model(nullptr);
        QCOMPARE(model.rowCount(), 0);
        QCOMPARE(model.sectionCount(), 0);
        model.requestMore(0);
    }

    void manyDeltasStayConsistent()
    {
        SecFixture f;
        for (int s = 0; s < 5; ++s)
            f.insertSection(s, s + 1, {qint64(s * 100 + 1), qint64(s * 100 + 2), qint64(s * 100 + 3)});
        f.moveSection(4, 0);
        f.removeSections(2, 1);
        f.insertItems(1, 1, {900, 901});
        f.moveItems(0, 0, 1, 2);
        f.updateHeader(3);
        f.updateItem(2, 0);
        f.removeItems(3, 0, 3);
        f.moveSection(0, 3);
        pump();
        VERIFY_SEC(f);
        QCOMPARE(f.model->sectionCount(), 4);
    }
};

DLT_TEST_MAIN(tst_SectionedModel)
#include "tst_sectionedmodel.moc"
