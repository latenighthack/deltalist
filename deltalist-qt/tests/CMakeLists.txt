# deltalist-qt tests, in two sets:
#  - unit (label `unit`, unit/): Qt Test suites against an in-memory fake of the dl_ ABI. No Kotlin library needed:
#      cmake -S deltalist-qt -B build -DDELTALIST_QT_BUILD_TESTS=ON && cmake --build build && ctest --test-dir build -L unit
#  - native (label `native`): Qt Test (C++) suites and a Qt Quick Test (QML) suite against libdeltalist_demo (the
#    Kotlin/Native shared library built by :demo-native, which exports every dl_ function plus demo_/dltest_ ones).
#    Built only when DELTALIST_DEMO_LIBRARY is set (a path that does not exist is an error):
#      cmake -S deltalist-qt -B build -DDELTALIST_QT_BUILD_TESTS=ON -DDELTALIST_DEMO_LIBRARY=<path to libdeltalist_demo.dylib|.so>
#      cmake --build build && ctest --test-dir build --output-on-failure
#
# tests/run-tests.sh builds the library with Gradle and runs both sets on the host.

find_package(Qt6 6.8 REQUIRED COMPONENTS Test Gui)

set(CMAKE_AUTOMOC ON)
# Offscreen platform, software scene graph: no display or GPU needed.
set(DELTALIST_TEST_ENV "QT_QPA_PLATFORM=offscreen" "QT_QUICK_BACKEND=software" "QT_LOGGING_RULES=qt.qml.typeresolution.cycle=false")

set(DELTALIST_DEMO_LIBRARY "" CACHE FILEPATH "libdeltalist_demo.dylib / libdeltalist_demo.so built by ./gradlew :demo-native:linkDeltalist_demoDebugShared<Target>")

add_subdirectory(unit)

if(NOT DELTALIST_DEMO_LIBRARY)
    message(STATUS "deltalist-qt tests: DELTALIST_DEMO_LIBRARY not set; building the unit tests only")
    return()
endif()

find_package(Qt6 6.8 REQUIRED COMPONENTS QuickTest)

set(DELTALIST_DEMO_INCLUDE_DIR "" CACHE PATH "Directory containing deltalist_demo.h")
if(NOT DELTALIST_DEMO_INCLUDE_DIR)
    set(_dl_demo_inc "${CMAKE_CURRENT_LIST_DIR}/../../demo-native/include")
    if(EXISTS "${_dl_demo_inc}/deltalist_demo.h")
        get_filename_component(_dl_demo_inc "${_dl_demo_inc}" ABSOLUTE)
        set(DELTALIST_DEMO_INCLUDE_DIR "${_dl_demo_inc}" CACHE PATH "" FORCE)
    endif()
endif()
if(NOT EXISTS "${DELTALIST_DEMO_INCLUDE_DIR}/deltalist_demo.h")
    message(FATAL_ERROR "deltalist-qt tests: deltalist_demo.h not found. Set DELTALIST_DEMO_INCLUDE_DIR. Current value: '${DELTALIST_DEMO_INCLUDE_DIR}'")
endif()
if(NOT EXISTS "${DELTALIST_DEMO_LIBRARY}")
    message(FATAL_ERROR "deltalist-qt tests: set DELTALIST_DEMO_LIBRARY to libdeltalist_demo.dylib/.so "
        "(./gradlew :demo-native:linkDeltalist_demoDebugSharedMacosArm64 | ...LinuxX64). Current value: '${DELTALIST_DEMO_LIBRARY}'")
endif()

add_library(deltalist_demo SHARED IMPORTED)
set_target_properties(deltalist_demo PROPERTIES
    IMPORTED_LOCATION "${DELTALIST_DEMO_LIBRARY}"
    INTERFACE_INCLUDE_DIRECTORIES "${DELTALIST_DEMO_INCLUDE_DIR}")
if(NOT APPLE)
    set_target_properties(deltalist_demo PROPERTIES IMPORTED_NO_SONAME TRUE)
endif()
get_filename_component(_dl_demo_dir "${DELTALIST_DEMO_LIBRARY}" DIRECTORY)

set(CMAKE_BUILD_RPATH "${_dl_demo_dir}")

add_library(deltalist_test_support STATIC support/DlTestSupport.cpp support/DlTestSupport.h)
target_include_directories(deltalist_test_support PUBLIC support)
target_link_libraries(deltalist_test_support PUBLIC deltalist::qt deltalist_demo Qt6::Test Qt6::Gui)
target_compile_features(deltalist_test_support PUBLIC cxx_std_20)

function(deltalist_add_qt_test name)
    add_executable(${name} ${name}.cpp)
    target_link_libraries(${name} PRIVATE deltalist_test_support)
    add_test(NAME ${name} COMMAND ${name})
    set_tests_properties(${name} PROPERTIES LABELS native ENVIRONMENT "${DELTALIST_TEST_ENV}" TIMEOUT 1500)
endfunction()

deltalist_add_qt_test(tst_deltalistmodel)
deltalist_add_qt_test(tst_sectionedmodel)
deltalist_add_qt_test(tst_lifecycle)

add_executable(tst_qml tst_qml.cpp)
target_link_libraries(tst_qml PRIVATE deltalist_test_support Qt6::QuickTest)
target_compile_definitions(tst_qml PRIVATE
    QUICK_TEST_SOURCE_DIR="${CMAKE_CURRENT_SOURCE_DIR}/qml"
    DELTALIST_QML_IMPORT_DIR="${CMAKE_CURRENT_BINARY_DIR}/..")
file(GLOB _dl_qml_tests CONFIGURE_DEPENDS "${CMAKE_CURRENT_SOURCE_DIR}/qml/tst_*.qml")
set_property(TARGET tst_qml APPEND PROPERTY LINK_DEPENDS ${_dl_qml_tests})
add_test(NAME tst_qml COMMAND tst_qml)
set_tests_properties(tst_qml PROPERTIES LABELS native ENVIRONMENT "${DELTALIST_TEST_ENV}" TIMEOUT 1500)
