# Changelog

## 0.5.0

Desktop support: Linux and Windows targets, a C ABI for lists, and list adapters for Qt and WinUI. The existing
Kotlin, Android, Apple and React APIs are unchanged.

### Desktop targets

- `deltalist-core` publishes `linuxX64`, `linuxArm64` and `mingwX64` klibs, alongside the existing JVM, Android, JS
  and Apple targets. `commonMain` needed no changes, and `commonTest` runs on all three.

### `deltalist-native`: the `dl_` C ABI

- New module `com.latenighthack.deltalist:deltalist-native` for `macosArm64`, `linuxX64`, `linuxArm64` and
  `mingwX64`.
  - It exports one C ABI, declared in `deltalist.h`, from the app's single Kotlin/Native shared library.
  - The header is published as the `headers` classifier zip (`include/deltalist.h`). PUBLISHING.md shows how to
    fetch it.
- Runtime:
  - `dl_runtime_init(post, NULL)` and `DesktopDispatchers.Main` run deltalist on the host's UI thread.
  - Debug builds abort with the function name when a `dl_` function is called off that thread.
  - Handles are released once; a second release is a no-op.
  - Values cross as `dl_value` and errors as `dl_error`, and no Kotlin exception crosses the boundary.
- Flat lists:
  - `DeltaList.forDesktop(kind, key)` and `toHandle()` hand a list to the host.
  - `dl_list_collect` delivers each delta as `begin`, a reload or the mutations in running coordinates, then `end`.
  - Between those callbacks the host can read count, slot, kind and key.
  - Leases (`dl_view_acquire`, `dl_lease_item`, `dl_lease_release`), soft slots (`dl_view_request`) and
    `dl_view_visible_range` work like the other adapters.
- Sectioned lists:
  - `SectionedDeltaList.forDesktop(kind, headerKind)` with `dl_sectioned_collect`, section and item callbacks, keys
    from `SectionedStableIds`, and header and item leases.
  - Each section shows its contiguous loaded prefix; hosts call `dl_sview_request_item` to load the next page.
- Key reads write to an out parameter: `dl_view_key(view, i, &out)`, `dl_sview_section_key` and `dl_sview_item_key`.
- `itemOrNull<T>()` reads the Kotlin item behind a `dl_handle*` in an app's own exported functions. It returns null
  for a released handle or one of another type.

### Qt adapter: `deltalist-qt`

- New `com.latenighthack.deltalist:deltalist-qt`, a C++20 and QML source archive (the `sources` classifier zip). Apps
  compile it with their own Qt 6 toolchain as the CMake target `deltalist::qt`.
- It provides `DeltaListModel`, `SectionedDeltaListModel`, `DeltaListRow` leases, `ViewModelListModel` and
  `deltalist::Runtime::initialize()`.
- Shutdown fix: `deltalist::Runtime` posts through an object that is never destroyed. Posts that arrive while the
  application is being torn down are dropped instead of touching a destroyed `QCoreApplication`. CI checks Qt's
  teardown order and runs a 20-second shutdown stress test.

### WinUI adapter: `deltalist-winui`

- `Latenighthack.DeltaList.Core` provides the .NET bindings and collections over the C ABI.
- `Latenighthack.DeltaList.WinUI` provides `DeltaList.Enabled` for `ListView`, `GridView` and `ItemsRepeater`, plus
  `DeltaSlotTemplateSelector` and grouped sections.
- They are built and packed in CI but not published to NuGet in this release.
- App.xaml rule: in an unpackaged, self-contained WinUI 3 app, `<XamlControlsResources/>` only resolves when the
  application XAML file is named `App.xaml`. The class name doesn't matter. See `deltalist-winui/README.md`.

### Build and CI

- CI runs the native suites on macOS, Linux x64, Linux arm64 (built on x64, run on `ubuntu-24.04-arm`) and Windows,
  and also runs the Windows tests under Wine. It checks that every `deltalist.h` function is exported.
- A new .NET workflow tests the WinUI adapter on macOS, Linux and Windows.
- The JS package lock now records the project version again.
