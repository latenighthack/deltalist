import QtQuick
import QtTest
import DeltaList

// DeltaListRow inside a real ListView: value identity through moves, lease release on delegate destruction,
// successor-before-release on delegate reuse, model destruction.
Item {
    id: root
    width: 200
    height: 200

    QtObject {
        id: counters
        property int created: 0
        property int destroyed: 0
        property int reused: 0
        readonly property int live: created - destroyed
        function reset() { created = 0; destroyed = 0; reused = 0 }
    }

    Component {
        id: viewC
        ListView {
            id: view
            width: 200
            height: 100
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
                ListView.onReused: counters.reused++
            }
        }
    }

    TestCase {
        id: tc
        name: "DeltaListRow"
        when: windowShown

        property var views: []
        function init() { counters.reset(); dlt.pump() }
        function cleanup() {
            // a failed test must not leak into the next one
            for (var i = 0; i < views.length; ++i) views[i].destroy()
            views = []
            wait(0); dlt.pump()
            dlt.destroyAll()
            compare(dlt.leases, 0); compare(dlt.rowLeases, 0); compare(dlt.liveRows, 0)
        }

        function makeView(model, props) {
            var v = viewC.createObject(root, Object.assign({ model: model, cacheBuffer: 0 }, props || {}))
            views.push(v)
            v.forceLayout()
            return v
        }
        function destroyView(v) {
            views.splice(views.indexOf(v), 1)
            v.destroy(); wait(0); dlt.pump()
        }

        function test_leasePerDelegate() {
            var s = dlt.flat([0, 1, 2, 3])
            var v = makeView(s.model)
            compare(counters.live, 4)
            compare(dlt.leases, 4)
            compare(dlt.rowLeases, 4)
            compare(dlt.liveRows, 4)
            for (var i = 0; i < 4; ++i) {
                var l = v.itemAtIndex(i).lease
                compare(l.key, i)
                compare(l.kind, 0)
                verify(l.loaded)
                verify(l.value !== null)
                compare(l.count, 4)
            }
            destroyView(v)
            compare(dlt.leases, 0)
            s.destroyModel()
        }

        function test_valueSurvivesMoves() {
            var s = dlt.flat([0, 1, 2, 3, 4])
            var v = makeView(s.model)
            var serial = []
            for (var i = 0; i < 5; ++i) serial.push(v.itemAtIndex(i).lease.value.serial)
            var created = dlt.createdRows
            s.move(0, 3)
            dlt.pump(); v.forceLayout()
            s.move(4, 1)
            dlt.pump(); v.forceLayout()
            s.moveRange(3, 2, 0)
            dlt.pump(); v.forceLayout()
            // original keys: 0..4; check every delegate against its key
            for (var j = 0; j < 5; ++j) {
                var l = v.itemAtIndex(j).lease
                compare(l.index, j)
                compare(v.model.data(v.model.index(j, 0), 258), l.key)  // KeyRole
                compare(l.value.serial, serial[l.key])
            }
            compare(dlt.createdRows, created)
            compare(dlt.leases, 5)
            destroyView(v)
            s.destroyModel()
        }

        function test_delegatesDestroyedReleaseLeases() {
            var s = dlt.flat([0, 1, 2, 3, 4, 5])
            var v = makeView(s.model)
            verify(dlt.leases >= 5 && dlt.leases <= 6)  // 100px / 20px = 5 rows, plus the one ListView lays out past the edge
            compare(dlt.leases, counters.live)
            var before = dlt.leases
            s.remove(0, 3)
            dlt.pump(); v.forceLayout(); wait(0); dlt.pump()
            compare(dlt.leases, counters.live)
            compare(dlt.leases, 3)
            s.remove(0, 3)
            dlt.pump(); v.forceLayout(); wait(0); dlt.pump()
            compare(counters.live, 0)
            compare(dlt.leases, 0)
            compare(dlt.liveRows, 0)
            destroyView(v)
            s.destroyModel()
        }

        function test_destroyingTheViewReleases() {
            var s = dlt.range(10)
            var v = makeView(s.model)
            verify(dlt.leases > 0)
            destroyView(v)
            compare(counters.live, 0)
            compare(dlt.leases, 0)
            compare(dlt.liveRows, 0)
            s.destroyModel()
        }

        function test_reusedDelegateAcquiresSuccessorBeforeReleasing() {
            var s = dlt.range(200)
            var v = makeView(s.model, { reuseItems: true, cacheBuffer: 0 })
            for (var w = 1; w <= 10; ++w) { v.contentY = w * 20; v.forceLayout() }  // warm up the pool
            var created = counters.created
            var n = counters.live
            verify(n > 0)
            dlt.clearCreateLog()
            for (var i = 11; i <= 40; ++i) {
                v.contentY = i * 20
                v.forceLayout()
            }
            verify(counters.reused > 0)
            compare(counters.created, created)  // pure reuse: the delegate count is constant
            compare(counters.live, n)
            compare(dlt.leases, n)
            compare(dlt.rowLeases, n)
            var log = dlt.leasesAtCreate
            verify(log.length > 0)
            // Each reused delegate built its new row object while it still held the previous lease: n + 1 leases.
            for (var k = 0; k < log.length; ++k)
                compare(log[k], n + 1)
            s.destroyModel()
        }

        function test_modelDestroyedReleasesEverything() {
            var s = dlt.flat([0, 1, 2])
            var v = makeView(s.model)
            compare(dlt.leases, 3)
            s.destroyModel()
            compare(dlt.leases, 0)  // released before the view went away, without a pump
            compare(dlt.rowLeases, 0)
            dlt.pump()
            compare(dlt.leases, 0)
            for (var i = 0; i < 3; ++i) verify(!v.itemAtIndex(i).lease.loaded)  // the delegates stay, their rows are empty
            v.model = null  // an app binds model to the scenario; the delegates go with it
            v.forceLayout(); wait(0); dlt.pump()
            compare(counters.live, 0)
            destroyView(v)
        }

        function test_destroyDuringPendingCallbacksIsSafe() {
            var s = dlt.range(8)
            var v = makeView(s.model)
            s.insert(2, [100, 101])
            s.remove(0, 2)
            s.move(1, 4)
            s.destroyModel()
            dlt.pump()
            compare(dlt.leases, 0)
            compare(dlt.rowLeases, 0)
            v.model = null
            v.forceLayout(); wait(0); dlt.pump()
            compare(counters.live, 0)
            destroyView(v)
        }

        function test_modelSwitchReleasesOldLeases() {
            var a = dlt.flat([0, 1, 2])
            var b = dlt.flat([5, 6])
            var v = makeView(a.model)
            compare(dlt.leases, 3)
            v.model = b.model
            v.forceLayout(); dlt.pump(); wait(0); dlt.pump(); v.forceLayout()
            compare(dlt.leases, 2)
            compare(counters.live, 2)
            destroyView(v)
            a.destroyModel(); b.destroyModel()
        }
    }
}
