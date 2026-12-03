import QtQuick
import QtTest
import DeltaList

// A 10,000 row ListView: leases exist only for the delegates ListView creates, bounded by height + 2 * cacheBuffer.
Item {
    id: root
    width: 200
    height: 400

    QtObject {
        id: counters
        property int created: 0
        property int destroyed: 0
        readonly property int live: created - destroyed
        function reset() { created = 0; destroyed = 0 }
    }

    readonly property int rowHeight: 20
    readonly property int viewHeight: 400

    Component {
        id: viewC
        ListView {
            id: view
            width: 200
            height: root.viewHeight
            clip: true
            delegate: Item {
                id: del
                required property int index
                width: 200
                height: root.rowHeight
                DeltaListRow { id: lease; model: del.ListView.view ? del.ListView.view.model : null; index: del.index }
                Component.onCompleted: counters.created++
                Component.onDestruction: counters.destroyed++
            }
        }
    }

    TestCase {
        id: tc
        name: "Scrolling10k"
        when: windowShown
        property var views: []

        function init() { counters.reset(); dlt.pump() }
        function cleanup() {
            for (var i = 0; i < views.length; ++i) views[i].destroy()
            views = []
            wait(0); dlt.pump(); dlt.destroyAll()
            compare(dlt.leases, 0); compare(dlt.rowLeases, 0); compare(dlt.liveRows, 0)
        }

        function bound(cacheBuffer) { return Math.ceil((root.viewHeight + 2 * cacheBuffer) / root.rowHeight) + 3 }
        function minimum() { return Math.ceil(root.viewHeight / root.rowHeight) }

        // leases == delegates ListView instantiated, and bounded
        function check(v, cacheBuffer, what) {
            v.forceLayout()
            dlt.pump()
            compare(dlt.leases, counters.live, what + ": item leases vs delegates")
            compare(dlt.rowLeases, counters.live, what + ": row leases vs delegates")
            compare(dlt.liveRows, counters.live, what + ": row objects vs delegates")
            verify(counters.live >= minimum(), what + ": too few delegates: " + counters.live)
            verify(counters.live <= bound(cacheBuffer), what + ": " + counters.live + " delegates exceeds bound " + bound(cacheBuffer))
        }

        function test_scroll_data() { return [ { cb: 0 }, { cb: 100 }, { cb: 400 } ] }
        function test_scroll(data) {
            var s = dlt.range(10000)
            var v = viewC.createObject(root, { model: s.model, cacheBuffer: data.cb })
            views.push(v)
            compare(v.count, 10000)
            check(v, data.cb, "initial")
            verify(dlt.leases < 100)  // not 10,000

            v.contentY = 2000; check(v, data.cb, "contentY 2000")
            v.positionViewAtIndex(5000, ListView.Center); check(v, data.cb, "center 5000")
            v.positionViewAtIndex(9999, ListView.End); check(v, data.cb, "index 9999")
            v.positionViewAtEnd(); check(v, data.cb, "end")
            v.positionViewAtBeginning(); check(v, data.cb, "beginning")
            for (var i = 0; i < 40; ++i) {
                v.contentY = (i * 7919) % (10000 * root.rowHeight - root.viewHeight)
                check(v, data.cb, "jump " + i)
            }
            // small steps, as a flick would
            v.contentY = 50000
            for (var j = 0; j < 100; ++j) {
                v.contentY += 7
                check(v, data.cb, "step " + j)
            }
            // The delegate at the first visible row shows that row's item.
            var first = v.itemAt(0, v.contentY + 1)
            verify(first !== null)
            compare(first.index, Math.floor((v.contentY + 1) / root.rowHeight))

            v.destroy(); views = []
            wait(0); dlt.pump()
            compare(counters.live, 0)
            compare(dlt.leases, 0)
            compare(dlt.rowLeases, 0)
            s.destroyModel()
        }

        function test_deltasWhileScrolledKeepTheBound() {
            var s = dlt.range(10000)
            var v = viewC.createObject(root, { model: s.model, cacheBuffer: 100 })
            views.push(v)
            v.positionViewAtIndex(4000, ListView.Beginning)
            check(v, 100, "positioned")
            s.insert(4005, [20000, 20001, 20002])
            dlt.pump(); check(v, 100, "insert")
            s.remove(3990, 30)
            dlt.pump(); check(v, 100, "remove")
            s.move(4003, 4010)
            dlt.pump(); check(v, 100, "move")
            s.reload([1, 2, 3])
            dlt.pump(); v.forceLayout(); wait(0); dlt.pump(); v.forceLayout()
            compare(v.count, 3)
            compare(counters.live, 3)
            compare(dlt.leases, 3)
            compare(dlt.rowLeases, 3)
            s.reload([])
            dlt.pump(); v.forceLayout(); wait(0); dlt.pump()
            compare(dlt.leases, 0)
            compare(counters.live, 0)
        }
    }
}
