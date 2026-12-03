# demo-winui

A WinUI 3 desktop demo for the deltalist WinUI adapter (`deltalist-winui/`). It shows the same lists as the other demos:

| Page | What it shows |
| --- | --- |
| Flat | A `ListView` over `ListViewModel.items` with Add, Remove, Move and Shuffle buttons. A toggle shows the same collection in an `ItemsRepeater` inside a `ScrollViewer`. |
| Paginated | `PaginatedListViewModel.paginatedNumbers`: 2000 estimated rows, 20 per page, a placeholder row for unloaded slots, pages requested as rows are realized. |
| Sectioned | `SectionedListViewModel.sections` in a grouped `ListView` (`CollectionViewSource IsSourceGrouped="True"`), sticky headers bound to `Header.Value`. |
| Empty row | `ListViewModel.itemsWithEmptyState` (`lazyMap`, then `ifEmpty`): row kind 1 shows while the list is empty. Add and Clear buttons. |

Targets: .NET 8, `net8.0-windows10.0.19041.0`, Windows App SDK 1.6, unpackaged (`WindowsPackageType=None`),
self-contained Windows App SDK, x64. It references `Latenighthack.DeltaList.Core` and `Latenighthack.DeltaList.WinUI` by
project, and is in `deltalist-winui/DeltaList.sln`.

## Layout

- `DemoNative.cs` is the only file that calls into the demo's Kotlin/Native library.
- `DemoModels.cs` has the row objects and the `ViewModelCollection<TRow>` / `SectionedDeltaCollection` subclasses that
  build them from a leased item, as basekit's generated code would, plus a model wrapper per page.
- `App.xaml` holds the shared templates and `DeltaSlotTemplateSelector`s; each page disposes its model on `Unloaded`.

## Build and run (Windows)

Requires Windows 10 1809+, the .NET 8 SDK and Visual Studio 2022 (or the Build Tools) with the Windows App SDK workload.

```
dotnet build demo-winui\DemoWinUI.csproj -c Debug -p:Platform=x64 -p:DemoNativeLibraryPath=C:\path\to\deltalist_demo.dll
dotnet run --project demo-winui\DemoWinUI.csproj -p:Platform=x64 -p:DemoNativeLibraryPath=C:\path\to\deltalist_demo.dll
```

`DemoNativeLibraryPath` is the Kotlin/Native shared library (the `mingwX64` build of `demo-native`). It is copied beside
the executable under the name in `DemoNativeLibraryName`, and `DeltaListNativeLibrary` (same name) is surfaced to the
runtime by Core's `build/` targets, so `DeltaListWinUI.Initialize(DispatcherQueue.GetForCurrentThread())` in
`App.OnLaunched` finds it. Without the library the build warns and the app fails at startup.

The XAML compiler runs on Windows only; this project does not build on macOS or Linux.

## Pending demo-native

`demo-native` (one shared library holding deltalist, demo-core and the demo exports, header `deltalist_demo.h`) is built on
another branch. Every export the demo calls is a `TODO(demo-native)` placeholder in `DemoNative.cs`; confirm the names,
signatures and row kinds (item = 0, empty-state row = 1) there. Also pending: the real library file name in
`DemoWinUI.csproj` (`DemoNativeLibraryName`, currently `deltalist_demo.dll`) and the CI value of `DemoNativeLibraryPath`.
