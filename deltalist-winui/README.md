# deltalist-winui

The WinUI 3 (C#) adapter for deltalist. User-facing documentation is in the repository README, under
"Desktop — Qt, WinUI and a C ABI"; this file is for people working on the adapter.

## Layout

- `src/Latenighthack.DeltaList.Core` (net8.0): bindings to the C ABI (`Interop/`), handles, `DeltaCollection`,
  `DeltaSlot`, `ViewModelCollection<TRow>`, `SectionedDeltaCollection`, `DeltaSection`. No UI dependency. Ships `build/`
  and `buildTransitive/` targets that map the `DeltaListNativeLibrary` MSBuild property to a runtime option.
- `src/Latenighthack.DeltaList.WinUI` (net8.0-windows10.0.19041.0): `DeltaList.Enabled`, container bindings,
  `DeltaSlotTemplateSelector`, `DeltaGrouping`, `DeltaListWinUI.Initialize`.
- `tests/Latenighthack.DeltaList.Core.Tests`: runs on any OS against the real native library (the shared
  `demo-native` library): the fake-view unit tests, plus native-backed suites (`Native*Tests`) that drive scripted
  `dltest_*` lists through `DeltaCollection` / `SectionedDeltaCollection` and check events, replay, leases and finalization.
- `tests/Latenighthack.DeltaList.WinUI.Tests`: WinUI unit-test app; Windows only.
- `README.nuget.md`: the package readme packed into both packages.
- `Directory.Build.props`: shared settings, package metadata, and the version (from `VERSION_NAME` in
  `../gradle.properties`).

## Building and testing on macOS or Linux

Core tests load the shared Kotlin/Native test library `libdeltalist_demo` (`:demo-native`, which re-exports every
`dl_` function and adds the scripted `dltest_` lists; the same library the Qt adapter uses), so build it first:

```bash
./gradlew :demo-native:linkDeltalist_demoDebugSharedMacosArm64   # LinuxX64 on Linux, MingwX64 on Windows
cd deltalist-winui
DOTNET_ROLL_FORWARD=Major dotnet test DeltaList.Core.slnf
```

The test project's default library is the macOS arm64 debug build; elsewhere set `DELTALIST_TEST_NATIVE_LIBRARY` to the
absolute path of `libdeltalist_demo.so` / `deltalist_demo.dll` (under `demo-native/build/bin/<target>/deltalist_demoDebugShared/`).
The native-backed tests assert on keys, kinds, lease counts (`dltest_live_leases`) and handle identity only: the shared
library has no item readback yet, and header leases and the lazyMap -> ifEmpty list's leases are not counted.

CI uses .NET 8. `DOTNET_ROLL_FORWARD=Major` lets the net8.0 tests run on a newer local SDK (for example .NET 11).

The WinUI library can be type-checked, but not built or packed, off Windows:

```bash
dotnet build src/Latenighthack.DeltaList.WinUI -p:EnableWindowsTargeting=true -t:"ResolveReferences;CoreCompile"
```

Pack Core anywhere with `dotnet pack src/Latenighthack.DeltaList.Core -c Release -o /tmp/dl-nupkg`.

## CI

`.github/workflows/dotnet.yml` runs three jobs, all on .NET 8 (no roll-forward) and all uploading TRX results:

- `core-macos` (macos-latest, arm64): links the macOS debug shared library with Gradle, then runs
  `dotnet test DeltaList.Core.slnf` in Debug and Release.
- `core-linux` (ubuntu-latest, x64): links the linuxX64 library and runs the Core tests with
  `DELTALIST_TEST_NATIVE_LIBRARY` pointing at the `.so`.
- `windows` (windows-latest, x64): links the mingwX64 `deltalist_demo.dll`, runs the Core tests, builds the full
  `DeltaList.sln` (WinUI library and test app, `Platform=x64`), packs both packages into the `deltalist-winui-nupkg`
  artifact, and runs the unpackaged WinUI test app directly: it is its own test host (MSTest on Microsoft.Testing.Platform, started
  from the WinUI `OnLaunched` off the UI thread), so the tests run on a real XAML UI thread; the exe's exit code fails the job.

After the solution build, the `windows` job also launches `demo-winui` (`.github/scripts/check-demo-winui.ps1`): it waits for
the window, presses the Flat page's Add button through UI Automation (`FlatAddButton`), checks that the `FlatList` ListView
shows a list item, saves a screenshot (artifact `demo-winui-screenshot`), closes the window and checks the exit code is 0.

All three jobs build `:demo-native:linkDeltalist_demoDebugShared<Target>` and point `DELTALIST_TEST_NATIVE_LIBRARY` at
that library (the macOS job uses the project default).

## XamlControlsResources in unpackaged, self-contained apps

An unpackaged (`WindowsPackageType=None`), self-contained (`WindowsAppSDKSelfContained=true`) WinUI 3 app must keep its
application XAML in a file named `App.xaml`. The class can be called anything, but with the file renamed (the test app's
was `UnitTestApp.xaml`) `<XamlControlsResources/>` in `Application.Resources` stops working: the first control that is
created fails with `XamlParseException` 0x802B000A ("The text associated with this error code could not be found"), or
"Cannot find a resource with the given key: AcrylicBackgroundFillColorDefaultBrush" when the dictionary is merged from
code. CI bisected it on a minimal app (same csproj, same PRI contents, same Program.cs): renaming only the file, with
any class name, reproduces the failure and renaming it back fixes it. The generated PRI is the same either way (it
contains `Microsoft.UI.Xaml/Themes/themeresources.xbf`), so this is not a packaging problem; it is the XAML framework
resolving the application dictionary by the `App.xaml` name. Fix: name the file `App.xaml` (and `App.xaml.cs`), as the
WinUI templates do. This affects only the app, not the `Latenighthack.DeltaList.WinUI` library or its NuGet package.
basekit's unpackaged apps should keep `App.xaml`.

## Needs Windows

Building and packing the WinUI project (PRI and XAML tasks), the WinUI test app, and checking real control behavior
such as whether `ListView` accepts `NotifyCollectionChangedAction.Move` (see `MoveMode`).
