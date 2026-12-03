# deltalist demo app for Qt: the demo lists of libdeltalist_demo (:demo-native) in QML. Not a Gradle module.
#
#   ./gradlew :demo-native:linkDeltalist_demoDebugSharedMacosArm64
#   cmake -S demo-qt -B build/demo-qt -DCMAKE_PREFIX_PATH=/opt/homebrew \
#     -DDELTALIST_DEMO_LIBRARY=$PWD/demo-native/build/bin/macosArm64/deltalist_demoDebugShared/libdeltalist_demo.dylib
#   cmake --build build/demo-qt && ./build/demo-qt/demo-qt
cmake_minimum_required(VERSION 3.21)
project(demo-qt LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

set(DELTALIST_DEMO_LIBRARY "" CACHE FILEPATH "libdeltalist_demo shared library built by :demo-native")
if(NOT EXISTS "${DELTALIST_DEMO_LIBRARY}")
    message(FATAL_ERROR "demo-qt: set DELTALIST_DEMO_LIBRARY to libdeltalist_demo (.dylib/.so) built by "
        ":demo-native. Current value: '${DELTALIST_DEMO_LIBRARY}'")
endif()
get_filename_component(DELTALIST_DEMO_LIBRARY "${DELTALIST_DEMO_LIBRARY}" ABSOLUTE)
get_filename_component(_demo_library_dir "${DELTALIST_DEMO_LIBRARY}" DIRECTORY)

find_package(Qt6 6.8 REQUIRED COMPONENTS Core Gui Qml Quick QuickControls2)
qt_standard_project_setup(REQUIRES 6.8)

add_subdirectory(../deltalist-qt "${CMAKE_CURRENT_BINARY_DIR}/deltalist-qt")

add_library(deltalist_demo SHARED IMPORTED)
set_target_properties(deltalist_demo PROPERTIES
    IMPORTED_LOCATION "${DELTALIST_DEMO_LIBRARY}"
    # The Kotlin/Native .so has no SONAME: link by name so the rpath is used.
    IMPORTED_NO_SONAME TRUE
    INTERFACE_INCLUDE_DIRECTORIES "${CMAKE_CURRENT_SOURCE_DIR}/../demo-native/include")

qt_add_executable(demo-qt
    main.cpp
    DemoObjects.h
    SelfTest.h
    SelfTest.cpp)
qt_add_qml_module(demo-qt
    URI DeltaListDemo
    VERSION 1.0
    RESOURCE_PREFIX /qt/qml
    QML_FILES
        qml/Main.qml
        qml/FlatScreen.qml
        qml/PaginatedScreen.qml
        qml/SectionedScreen.qml
        qml/EmptyRowScreen.qml
        qml/ItemRowDelegate.qml
        qml/EmptyRowDelegate.qml
        qml/EmptySectionDelegate.qml
        qml/PlaceholderDelegate.qml)
target_include_directories(demo-qt PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}")
target_link_libraries(demo-qt PRIVATE Qt6::Core Qt6::Gui Qt6::Qml Qt6::Quick Qt6::QuickControls2
    deltalist::qt deltalist_demo)
set_target_properties(demo-qt PROPERTIES BUILD_RPATH "${_demo_library_dir}")
