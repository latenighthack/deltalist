# Unit tests of the adapter against an in-memory fake of the dl_ ABI (fake_abi.cpp). They need Qt only: no Kotlin
# library, no demo header. Label: unit (ctest -L unit).

# Deliberately does not link deltalist::qt: it must come after deltalist_qt on the link line, which resolves its dl_
# symbols from it. Link it only into the unit tests.
add_library(deltalist_fake_abi STATIC fake_abi.cpp fake_abi.h)
target_include_directories(deltalist_fake_abi PUBLIC "${CMAKE_CURRENT_SOURCE_DIR}" "${DELTALIST_INCLUDE_DIR}")
target_compile_features(deltalist_fake_abi PUBLIC cxx_std_20)
set_target_properties(deltalist_fake_abi PROPERTIES AUTOMOC OFF)

function(deltalist_add_unit_test name)
    add_executable(${name} ${name}.cpp)
    target_link_libraries(${name} PRIVATE deltalist::qt deltalist_fake_abi Qt6::Test Qt6::Gui)
    add_test(NAME ${name} COMMAND ${name})
    set_tests_properties(${name} PROPERTIES LABELS unit ENVIRONMENT "${DELTALIST_TEST_ENV}" TIMEOUT 120)
endfunction()

deltalist_add_unit_test(tst_unit_listmodel)
deltalist_add_unit_test(tst_unit_row)
deltalist_add_unit_test(tst_unit_sectioned)
deltalist_add_unit_test(tst_unit_runtime)  # its own executable: it creates and destroys the application itself

# The gate in Runtime relies on Qt's undocumented teardown order. tst_unit_runtime checks that order directly
# (qtTearsDownInTheOrderTheGateReliesOn); this entry also runs the shutdown stress case for 20 s, labelled unit so CI
# runs it on Linux and macOS. Without the gate it crashed 6 of 6 runs on macOS (Qt 6.12) but only about 1 in 4 on
# Linux (Qt 6.8), where an application cycle is about 100 times slower. It runs for a fixed time, not a cycle count,
# for that reason.
add_test(NAME tst_unit_runtime_shutdown_stress COMMAND tst_unit_runtime survivesPostsWhileTheApplicationIsDestroyed)
set_tests_properties(tst_unit_runtime_shutdown_stress PROPERTIES LABELS unit
    ENVIRONMENT "${DELTALIST_TEST_ENV};DELTALIST_SHUTDOWN_SECONDS=20" TIMEOUT 120)

target_compile_definitions(tst_unit_row PRIVATE
    UNIT_QML_DIR="${CMAKE_CURRENT_SOURCE_DIR}/qml"
    DELTALIST_QML_IMPORT_DIR="${CMAKE_CURRENT_BINARY_DIR}/../..")
