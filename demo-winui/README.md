# demo-winui

A WinUI 3 desktop demo for the deltalist WinUI adapter (`deltalist-winui/`). It shows the same lists as the other demos:

| Page | What it shows |
| --- | --- |
| Flat | A `ListView` over `ListViewModel.items` with Add, Add 5, Remove first/last, Insert before/after and Clear buttons. A toggle shows the same collection in an `ItemsRepeater` inside a `ScrollViewer`. |
| Paginated | `PaginatedListViewModel.paginatedNumbers`: 2000 estimated rows, a placeholder row for unloaded slots, pages requested as rows are realized. Buttons toggle "hide multiples of" 2, 3 and 5. |
| Sectioned | `SectionedListViewModel.sections` in a grouped `ListView` (`CollectionViewSource IsSourceGrouped="True"`), sticky headers bound to `Header.Key` / `Header.Value`. Buttons: add/remove section, add/remove item, move section, clear. |
| Empty row | `ListViewModel.itemsWithEmptyState` (`lazyMap`, then `ifEmpty`): row kind 1 shows while the list is empty. Add and Clear buttons. |

Targets: .NET 8, `net8.0-windows10.0.19041.0`, Windows App SDK 1.6, unpackaged (`WindowsPackageType=None`),
self-contained Windows App SDK, x64. It references `Latenighthack.DeltaList.Core` and `Latenighthack.DeltaList.WinUI` by
project, and is in `deltalist-winui/DeltaList.sln`.

## Layout

- `DemoNative.cs` is the only file that calls into the demo's Kotlin/Native library (`deltalist_demo.h`: the `demo_*`
  lists and actions). The demo uses one shared session, so the Flat and Empty row pages show the same items.
- `DemoModels.cs` has the row objects and the `ViewModelCollection<TRow>` / `SectionedDeltaCollection` subclasses that
  build them from a leased item, as basekit's generated code would, plus a model wrapper per page.
- `App.xaml` holds the shared templates and `DeltaSlotTemplateSelector`s; each page disposes its model on `Unloaded`.

## Build and run (Windows)

Requires Windows 10 1809+, the .NET 8 SDK, Visual Studio 2022 (or the Build Tools) with the Windows App SDK workload,
and a JDK for Gradle.

1. Link the Kotlin/Native shared library (mingwX64, from the repository root):

   ```
   .\gradlew.bat :demo-native:linkDeltalist_demoDebugSharedMingwX64
   ```

   It writes `demo-native\build\bin\mingwX64\deltalist_demoDebugShared\deltalist_demo.dll`.

2. Build and run the app:

   ```
   dotnet build demo-winui\DemoWinUI.csproj -c Debug -p:Platform=x64
   dotnet run --project demo-winui\DemoWinUI.csproj -p:Platform=x64
   ```

`DemoNativeLibraryPath` defaults to the path above; override it with `-p:DemoNativeLibraryPath=C:\path\to\deltalist_demo.dll`
(for example a release link). The file is copied beside the executable under the name in `DemoNativeLibraryName`, and
`DeltaListNativeLibrary` (same name) is surfaced to the runtime by Core's `build/` targets, so
`DeltaListWinUI.Initialize(DispatcherQueue.GetForCurrentThread())` in `App.OnLaunched` finds it. Without the library the
build warns and the app fails at startup.

## CI check

The `windows` job in `.github/workflows/dotnet.yml` builds this app with the solution, then runs
`.github/scripts/check-demo-winui.ps1`: it launches the exe, waits for the main window, presses the Flat page's Add
button (`AutomationId` `FlatAddButton`) through UI Automation, checks that the `FlatList` ListView shows a list item,
saves a screenshot (artifact `demo-winui-screenshot`), closes the window and fails unless the process exits with code 0.
It also fails if the process exits early or the window never appears. Keep those `AutomationId`s when editing the Flat page.

## XamlControlsResources

`App.xaml` loads `XamlControlsResources` for the Fluent control styles. In an unpackaged, self-contained app the
application XAML file has to be called `App.xaml`: under another name (CI saw this with `UnitTestApp.xaml`) the theme
resources fail to resolve (`XamlParseException` 0x802B000A). See `deltalist-winui/README.md`.

The XAML compiler runs on Windows only; this project does not build on macOS or Linux.

## Known gap: item titles

`deltalist_demo.h` has no item readback yet (`demo_item_title` / `demo_header_title` wait on a public deltalist-native
API that reads a lease's item). A host can read keys and kinds only, so rows show their `DeltaSlot.Key` (sections show
`Header.Key`). The title code path is the single `TODO(demo_item_title)` method `DemoNative.TitleOf`, which returns
null until the exports exist; `ItemRow.Title` / `HeaderRow.Title` are already bound in the templates.
