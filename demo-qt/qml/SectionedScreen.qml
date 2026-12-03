import QtQuick
import QtQuick.Controls
import QtQuick.Layouts
import Qt.labs.qmlmodels
import DeltaList

ColumnLayout {
    id: screen
    required property var model
    required property var actions
    readonly property int sections: model.sectionCount

    Flow {
        Layout.fillWidth: true
        Layout.margins: 8
        spacing: 8
        Button { text: "Add section"; onClicked: screen.actions.addSection() }
        Button { text: "Add item"; enabled: screen.sections > 0; onClicked: screen.actions.addItem(0) }
        Button { text: "Remove item"; enabled: screen.sections > 0; onClicked: screen.actions.removeItem(0, 0) }
        Button { text: "Remove section"; enabled: screen.sections > 0; onClicked: screen.actions.removeSection(0) }
        Button {
            text: "Move section"
            enabled: screen.sections > 1
            onClicked: screen.actions.moveSection(0, screen.sections - 1)
        }
        Button { text: "Clear"; onClicked: screen.actions.clearSections() }
    }
    ListView {
        id: list
        Layout.fillWidth: true
        Layout.fillHeight: true
        clip: true
        model: screen.model
        delegate: DelegateChooser {
            role: "kind"
            DelegateChoice {
                roleValue: SectionedDeltaListModel.EmptySectionKind
                EmptySectionDelegate {}
            }
            DelegateChoice {
                roleValue: 0
                ItemRowDelegate {
                    required property int sectionIndex
                    // Page the section in when its last loaded row appears.
                    Component.onCompleted: {
                        const m = screen.model
                        if (m.itemOfRow(index) === m.itemCount(sectionIndex) - 1)
                            m.requestMore(sectionIndex)
                    }
                }
            }
        }

        section.property: "section"
        section.criteria: ViewSection.FullString
        section.labelPositioning: ViewSection.InlineLabels | ViewSection.CurrentLabelAtStart
        section.delegate: Rectangle {
            id: headerItem
            required property string section
            // headerForSection is a call, not a property: reading sectionCount re-runs it on headersChanged.
            readonly property var header: screen.model && screen.model.sectionCount >= 0 ? screen.model.headerForSection(section) : null

            objectName: "sectionHeader"
            width: list.width
            height: 32
            color: palette.mid
            Accessible.role: Accessible.Heading
            Accessible.name: label.text

            Label {
                id: label
                anchors.verticalCenter: parent.verticalCenter
                x: 8
                font.bold: true
                text: headerItem.header && headerItem.header.title ? headerItem.header.title
                    : "Section " + headerItem.section
            }
        }
    }
}
