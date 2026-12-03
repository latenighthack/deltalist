# deltalist-qt: Qt 6 list adapter for the deltalist C ABI (deltalist.h).
#
# This is C++20 source plus QML, not a binary: Qt's C++ ABI depends on the compiler and the Qt build, so the app
# compiles the adapter itself. Ship it as deltalist-qt-<version>-sources.zip and unpack it next to the app's sources.
#
# Consuming it from an app:
#
#   set(DELTALIST_INCLUDE_DIR "${CMAKE_SOURCE_DIR}/third_party/deltalist-native/include")  # dir containing deltalist.h
#   add_subdirectory(deltalist-qt)
#   target_link_libraries(myapp PRIVATE deltalist::qt)
#
# - deltalist.h comes from the deltalist-native `headers` zip (include/deltalist.h); it is not copied here.
# - The adapter does not link the Kotlin library. The app links its own Kotlin/Native shared library that exports
#   the dl_ symbols; they stay unresolved in this static library and resolve when the app links.
# - The library is a static Qt QML module (URI DeltaList, version 1.0). Linking deltalist::qt also links the QML
#   plugin target deltalist_qtplugin, and Qt's static-plugin machinery imports it automatically for the app target
#   when the app uses qt_add_qml_module or qt_add_executable + qt_import_qml_plugins. If the app imports the module by
#   hand (plain add_executable), add to one of its .cpp files:
#       #include <QtQml/QQmlExtensionPlugin>
#       Q_IMPORT_QML_PLUGIN(DeltaListPlugin)
#   and put the QML import path of the build directory on the engine (QML2_IMPORT_PATH, or engine.addImportPath()).
#   Then `import DeltaList` works in QML.
#
# Requires Qt 6.8 (Core, Qml, Quick), CMake 3.21+, GCC 12+ / Clang 15+ / Apple Clang.

cmake_minimum_required(VERSION 3.21)

if(CMAKE_SOURCE_DIR STREQUAL CMAKE_CURRENT_SOURCE_DIR)
    set(DELTALIST_QT_STANDALONE ON)
    project(deltalist-qt LANGUAGES CXX)
else()
    set(DELTALIST_QT_STANDALONE OFF)
endif()

option(DELTALIST_QT_BUILD_TESTS "Build the deltalist-qt tests" OFF)
set(DELTALIST_INCLUDE_DIR "" CACHE PATH "Directory containing deltalist.h (include/ of the deltalist-native headers zip)")

if(NOT DELTALIST_INCLUDE_DIR)
    set(_dl_repo_dir "${CMAKE_CURRENT_LIST_DIR}/../deltalist-native/src/nativeInterop/cinterop")
    if(EXISTS "${_dl_repo_dir}/deltalist.h")
        get_filename_component(_dl_repo_dir "${_dl_repo_dir}" ABSOLUTE)
        set(DELTALIST_INCLUDE_DIR "${_dl_repo_dir}" CACHE PATH "" FORCE)
    endif()
endif()
if(NOT EXISTS "${DELTALIST_INCLUDE_DIR}/deltalist.h")
    message(FATAL_ERROR
        "deltalist-qt: deltalist.h not found. Set DELTALIST_INCLUDE_DIR to the directory containing deltalist.h "
        "(include/ of the deltalist-native-<version>-headers.zip). Current value: '${DELTALIST_INCLUDE_DIR}'")
endif()

find_package(Qt6 6.8 REQUIRED COMPONENTS Core Qml Quick)
if(DELTALIST_QT_STANDALONE)
    qt_standard_project_setup(REQUIRES 6.8)
endif()

qt_add_library(deltalist_qt STATIC)
qt_add_qml_module(deltalist_qt
    URI DeltaList
    VERSION 1.0
    OUTPUT_DIRECTORY "${CMAKE_CURRENT_BINARY_DIR}/DeltaList"
    SOURCES
        src/LeasingListModel.cpp
        src/DeltaListModel.cpp
        src/DeltaListRow.cpp
        src/ViewModelListModel.cpp
        src/SectionedDeltaListModel.cpp
        src/Runtime.cpp
        include/deltalist/qt/LeasingListModel.h
        include/deltalist/qt/DeltaListModel.h
        include/deltalist/qt/DeltaListRow.h
        include/deltalist/qt/ViewModelListModel.h
        include/deltalist/qt/SectionedDeltaListModel.h
        include/deltalist/qt/Runtime.h
    # QML files go here (QML_FILES qml/Foo.qml); none yet.
)
add_library(deltalist::qt ALIAS deltalist_qt)

target_compile_features(deltalist_qt PUBLIC cxx_std_20)
set_target_properties(deltalist_qt PROPERTIES CXX_EXTENSIONS OFF POSITION_INDEPENDENT_CODE ON)
target_include_directories(deltalist_qt
    PUBLIC
        "$<BUILD_INTERFACE:${CMAKE_CURRENT_LIST_DIR}/include>"
        "$<BUILD_INTERFACE:${DELTALIST_INCLUDE_DIR}>"
    PRIVATE
        # The generated qmltyperegistrations.cpp includes the headers by bare file name.
        "${CMAKE_CURRENT_LIST_DIR}/include/deltalist/qt")
target_link_libraries(deltalist_qt PUBLIC Qt6::Core Qt6::Qml Qt6::Quick)

# Consumers get the QML plugin (static) through the same alias.
if(TARGET deltalist_qtplugin)
    add_library(deltalist::qtplugin ALIAS deltalist_qtplugin)
    target_link_libraries(deltalist_qt INTERFACE deltalist_qtplugin)
endif()

if(DELTALIST_QT_BUILD_TESTS AND EXISTS "${CMAKE_CURRENT_LIST_DIR}/tests/CMakeLists.txt")
    enable_testing()
    add_subdirectory(tests)
endif()
