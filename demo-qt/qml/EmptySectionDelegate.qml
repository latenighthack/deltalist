import QtQuick
import QtQuick.Controls

// The row of a section with no items (kind SectionedDeltaListModel.EmptySectionKind). It is no item, so it leases
// nothing; it also keeps the section's header on screen.
Item {
    required property int index

    objectName: "emptySectionRow"
    width: ListView.view ? ListView.view.width : 0
    height: 40
    Accessible.role: Accessible.ListItem
    Accessible.name: label.text

    Label {
        id: label
        anchors.verticalCenter: parent.verticalCenter
        x: 16
        text: "No items"
        opacity: 0.6
    }
}
