import QtQuick
import QtTest
import DeltaList

// reuseItems: a delegate in the view's reuse pool holds no lease and no row object, so the leases held equal the shown
// delegates. ListView, GridView and TableView, with the DeltaListRow on the delegate root's child and nested deeper.
Item {
    id: root
    width: 200
    height: 200

    QtObject {
        id: counters
        property int created: 0
        property int destroyed: 0
        property int pooled: 0       // delegates in a pool now
        property int pooledTotal: 0
        property int reusedOtherKey: 0
        readonly property int live: created - destroyed
        readonly property int shown: live - pooled
        function reset() { created = 0; destroyed = 0; pooled = 0; pooledTotal = 0; reusedOtherKey = 0 }
    }

    // Delegate content shared by the three views; the view's attached handlers stay on each delegate root.
    component Body: Item {
        id: body
        property Item host
        property var view
        property int row: -1
        property bool isPooled: false
        property var keyAtPool
        property alias lease: lease
        anchors.fill: parent
        Item {  // nested: the row is not a direct child of the delegate root
            Item { DeltaListRow { id: lease; model: body.view ? body.view.model : null; index: body.row } }
        }
        function pooled() { keyAtPool = row; isPooled = true; counters.pooled++; counters.pooledTotal++ }
        function reused() { isPooled = false; counters.pooled--; if (keyAtPool !== row) counters.reusedOtherKey++ }
        Component.onCompleted: counters.created++
        Component.onDestruction: { counters.destroyed++; if (isPooled) counters.pooled-- }
    }

    Component {
        id: listC
        ListView {
            width: 200; height: 200; clip: true; cacheBuffer: 0; reuseItems: true
            delegate: Item {
                id: del
                objectName: "delegate"
                required property int index
                property alias body: b
                width: 200; height: 20
                Body { id: b; view: del.ListView.view; row: del.index }
                ListView.onPooled: b.pooled()
                ListView.onReused: b.reused()
            }
        }
    }
    Component {
        id: gridC
        GridView {
            width: 200; height: 200; clip: true; cacheBuffer: 0; reuseItems: true
            cellWidth: 100; cellHeight: 20
            delegate: Item {
                id: del
                objectName: "delegate"
                required property int index
                property alias body: b
                width: 100; height: 20
                Body { id: b; view: del.GridView.view; row: del.index }
                GridView.onPooled: b.pooled()
                GridView.onReused: b.reused()
            }
        }
    }
    Component {
        id: tableC
        TableView {
            width: 200; height: 200; clip: true; reuseItems: true
            delegate: Item {
                id: del
                objectName: "delegate"
                required property int index
                property alias body: b
                implicitWidth: 200; implicitHeight: 20
                Body { id: b; view: del.TableView.view; row: del.index }
                TableView.onPooled: b.pooled()
                TableView.onReused: b.reused()
            }
        }
    }

    TestCase {
        id: tc
        name: "ReusePool"
        when: windowShown
        property var views: []

        function init() { counters.reset(); dlt.pump(); dlt.clearCreateLog() }
        function cleanup() {
            for (var i = 0; i < views.length; ++i) views[i].destroy()
            views = []
            wait(0); dlt.pump(); dlt.destroyAll()
            compare(dlt.leases, 0); compare(dlt.rowLeases, 0); compare(dlt.liveRows, 0)
        }

        function make(component, model) {
            var v = component.createObject(root, { model: model })
            views.push(v)
            v.forceLayout()
            return v
        }

        function delegates(v) {
            var r = [], c = v.contentItem.children
            for (var i = 0; i < c.length; ++i)
                if (c[i].objectName === "delegate") r.push(c[i])
            return r
        }

        function check(v, what) {
            v.forceLayout(); wait(0); dlt.pump(); v.forceLayout(); dlt.pump()
            compare(dlt.leases, counters.shown, what + ": item leases vs shown delegates")
            compare(dlt.rowLeases, counters.shown, what + ": row leases vs shown delegates")
            compare(dlt.liveRows, counters.shown, what + ": row objects vs shown delegates")
            if (counters.pooled > 0)
                verify(dlt.leases < counters.live, what + ": pooled delegates pin nothing")
            var all = delegates(v)
            for (var i = 0; i < all.length; ++i) {
                var b = all[i].body
                if (b.isPooled) {
                    verify(!b.lease.loaded, what + ": pooled row still loaded")
                    verify(b.lease.value === null, what + ": pooled row keeps a value")
                } else {
                    verify(b.lease.loaded, what + ": shown row not loaded, index " + b.row)
                    compare(b.lease.index, b.row)
                    compare(b.lease.key, v.model.data(v.model.index(b.row, 0), 258), what + ": key at " + b.row)  // KeyRole
                }
            }
        }

        // Qt 6.8's GridView accepts reuseItems but destroys its delegates instead of pooling them (6.12 pools).
        function skipUnlessPooling(v, data) {
            if (data.tag === "GridView" && counters.pooledTotal === 0) {
                for (var i = 0; i < 40; ++i) { v.contentY += 20; check(v, "unpooled step " + i) }
                wait(50)
                verify(counters.destroyed > 0, "delegates scrolled away were neither pooled nor destroyed")
                skip("this Qt's GridView does not pool delegates")
            }
        }

        function views_data() {
            return [ { tag: "ListView", c: listC }, { tag: "GridView", c: gridC }, { tag: "TableView", c: tableC } ]
        }

        function test_scroll_data() { return views_data() }
        function test_scroll(data) {
            var s = dlt.range(10000)
            var v = make(data.c, s.model)
            check(v, "initial")
            for (var i = 1; i <= 60; ++i) { v.contentY = i * 13; check(v, "step " + i) }
            var jumps = [4000, 40000, 20, 12345, 0, 60000, 59000, 300]
            for (var j = 0; j < jumps.length; ++j) {
                v.contentY = jumps[j]; check(v, "jump to " + jumps[j])
                for (var k = 0; k < 5; ++k) { v.contentY += 20; check(v, "after jump " + jumps[j] + " step " + k) }
            }
            // a shorter view pools without reusing, so some delegates certainly sit in the pool
            v.height = 60; v.contentY += 200; check(v, "shrunk")
            skipUnlessPooling(v, data)
            verify(counters.pooledTotal > 0, "nothing was pooled")
            verify(counters.pooled > 0, "the pool is empty")
            verify(dlt.leases < counters.live)
            verify(counters.reusedOtherKey > 0, "no delegate was reused for another item")
            v.height = 200; check(v, "grown")

            v.destroy(); views = []
            wait(0); dlt.pump()
            compare(counters.live, 0)
            compare(dlt.leases, 0)
            compare(dlt.rowLeases, 0)
            compare(dlt.liveRows, 0)
        }

        // Deltas leave pooled rows alone; destroying the model with delegates in the pool releases everything.
        function test_deltasAndModelDestructionWithAPool_data() { return views_data() }
        function test_deltasAndModelDestructionWithAPool(data) {
            var s = dlt.range(1000)
            var v = make(data.c, s.model)
            v.contentY = 400; check(v, "scrolled")
            v.height = 60; v.contentY = 800; check(v, "shrunk")
            skipUnlessPooling(v, data)
            verify(counters.pooled > 0)
            s.insert(0, [5000, 5001]); check(v, "insert")
            s.remove(0, 4); check(v, "remove")
            s.move(0, 500); check(v, "move")
            v.height = 200; check(v, "grown")
            v.height = 60; v.contentY += 200; check(v, "shrunk again")
            verify(counters.pooled > 0)
            s.destroyModel()
            compare(dlt.leases, 0)
            compare(dlt.rowLeases, 0)
        }
    }
}
