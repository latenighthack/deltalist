import QtQuick
import QtQuick.Controls

// An unloaded slot (kind -1). The screen requests it with model.requestVisible.
Item {
    required property int index

    objectName: "placeholderRow"
    width: ListView.view ? ListView.view.width : 0
    height: 40
    Accessible.role: Accessible.ListItem
    Accessible.name: "Loading, " + (index + 1) + " of " + (ListView.view ? ListView.view.count : 0)

    Label {
        anchors.verticalCenter: parent.verticalCenter
        x: 16
        text: "Loading…"
        opacity: 0.5
    }
}
