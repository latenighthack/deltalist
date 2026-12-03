# Latenighthack.DeltaList

Bind a deltalist (Kotlin Multiplatform incremental list) to WinUI. Rows arrive as inserts, removes, moves and updates,
and only the rows on screen are loaded.

- `Latenighthack.DeltaList.Core` (net8.0): P/Invoke bindings to the deltalist C ABI, `DeltaCollection`,
  `DeltaSlot`, `ViewModelCollection<TRow>`, `SectionedDeltaCollection` and `DeltaSection`. It has no UI dependency.
- `Latenighthack.DeltaList.WinUI` (net8.0-windows10.0.19041.0): the `DeltaList.Enabled` attached property for `ListView`,
  `GridView` and `ItemsRepeater`, `DeltaSlotTemplateSelector` and `DeltaGrouping`.

```xml
<ListView ItemsSource="{x:Bind ViewModel.Results}"
          dl:DeltaList.Enabled="True"
          ItemTemplateSelector="{StaticResource SearchResultsTemplateSelector}" />
```

Call `DeltaListWinUI.Initialize(DispatcherQueue.GetForCurrentThread())` once on the UI thread. The native library is your
app's own Kotlin/Native shared library; name it with the `DeltaListNativeLibrary` MSBuild property.

Documentation: https://github.com/mproberts/deltalist#desktop--qt-winui-and-a-c-abi
