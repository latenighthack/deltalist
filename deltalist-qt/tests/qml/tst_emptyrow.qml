import QtQuick
import QtTest
import DeltaList

// lazyMap -> ifEmpty: the empty row (kind 1) is an ordinary row that appears when the list is cleared and disappears
// when an item is added.
Item {
    id: root
    width: 200
    height: 120

    Component {
        id: viewC
        ListView {
            id: view
            width: 200
            height: 120
            delegate: Item {
                id: del
                required property int index
                width: 200
                height: 20
                property alias lease: lease
                DeltaListRow { id: lease; model: del.ListView.view ? del.ListView.view.model : null; index: del.index }
            }
        }
    }

    TestCase {
        id: tc
        name: "EmptyRow"
        when: windowShown
        property var views: []

        function cleanup() {
            for (var i = 0; i < views.length; ++i) views[i].destroy()
            views = []
            wait(0); dlt.pump(); dlt.destroyAll()
            compare(dlt.rowLeases, 0); compare(dlt.rowLeases, 0)
        }
        function settle(v) { dlt.pump(); v.forceLayout(); wait(0); dlt.pump(); v.forceLayout() }

        function test_emptyRowComesAndGoes() {
            var s = dlt.emptyRow()
            var v = viewC.createObject(root, { model: s.model })
            views.push(v)
            settle(v)
            compare(v.count, 1)
            compare(v.itemAtIndex(0).lease.kind, 1)
            compare(v.itemAtIndex(0).lease.key, "empty-row")
            verify(v.itemAtIndex(0).lease.value !== null)

            s.insert(0, [7, 8])  // items replace the empty row
            settle(v)
            compare(v.count, 2)
            compare(v.itemAtIndex(0).lease.kind, 0)
            compare(v.itemAtIndex(0).lease.key, 7)
            compare(v.itemAtIndex(1).lease.key, 8)
            compare(dlt.rowLeases, 2)

            s.remove(0, 1)  // one item left
            settle(v)
            compare(v.count, 1)
            compare(v.itemAtIndex(0).lease.kind, 0)

            s.remove(0, 1)  // cleared: the empty row appears again
            settle(v)
            compare(v.count, 1)
            compare(v.itemAtIndex(0).lease.kind, 1)
            compare(v.itemAtIndex(0).lease.key, "empty-row")
            compare(dlt.rowLeases, 1)

            s.insert(0, [9])
            settle(v)
            compare(v.count, 1)
            compare(v.itemAtIndex(0).lease.kind, 0)
            compare(dlt.rowLeases, 1)
        }
    }
}
