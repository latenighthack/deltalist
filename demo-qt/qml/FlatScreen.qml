import QtQuick
import QtQuick.Controls
import QtQuick.Layouts
import Qt.labs.qmlmodels

ColumnLayout {
    id: screen
    required property var model
    required property var actions

    Flow {
        Layout.fillWidth: true
        Layout.margins: 8
        spacing: 8
        Button { text: "Add"; onClicked: screen.actions.flatAdd() }
        Button { text: "Insert before first"; enabled: list.count > 0; onClicked: screen.actions.flatInsertBefore(0) }
        Button { text: "Insert after first"; enabled: list.count > 0; onClicked: screen.actions.flatInsertAfter(0) }
        Button { text: "Remove first"; enabled: list.count > 0; onClicked: screen.actions.flatRemove(0) }
        Button { text: "Batch add"; onClicked: screen.actions.flatBatchAdd() }
        Button { text: "Clear"; onClicked: screen.actions.flatClear() }
    }
    ListView {
        id: list
        Layout.fillWidth: true
        Layout.fillHeight: true
        clip: true
        model: screen.model
        delegate: DelegateChooser {
            role: "kind"
            DelegateChoice { roleValue: 0; ItemRowDelegate {} }
        }
    }
}
