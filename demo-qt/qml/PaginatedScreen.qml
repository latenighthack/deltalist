import QtQuick
import QtQuick.Controls
import QtQuick.Layouts
import Qt.labs.qmlmodels

ColumnLayout {
    id: screen
    required property var model
    required property var actions

    function scrollTo(row) { list.positionViewAtIndex(row, ListView.Beginning) }

    RowLayout {
        Layout.margins: 8
        spacing: 8
        Label { text: "Hide multiples of" }
        Repeater {
            model: [2, 3, 5]
            CheckBox {
                required property int modelData
                text: modelData
                onToggled: screen.actions.toggleDivisor(modelData)
            }
        }
    }
    ListView {
        id: list
        Layout.fillWidth: true
        Layout.fillHeight: true
        clip: true
        model: screen.model
        delegate: DelegateChooser {
            role: "kind"
            DelegateChoice { roleValue: 0; ItemRowDelegate { noun: "Number" } }
            DelegateChoice { roleValue: -1; PlaceholderDelegate {} }
        }
        ScrollBar.vertical: ScrollBar {}

        // Tell the source which rows are on screen, so it loads them; again after each delta.
        function requestVisibleRows() {
            if (!visible || count === 0 || height <= 0)
                return
            const first = indexAt(0, contentY + 1)
            const last = indexAt(0, contentY + height - 1)
            if (first >= 0)
                model.requestVisible(first, last >= 0 ? last : count - 1)
        }
        onContentYChanged: requestVisibleRows()
        onHeightChanged: requestVisibleRows()
        onVisibleChanged: Qt.callLater(requestVisibleRows)
        Connections {
            target: list.model
            function onDeltaApplied() { Qt.callLater(list.requestVisibleRows) }
        }
    }
}
