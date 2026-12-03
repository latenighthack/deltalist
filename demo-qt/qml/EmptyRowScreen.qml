import QtQuick
import QtQuick.Controls
import QtQuick.Layouts
import Qt.labs.qmlmodels

// The same items as the flat screen, with `ifEmpty` substituting a row while there are none.
ColumnLayout {
    id: screen
    required property var model
    required property var actions

    RowLayout {
        Layout.margins: 8
        spacing: 8
        Button { text: "Add"; onClicked: screen.actions.flatAdd() }
        Button { text: "Clear"; onClicked: screen.actions.flatClear() }
    }
    ListView {
        Layout.fillWidth: true
        Layout.fillHeight: true
        clip: true
        model: screen.model
        delegate: DelegateChooser {
            role: "kind"
            DelegateChoice { roleValue: 0; ItemRowDelegate {} }
            DelegateChoice { roleValue: 1; EmptyRowDelegate {} }
        }
    }
}
