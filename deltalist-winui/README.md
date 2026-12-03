# deltalist-winui

The WinUI 3 (C#) adapter for deltalist. User-facing documentation is in the repository README, under
"Desktop — Qt, WinUI and a C ABI"; this file is for people working on the adapter.

## Layout

- `src/Latenighthack.DeltaList.Core` (net8.0): bindings to the C ABI (`Interop/`), handles, `DeltaCollection`,
  `DeltaSlot`, `ViewModelCollection<TRow>`, `SectionedDeltaCollection`, `DeltaSection`. No UI dependency. Ships `build/`
  and `buildTransitive/` targets that map the `DeltaListNativeLibrary` MSBuild property to a runtime option.
- `src/Latenighthack.DeltaList.WinUI` (net8.0-windows10.0.19041.0): `DeltaList.Enabled`, container bindings,
  `DeltaSlotTemplateSelector`, `DeltaGrouping`, `DeltaListWinUI.Initialize`.
- `tests/Latenighthack.DeltaList.Core.Tests`: runs on any OS against the real native library.
- `tests/Latenighthack.DeltaList.WinUI.Tests`: WinUI unit-test app; Windows only.
- `README.nuget.md`: the package readme packed into both packages.
- `Directory.Build.props`: shared settings, package metadata, and the version (from `VERSION_NAME` in
  `../gradle.properties`).

## Building and testing on macOS or Linux

Core tests load the Kotlin/Native shared library, so build it first:

```bash
./gradlew :deltalist-native:linkDeltalist_nativeDebugSharedMacosArm64   # linuxX64 on Linux
cd deltalist-winui
DOTNET_ROLL_FORWARD=Major dotnet test DeltaList.Core.slnf
```

CI uses .NET 8. `DOTNET_ROLL_FORWARD=Major` lets the net8.0 tests run on a newer local SDK (for example .NET 11).

The WinUI library can be type-checked, but not built or packed, off Windows:

```bash
dotnet build src/Latenighthack.DeltaList.WinUI -p:EnableWindowsTargeting=true -t:"ResolveReferences;CoreCompile"
```

Pack Core anywhere with `dotnet pack src/Latenighthack.DeltaList.Core -c Release -o /tmp/dl-nupkg`.

## Needs Windows

Building and packing the WinUI project (PRI and XAML tasks), the WinUI test app, and checking real control behavior
such as whether `ListView` accepts `NotifyCollectionChangedAction.Move` (see `MoveMode`).
