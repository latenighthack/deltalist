import QtQuick
import QtQuick.Controls
import QtQuick.Layouts

ApplicationWindow {
    id: window
    required property var flatModel
    required property var paginatedModel
    required property var emptyRowModel
    required property var sectionedModel
    required property var actions
    property alias screen: tabs.currentIndex

    width: 560
    height: 720
    visible: true
    title: "deltalist demo"

    function scrollPaginatedTo(row) { paginated.scrollTo(row) }

    header: TabBar {
        id: tabs
        TabButton { text: "Flat" }
        TabButton { text: "Paginated" }
        TabButton { text: "Sectioned" }
        TabButton { text: "Empty row" }
    }

    StackLayout {
        anchors.fill: parent
        currentIndex: tabs.currentIndex

        FlatScreen { model: window.flatModel; actions: window.actions }
        PaginatedScreen { id: paginated; model: window.paginatedModel; actions: window.actions }
        SectionedScreen { model: window.sectionedModel; actions: window.actions }
        EmptyRowScreen { model: window.emptyRowModel; actions: window.actions }
    }
}
