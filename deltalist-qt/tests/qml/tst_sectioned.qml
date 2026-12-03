import QtQuick
import QtTest
import Qt.labs.qmlmodels
import DeltaList

// SectionedDeltaListModel in a ListView grouped by the `section` role.
Item {
    id: root
    width: 200
    height: 600

    QtObject {
        id: counters
        property int rows: 0
        property int rowsDestroyed: 0
        property int sections: 0
        property int sectionsDestroyed: 0
        property int emptyRows: 0
        property int emptyRowsDestroyed: 0
        readonly property int liveEmptyRows: emptyRows - emptyRowsDestroyed
        readonly property int liveRows: rows - rowsDestroyed
        readonly property int liveSections: sections - sectionsDestroyed
        function reset() { rows = 0; rowsDestroyed = 0; sections = 0; sectionsDestroyed = 0; emptyRows = 0; emptyRowsDestroyed = 0 }
    }

    Component {
        id: viewC
        ListView {
            id: view
            width: 200
            height: 600
            cacheBuffer: 0
            section.property: "section"
            section.criteria: ViewSection.FullString
            section.labelPositioning: ViewSection.InlineLabels | ViewSection.CurrentLabelAtStart
            section.delegate: Item {
                id: sd
                required property string section
                property var header: view.model ? view.model.headerForSection(section) : null
                width: 200
                height: 24
                Connections {
                    target: view.model
                    function onHeadersChanged() { sd.header = view.model ? view.model.headerForSection(sd.section) : null }
                }
                Component.onCompleted: counters.sections++
                Component.onDestruction: counters.sectionsDestroyed++
            }
            delegate: Item {
                id: del
                required property int index
                required property string section
                required property int sectionIndex
                width: 200
                height: 20
                property alias lease: lease
                DeltaListRow { id: lease; model: del.ListView.view ? del.ListView.view.model : null; index: del.index }
                Component.onCompleted: counters.rows++
                Component.onDestruction: counters.rowsDestroyed++
            }
        }
    }

    // Exactly the configuration of the docs: one sticky label for the current section.
    Component {
        id: stickyC
        ListView {
            id: view
            width: 200
            height: 200
            cacheBuffer: 0
            clip: true
            section.property: "section"
            section.criteria: ViewSection.FullString
            section.labelPositioning: ViewSection.CurrentLabelAtStart
            section.delegate: Item {
                id: sd
                required property string section
                property var header: view.model ? view.model.headerForSection(section) : null
                width: 200
                height: 24
                Component.onCompleted: counters.sections++
                Component.onDestruction: counters.sectionsDestroyed++
            }
            delegate: Item {
                id: del
                required property int index
                width: 200
                height: 20
                DeltaListRow { model: del.ListView.view ? del.ListView.view.model : null; index: del.index }
            }
        }
    }

    // A DelegateChooser with a choice for the empty section row, selected by the enum.
    Component {
        id: chooserC
        ListView {
            id: view
            width: 200
            height: 600
            section.property: "section"
            section.criteria: ViewSection.FullString
            section.delegate: Item {
                required property string section
                objectName: "header " + section
                width: 200
                height: 24
            }
            delegate: DelegateChooser {
                role: "kind"
                DelegateChoice {
                    roleValue: 0
                    Item {
                        required property int index
                        readonly property bool emptySection: false
                        width: 200
                        height: 20
                    }
                }
                DelegateChoice {
                    roleValue: SectionedDeltaListModel.EmptySectionKind
                    Item {
                        id: emptyDel
                        required property int index
                        required property string section
                        readonly property bool emptySection: true
                        property alias lease: emptyLease
                        width: 200
                        height: 20
                        DeltaListRow { id: emptyLease; model: emptyDel.ListView.view ? emptyDel.ListView.view.model : null; index: emptyDel.index }
                        Component.onCompleted: counters.emptyRows++
                        Component.onDestruction: counters.emptyRowsDestroyed++
                    }
                }
            }
        }
    }

    TestCase {
        id: tc
        name: "Sectioned"
        when: windowShown
        property var views: []

        function init() { counters.reset(); dlt.pump() }
        function cleanup() {
            for (var i = 0; i < views.length; ++i) views[i].destroy()
            views = []
            wait(0); dlt.pump(); dlt.destroyAll()
            compare(dlt.leases, 0); compare(dlt.rowLeases, 0); compare(dlt.liveHeaders, 0)
        }
        function settle(v) { dlt.pump(); v.forceLayout(); wait(0); dlt.pump(); v.forceLayout() }
        function make(s) {
            var v = viewC.createObject(root, { model: s.model })
            views.push(v)
            settle(v)
            return v
        }
        // rows and section delegates match the model, leases match the item row delegates
        // exactSections: ListView itself keeps a stale label delegate after some mutations (a plain ListModel does the
        // same), so only the first, mutation-free layout is held to the exact count; later ones to "at least".
        function checkConsistent(v, s, totalRows, sectionsWithRows, exactSections, emptyRows) {
            var items = totalRows - (emptyRows || 0)
            // one inline label per section with rows, plus the sticky label of the current section; replaced
            // delegates are deleted a turn of the event loop later
            var wantSections = sectionsWithRows + (sectionsWithRows > 0 ? 1 : 0)
            tryVerify(function () {
                v.forceLayout(); dlt.pump()
                return counters.liveRows === totalRows && (exactSections ? counters.liveSections === wantSections : counters.liveSections >= wantSections)
                    && dlt.leases === items && dlt.rowLeases === items
            }, 5000, "rows " + counters.liveRows + "/" + totalRows + ", sections " + counters.liveSections + "/" + wantSections
                     + ", leases " + dlt.leases + ", row leases " + dlt.rowLeases)
            compare(v.count, totalRows)
            var m = v.model
            for (var r = 0; r < totalRows; ++r) {
                var d = v.itemAtIndex(r)
                var sec = m.sectionOfRow(r)
                compare(d.section, m.sectionKey(sec), "row " + r + " section")
                compare(d.sectionIndex, sec, "row " + r + " sectionIndex")
                compare(d.lease.loaded, !m.isEmptySectionRow(r))
            }
        }

        function test_flattenedRowsAndSectionDelegates() {
            var s = dlt.sectioned()
            var v = make(s)
            compare(v.count, 0)
            s.insertSection(0, 1, [10, 11, 12])
            s.insertSection(1, 2, [20, 21])
            s.insertSection(2, 3, [30])
            settle(v)
            checkConsistent(v, s, 6, 3, true)
            compare(v.model.sectionCount, 3)
            compare(v.currentSection, v.model.sectionKey(0))
            for (var i = 0; i < 3; ++i) verify(v.model.headerAt(i) !== null)
            compare(dlt.liveHeaders, 3)
            // distinct headers, the one `headerForSection` gives is the one `headerAt` gives
            verify(v.model.headerAt(0) !== v.model.headerAt(1))
            compare(v.model.headerForSection(v.model.sectionKey(2)), v.model.headerAt(2))
        }

        function test_currentLabelAtStartTracksTheScrollPosition() {
            var s = dlt.sectioned()
            for (var i = 0; i < 8; ++i) s.insertSection(i, i + 1, [i * 10 + 1, i * 10 + 2, i * 10 + 3, i * 10 + 4, i * 10 + 5])
            dlt.pump()
            var v = stickyC.createObject(root, { model: s.model })
            views.push(v)
            settle(v)
            compare(v.count, 40)
            var m = v.model
            compare(v.currentSection, m.sectionKey(0))
            verify(m.headerForSection(v.currentSection) !== null)
            verify(counters.liveSections >= 1)
            // scroll into the fourth section: the current section follows
            v.positionViewAtIndex(3 * 5 + 1, ListView.Beginning)
            settle(v)
            compare(v.currentSection, m.sectionKey(m.sectionOfRow(v.indexAt(0, v.contentY + 30))))
            verify(m.headerForSection(v.currentSection) !== null)
            compare(m.headerForSection(v.currentSection), m.headerAt(3))
            // leases follow the delegates the view built, not the 40 rows
            compare(dlt.leases, dlt.rowLeases)
            verify(dlt.leases < 40)
            // removing the sections that are not current releases their header objects (the current one's was asked for)
            var asked = dlt.liveHeaders
            verify(asked >= 1)
            s.removeSections(0, 8)
            settle(v)
            compare(dlt.liveHeaders, 0)
            compare(dlt.leases, 0)
        }

        function test_sectionInsertRemoveMove() {
            var s = dlt.sectioned()
            var v = make(s)
            s.insertSection(0, 1, [10, 11])
            s.insertSection(1, 2, [20])
            settle(v)
            checkConsistent(v, s, 3, 2)
            var key1 = v.model.sectionKey(1)

            s.insertSection(1, 5, [50, 51, 52])  // in the middle
            settle(v)
            checkConsistent(v, s, 6, 3)
            compare(v.model.sectionKey(2), key1)  // the old second section is now third, same key

            s.moveSection(2, 0)
            settle(v)
            checkConsistent(v, s, 6, 3)
            compare(v.model.sectionKey(0), key1)

            s.removeSections(1, 1)  // k1 (two rows) goes
            settle(v)
            checkConsistent(v, s, 4, 2)
            // header leases are released with their sections
            for (var i = 0; i < v.model.sectionCount; ++i) verify(v.model.headerAt(i) !== null)
            compare(dlt.liveHeaders, 2)

            s.removeSections(0, 2)
            settle(v)
            checkConsistent(v, s, 0, 0)
            compare(v.model.sectionCount, 0)
            compare(dlt.liveHeaders, 0)
        }

        function test_itemOps() {
            var s = dlt.sectioned()
            var v = make(s)
            s.insertSection(0, 1, [10, 11, 12])
            s.insertSection(1, 2, [20, 21])
            settle(v)
            s.insertItems(1, 0, [25, 26])
            settle(v)
            checkConsistent(v, s, 7, 2)
            s.removeItems(0, 0, 2)
            settle(v)
            checkConsistent(v, s, 5, 2)
            s.moveItems(1, 0, 2, 3)  // 25,26 behind the others
            settle(v)
            checkConsistent(v, s, 5, 2)
            s.removeItems(0, 0, 1)  // the first section has no items left: the empty section row keeps its header
            settle(v)
            checkConsistent(v, s, 5, 2, false, 1)
            compare(v.model.sectionCount, 2)
            s.insertItems(0, 0, [13])
            settle(v)
            checkConsistent(v, s, 5, 2)
        }

        // The header delegate of a section that is on screen, or null.
        function headerItem(v, section) {
            var children = v.contentItem.children
            for (var i = 0; i < children.length; ++i)
                if (children[i].objectName === "header " + section && children[i].visible) return children[i]
            return null
        }

        function test_emptySectionShowsItsHeader() {
            compare(SectionedDeltaListModel.EmptySectionKind, -2)
            var s = dlt.sectioned()
            var v = chooserC.createObject(root, { model: s.model })
            views.push(v)
            s.insertSection(0, 1, [10])
            s.insertSection(1, 2, [])
            s.insertSection(2, 3, [30])
            settle(v)
            var m = v.model
            var key = m.sectionKey(1)
            compare(v.count, 3)
            tryVerify(function () { v.forceLayout(); return headerItem(v, key) !== null })
            var row = v.itemAtIndex(1)
            verify(row.emptySection)
            compare(row.section, key)
            verify(!row.lease.loaded)
            compare(counters.liveEmptyRows, 1)
            compare(dlt.leases, 0)  // this view's item delegates lease nothing, and the empty row never does
            // the header sits directly above the empty row
            compare(headerItem(v, key).y + headerItem(v, key).height, row.y)

            s.insertItems(1, 0, [20])
            settle(v)
            tryVerify(function () { v.forceLayout(); return counters.liveEmptyRows === 0 })
            compare(v.count, 3)
            verify(!v.itemAtIndex(1).emptySection)
            tryVerify(function () { v.forceLayout(); return headerItem(v, key) !== null })

            s.removeItems(1, 0, 1)
            settle(v)
            tryVerify(function () { v.forceLayout(); return counters.liveEmptyRows === 1 })
            compare(v.count, 3)
            verify(v.itemAtIndex(1).emptySection)
            tryVerify(function () { v.forceLayout(); return headerItem(v, key) !== null })
            compare(headerItem(v, key).y + headerItem(v, key).height, v.itemAtIndex(1).y)
        }

        function test_headerUpdateReplacesTheHeaderObject() {
            var s = dlt.sectioned()
            var v = make(s)
            s.insertSection(0, 1, [10])
            s.insertSection(1, 2, [20])
            settle(v)
            var sd0 = v.model.headerAt(0)
            var sd1 = v.model.headerAt(1)
            compare(dlt.liveHeaders, 2)
            s.updateHeader(0)
            settle(v)
            checkConsistent(v, s, 2, 2)
            var fresh = v.model.headerAt(0)
            verify(fresh !== null)
            verify(fresh.serial !== sd0.serial)
            compare(v.model.headerAt(1).serial, sd1.serial)
            compare(dlt.liveHeaders, 2)  // the replaced object is gone
        }

        function test_pagedSectionGrowsOnRequestMore() {
            var s = dlt.sectioned()
            var v = make(s)
            s.insertPagedSection(0, 1, [10, 11, 12, 13, 14, 15], 2)
            s.insertSection(1, 2, [20])
            settle(v)
            checkConsistent(v, s, 3, 2)
            s.clearSectionRequests()
            v.model.requestMore(0)
            compare(s.sectionRequests().length, 1)
            compare(s.sectionRequests()[0], [0, 2])
            compare(dlt.leases, 3)  // requesting does not acquire
            compare(s.loadRequestedSections(2), 1)
            settle(v)
            checkConsistent(v, s, 5, 2)
            v.model.requestMore(0)
            s.loadRequestedSections(10)
            settle(v)
            checkConsistent(v, s, 7, 2)
        }

        function test_reload() {
            var s = dlt.sectioned()
            var v = make(s)
            s.insertSection(0, 1, [10, 11])
            s.insertSection(1, 2, [20])
            settle(v)
            checkConsistent(v, s, 3, 2, true)
            v.model.headerAt(0); v.model.headerAt(1)
            var before = v.model.headerAt(0).serial
            s.reloadSections()
            settle(v)
            checkConsistent(v, s, 3, 2)
            // the header leases were replaced: the old objects are gone, new ones are built on demand
            verify(v.model.headerAt(0).serial !== before)
            tryVerify(function () { dlt.pump(); return dlt.liveHeaders <= 2 })
            // and a delta after the reload still applies
            s.insertSection(2, 3, [30])
            settle(v)
            checkConsistent(v, s, 4, 3)
        }

        function test_modelDestroyedReleasesRowsAndHeaders() {
            var s = dlt.sectioned()
            var v = make(s)
            s.insertSection(0, 1, [10, 11])
            s.insertSection(1, 2, [20])
            settle(v)
            v.model.headerAt(0); v.model.headerAt(1)
            compare(dlt.leases, 3)
            compare(dlt.liveHeaders, 2)
            s.destroyModel()
            dlt.pump()
            compare(dlt.leases, 0)
            compare(dlt.liveHeaders, 0)
            v.model = null
            settle(v)
            compare(counters.liveRows, 0)
        }
    }
}
