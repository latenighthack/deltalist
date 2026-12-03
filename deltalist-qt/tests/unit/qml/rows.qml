import QtQuick
import DeltaList

// `fm` is the model and `reuse` the ListView's reuseItems, both context properties.
Item {
    ListView {
        objectName: "list"
        anchors.fill: parent
        model: fm
        reuseItems: reuse
        cacheBuffer: 0
        delegate: Item {
            id: delegate
            required property int index
            objectName: "delegate"
            width: 100
            height: 20
            DeltaListRow { model: fm; index: delegate.index }
        }
    }
    // Delegates with their own role must keep it. The index is out of range, so these rows lease nothing.
    Item {
        objectName: "buttonDelegate"
        Accessible.role: Accessible.Button
        DeltaListRow { model: fm; index: -1 }
    }
}
