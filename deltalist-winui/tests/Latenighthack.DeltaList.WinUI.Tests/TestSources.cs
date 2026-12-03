using Microsoft.UI.Dispatching;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Latenighthack.DeltaList.WinUI.Tests;

// TODO(coordinator): wire to the native demo test library, or add InternalsVisibleTo("Latenighthack.DeltaList.WinUI.Tests")
// to Core and link FakeListView.cs from Core.Tests (via DeltaCollection's internal Func<IListViewSink, IListView> constructor),
// then assign TestSources.Flat and TestSources.Grouped below. Until then every test reports Inconclusive.

/// <summary>A flat list under test: rows are placeholders until requested; the counter is the source's live lease count.</summary>
public interface IDeltaTestSource : IDisposable
{
    DeltaCollection Collection { get; }

    /// <summary>Leases currently held on the source side (the abstract counter every lease assertion reads).</summary>
    int LiveLeases { get; }

    /// <summary>Applies whatever loads the source has pending (a no-op for synchronous sources).</summary>
    void Settle();

    void Add(int index);
    void RemoveAt(int index);
    void Move(int from, int to);
    void Reset(int count);
}

/// <summary>A grouped list under test.</summary>
public interface IGroupedTestSource : IDisposable
{
    SectionedDeltaCollection Sections { get; }
    int LiveLeases { get; }
    void Settle();
    void InsertSection(int index, int items);
    void RemoveSection(int index);
    void AddItem(int section, int index);
    void RemoveItem(int section, int index);
}

public static class TestSources
{
    /// <summary>Creates a flat source of <c>count</c> rows (kind 0 once loaded).</summary>
    public static Func<int, IDeltaTestSource>? Flat { get; set; }

    /// <summary>Creates a grouped source of <c>sections</c> sections with <c>itemsPerSection</c> rows each.</summary>
    public static Func<int, int, IGroupedTestSource>? Grouped { get; set; }

    /// <summary>Called on the UI thread when the test app launched, to run DeltaListWinUI.Initialize for native-backed sources.</summary>
    public static void OnAppLaunched(DispatcherQueue queue) { }

    public static IDeltaTestSource CreateFlat(int count)
    {
        if (Flat == null) Assert.Inconclusive("TestSources.Flat is not wired (see TODO(coordinator) in TestSources.cs).");
        return Flat!(count);
    }

    public static IGroupedTestSource CreateGrouped(int sections, int itemsPerSection)
    {
        if (Grouped == null) Assert.Inconclusive("TestSources.Grouped is not wired (see TODO(coordinator) in TestSources.cs).");
        return Grouped!(sections, itemsPerSection);
    }
}
