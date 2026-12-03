import QtQuick
import QtQuick.Controls
import DeltaList

// A loaded item. DeltaListRow holds the item's lease while this delegate exists.
Item {
    id: row
    required property int index
    property string noun: "Item"
    // Titles are not readable yet (DemoRow.title is empty), so rows show their key; UUIDs are shortened.
    readonly property string text: lease.value && lease.value.title ? lease.value.title
        : lease.loaded ? noun + " " + String(lease.key).slice(0, 8) : ""

    objectName: "itemRow"
    width: ListView.view ? ListView.view.width : 0
    height: 40
    Accessible.name: text + ", " + (lease.index + 1) + " of " + lease.count

    DeltaListRow {
        id: lease
        // Not `ListView.view.model`: that is attached to the delegate's root item only, and null in here.
        model: row.ListView.view ? row.ListView.view.model : null
        index: row.index
    }
    Label {
        anchors.verticalCenter: parent.verticalCenter
        x: 16
        text: row.text
    }
}
