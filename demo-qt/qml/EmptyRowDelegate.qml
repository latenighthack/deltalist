import QtQuick
import QtQuick.Controls

// The row `ifEmpty` puts in an empty list (kind 1).
Item {
    required property int index

    objectName: "emptyRow"
    width: ListView.view ? ListView.view.width : 0
    height: 120
    Accessible.role: Accessible.ListItem
    Accessible.name: label.text

    Label {
        id: label
        anchors.centerIn: parent
        text: "No items — tap Add"
        opacity: 0.6
    }
}
