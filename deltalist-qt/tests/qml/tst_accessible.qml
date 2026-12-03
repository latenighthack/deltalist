import QtQuick
import QtTest
import DeltaList

// DeltaListRow gives its delegate Accessible.role ListItem when the delegate did not set one, and keeps a role that was set.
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
                DeltaListRow { model: del.ListView.view ? del.ListView.view.model : null; index: del.index }
            }
        }
    }
    Component {
        id: buttonViewC
        ListView {
            id: view
            width: 200
            height: 120
            delegate: Item {
                id: del
                required property int index
                width: 200
                height: 20
                Accessible.role: Accessible.Button
                DeltaListRow { model: del.ListView.view ? del.ListView.view.model : null; index: del.index }
            }
        }
    }

    TestCase {
        id: tc
        name: "Accessible"
        when: windowShown
        property var views: []

        function cleanup() {
            for (var i = 0; i < views.length; ++i) views[i].destroy()
            views = []
            wait(0); dlt.pump(); dlt.destroyAll()
        }

        function test_defaultRoleIsListItem() {
            var s = dlt.flat([0, 1, 2])
            var v = viewC.createObject(root, { model: s.model })
            views.push(v)
            v.forceLayout(); dlt.pump()
            for (var i = 0; i < 3; ++i)
                compare(v.itemAtIndex(i).Accessible.role, Accessible.ListItem)
        }

        function test_explicitRoleIsKept() {
            var s = dlt.flat([0, 1, 2])
            var v = buttonViewC.createObject(root, { model: s.model })
            views.push(v)
            v.forceLayout(); dlt.pump()
            for (var i = 0; i < 3; ++i)
                compare(v.itemAtIndex(i).Accessible.role, Accessible.Button)
        }
    }
}
