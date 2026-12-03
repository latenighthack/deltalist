import QtQuick
import QtTest
import Qt.labs.qmlmodels
import DeltaList

// Soft slots: placeholders (kind -1) request on creation and after each delta that leaves them unloaded;
// requestVisible requests without acquiring; a DelegateChooser on `kind` swaps the placeholder for the item.
Item {
    id: root
    width: 200
    height: 120

    QtObject {
        id: counters
        property int created: 0
        property int destroyed: 0
        readonly property int live: created - destroyed
        function reset() { created = 0; destroyed = 0 }
    }

    Component {
        id: viewC
        ListView {
            id: view
            width: 200
            height: 120
            cacheBuffer: 0
            clip: true
            delegate: Item {
                id: del
                required property int index
                width: 200
                height: 20
                property alias lease: lease
                DeltaListRow { id: lease; model: del.ListView.view ? del.ListView.view.model : null; index: del.index }
                Component.onCompleted: counters.created++
                Component.onDestruction: counters.destroyed++
            }
        }
    }

    Component {
        id: chooserViewC
        ListView {
            id: view
            width: 200
            height: 120
            cacheBuffer: 0
            clip: true
            delegate: DelegateChooser {
                role: "kind"
                DelegateChoice {
                    roleValue: -1
                    Item {
                        id: ph
                        objectName: "placeholder"
                        required property int index
                        width: 200; height: 20
                        DeltaListRow { model: ph.ListView.view ? ph.ListView.view.model : null; index: ph.index }
                    }
                }
                DelegateChoice {
                    roleValue: 0
                    Item {
                        id: it
                        objectName: "item"
                        required property int index
                        property alias lease: lease
                        width: 200; height: 20
                        DeltaListRow { id: lease; model: it.ListView.view ? it.ListView.view.model : null; index: it.index }
                    }
                }
            }
        }
    }

    TestCase {
        id: tc
        name: "SoftSlots"
        when: windowShown
        property var views: []

        function init() { counters.reset(); dlt.pump() }
        function cleanup() {
            for (var i = 0; i < views.length; ++i) views[i].destroy()
            views = []
            wait(0); dlt.pump(); dlt.destroyAll()
            compare(dlt.leases, 0); compare(dlt.rowLeases, 0)
        }
        function make(comp, s) {
            var v = comp.createObject(root, { model: s.model })
            views.push(v)
            v.forceLayout(); dlt.pump()
            return v
        }
        function count(arr, x) { var n = 0; for (var i = 0; i < arr.length; ++i) if (arr[i] === x) n++; return n }

        function test_placeholdersRequestOnCreation() {
            var s = dlt.soft(30)
            s.clearRequests()
            var v = make(viewC, s)
            verify(counters.live >= 6)
            var req = s.requests()
            for (var i = 0; i < counters.live; ++i) {
                var d = v.itemAtIndex(i)
                compare(d.lease.kind, -1)
                verify(!d.lease.loaded)
                compare(d.lease.value, null)
                verify(count(req, i) >= 1, "slot " + i + " was not requested")
            }
            compare(dlt.leases, 0)  // placeholders hold nothing
            s.destroyModel()
        }

        function test_requestsRepeatAfterEachDeltaThatLeavesThemUnloaded() {
            var s = dlt.soft(30)
            var v = make(viewC, s)
            var n = counters.live
            // load slots 0 and 1
            s.clearRequests()
            compare(s.softLoad(0, 2), 0)
            dlt.pump(); v.forceLayout()
            compare(dlt.leases, 2)
            compare(v.itemAtIndex(0).lease.kind, 0)
            compare(v.itemAtIndex(1).lease.kind, 0)
            var req = s.requests()
            for (var i = 0; i < n; ++i) {
                if (i < 2) compare(count(req, i), 0, "loaded slot " + i + " requested again")
                else verify(count(req, i) >= 1, "unloaded slot " + i + " not requested after the delta")
            }
            // another delta, loading something off screen: the visible placeholders ask again
            s.clearRequests()
            s.softLoad(25, 1)
            dlt.pump()
            req = s.requests()
            for (var j = 2; j < n; ++j) verify(count(req, j) >= 1, "slot " + j)
            compare(dlt.leases, 2)
            // load what was requested
            s.softLoadRequested()
            dlt.pump(); v.forceLayout()
            compare(dlt.leases, counters.live)
            s.clearRequests()
            s.softLoad(29, 1)
            dlt.pump()
            compare(s.requests().length, 0)  // everything visible is loaded: nothing to ask for
            s.destroyModel()
        }

        function test_requestVisibleRecordsWithoutAcquiring() {
            var s = dlt.soft(30)
            var leases = dlt.leases
            compare(s.softLoad(0, 1), 0)
            dlt.pump()
            s.clearRequests()
            s.model.requestVisible(8, 10)
            compare(s.requests(), [8, 9, 10])
            compare(dlt.leases, leases)
            compare(dlt.rowLeases, 0)
            s.model.request(20)
            compare(s.requests(), [8, 9, 10, 20])
            compare(dlt.leases, leases)
            s.destroyModel()
        }

        function test_delegateChooserSwapsPlaceholderWhenASlotLoads() {
            var s = dlt.soft(10)
            var v = make(chooserViewC, s)
            for (var i = 0; i < 4; ++i) compare(v.itemAtIndex(i).objectName, "placeholder")
            compare(s.softLoad(1, 1), 0)
            dlt.pump()
            tryVerify(function () { v.forceLayout(); var d = v.itemAtIndex(1); return d !== null && d.objectName === "item" })
            compare(v.itemAtIndex(1).objectName, "item")
            compare(v.itemAtIndex(0).objectName, "placeholder")
            compare(v.itemAtIndex(2).objectName, "placeholder")
            compare(v.itemAtIndex(1).lease.kind, 0)
            verify(v.itemAtIndex(1).lease.value !== null)
            compare(dlt.leases, 1)
            s.softLoad(0, 3)
            dlt.pump(); v.forceLayout()
            for (var j = 0; j < 3; ++j) compare(v.itemAtIndex(j).objectName, "item")
            tryVerify(function () { v.forceLayout(); dlt.pump(); return dlt.leases === 3 })  // the replaced delegates go away
            s.destroyModel()
        }
    }
}
