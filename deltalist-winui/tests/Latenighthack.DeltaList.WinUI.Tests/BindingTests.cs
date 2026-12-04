using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Latenighthack.DeltaList.WinUI.Tests;

[TestClass]
public class BindingTests
{
    public TestContext? TestContext { get; set; }

    private const int Rows = 10_000;

    // ---- Leases follow containers ---------------------------------------------------------------------------

    [TestMethod]
    public Task ListView_LeasesEqualRealizedContainers_WhileScrolling() => Ui.RunAsync(async () =>
    {
        using var source = TestSources.CreateFlat(Rows);
        var list = Ui.NewListView(source.Collection);
        Ui.Show(list);
        await Ui.SettleAsync(list);
        var scroll = Ui.ScrollViewerOf(list);

        foreach (var offset in new[] { 0, 3_200, 90_000, 150_000, 319_000, 0 })
        {
            Ui.ScrollTo(scroll, offset);
            await Ui.SettleAsync(list);
            var containers = Ui.Containers(list);
            Assert.IsTrue(containers.Count > 0 && containers.Count < 500, $"virtualized: {containers.Count} containers at {offset}");
            var loaded = containers.Count(c => ((DeltaSlot)list.ItemFromContainer(c)).IsLoaded);
            Assert.AreEqual(loaded, source.LiveLeases, $"leases vs loaded containers at offset {offset}");
            Assert.AreEqual(containers.Count, DeltaList.GetRealizedCount(list), $"binding tracks every container at offset {offset}");
        }
    });

    [TestMethod]
    public Task ItemsRepeater_LeasesEqualRealizedElements_WhileScrolling() => Ui.RunAsync(async () =>
    {
        using var source = TestSources.CreateFlat(Rows);
        var (scroll, repeater) = Ui.NewRepeater(source.Collection);
        Ui.Show(scroll);
        await Ui.SettleAsync(scroll);

        foreach (var offset in new[] { 0, 3_200, 90_000, 150_000, 319_000, 0 })
        {
            Ui.ScrollTo(scroll, offset);
            await Ui.SettleAsync(scroll);
            var elements = Ui.Elements(repeater);
            Assert.IsTrue(elements.Count > 0 && elements.Count < 500, $"virtualized: {elements.Count} elements at {offset}");
            var loaded = elements.Count(e => repeater.ItemsSourceView.GetAt(repeater.GetElementIndex(e)) is DeltaSlot { IsLoaded: true });
            Assert.AreEqual(loaded, source.LiveLeases, $"leases vs loaded elements at offset {offset}");
            Assert.AreEqual(elements.Count, DeltaList.GetRealizedCount(repeater), $"binding tracks every element at offset {offset}");
        }
    });

    [TestMethod]
    public Task ListView_DisablingReleasesEverything() => Ui.RunAsync(async () =>
    {
        using var source = TestSources.CreateFlat(Rows);
        var list = Ui.NewListView(source.Collection);
        Ui.Show(list);
        await Ui.SettleAsync(list);
        Assert.IsTrue(source.LiveLeases > 0);
        DeltaList.SetEnabled(list, false);
        Assert.AreEqual(0, source.LiveLeases);
        Assert.AreEqual(0, DeltaList.GetRealizedCount(list));
    });

    [TestMethod]
    public Task ListView_ItemsSourceChangeReleasesTheOldSource() => Ui.RunAsync(async () =>
    {
        using var first = TestSources.CreateFlat(Rows);
        using var second = TestSources.CreateFlat(Rows);
        var list = Ui.NewListView(first.Collection);
        Ui.Show(list);
        await Ui.SettleAsync(list);
        Assert.IsTrue(first.LiveLeases > 0);
        // dltest_live_leases is process wide. Once the list shows the second source, the leases still held are exactly
        // the second source's realized rows: the old source's leases are gone.
        list.ItemsSource = second.Collection;
        await Ui.SettleAsync(list);
        var loaded = Ui.Containers(list).Count(c => ((DeltaSlot)list.ItemFromContainer(c)).IsLoaded);
        Assert.IsTrue(loaded > 0, "the new source is showing rows");
        Assert.AreEqual(loaded, second.LiveLeases, "only the new source's realized rows hold leases");
    });

    /// <summary>Unloaded is raised by the framework after layout, so this one waits on the dispatcher until it arrives.</summary>
    [TestMethod]
    public Task ListView_AndRepeater_ReleaseEverythingOnUnload() => Ui.RunAsync(async () =>
    {
        using var source = TestSources.CreateFlat(Rows);
        using var other = TestSources.CreateFlat(Rows);

        var list = Ui.NewListView(source.Collection);
        Ui.Show(list);
        await Ui.SettleAsync(list);
        Assert.IsTrue(source.LiveLeases > 0);
        Ui.Hide();
        await Ui.UntilAsync(() => source.LiveLeases == 0, "ListView unloaded releases every lease");

        var (scroll, repeater) = Ui.NewRepeater(other.Collection);
        Ui.Show(scroll);
        await Ui.SettleAsync(scroll);
        Assert.IsTrue(other.LiveLeases > 0);
        Ui.Hide();
        await Ui.UntilAsync(() => other.LiveLeases == 0, "ItemsRepeater unloaded releases every lease");
        GC.KeepAlive(list);
        GC.KeepAlive(repeater);
    });

    // ---- Delta shapes under both move modes -----------------------------------------------------------------

    // The Move question: does ListView accept a CollectionChanged Move (MoveMode.Move), or is Remove+Add needed
    // (MoveMode.RemoveAdd)? Each mode is its own test; the one that passes on Windows CI answers it, and each logs
    // "<control> accepted MoveMode.X" through TestContext when it does.
    [TestMethod] public Task DeltaShapes_MoveMode_Move() => Ui.RunAsync(() => DeltaShapes(MoveMode.Move, useRepeater: false));
    [TestMethod] public Task DeltaShapes_MoveMode_RemoveAdd() => Ui.RunAsync(() => DeltaShapes(MoveMode.RemoveAdd, useRepeater: false));
    [TestMethod] public Task DeltaShapes_Repeater_MoveMode_Move() => Ui.RunAsync(() => DeltaShapes(MoveMode.Move, useRepeater: true));
    [TestMethod] public Task DeltaShapes_Repeater_MoveMode_RemoveAdd() => Ui.RunAsync(() => DeltaShapes(MoveMode.RemoveAdd, useRepeater: true));

    private async Task DeltaShapes(MoveMode mode, bool useRepeater)
    {
        using var source = TestSources.CreateFlat(200);
        source.Collection.MoveMode = mode;
        Microsoft.UI.Xaml.FrameworkElement control;
        Func<int> realized;
        if (useRepeater)
        {
            var (scroll, repeater) = Ui.NewRepeater(source.Collection);
            control = scroll;
            realized = () => Ui.Elements(repeater).Count;
        }
        else
        {
            var list = Ui.NewListView(source.Collection);
            control = list;
            realized = () => Ui.Containers(list).Count;
        }
        var name = useRepeater ? "ItemsRepeater" : "ListView";
        Ui.Show(control);
        await Ui.SettleAsync(control);
        Assert.AreEqual(200, source.Collection.Count, "initial reload applied");

        async Task Step(string step, Action change, int expectedCount)
        {
            change();
            await Ui.SettleAsync(control);
            Assert.AreEqual(expectedCount, source.Collection.Count, $"{step}: count ({mode})");
            Assert.IsTrue(expectedCount == 0 || realized() > 0, $"{step}: still showing rows ({mode})");
            TestContext?.WriteLine($"{name} {mode}: {step} accepted, {source.LiveLeases} leases");
        }

        await Step("add at start", () => source.Add(0), 201);
        await Step("add in middle", () => source.Add(100), 202);
        await Step("add at end", () => source.Add(source.Collection.Count), 203);
        await Step("remove at start", () => source.RemoveAt(0), 202);
        await Step("remove in middle", () => source.RemoveAt(50), 201);
        await Step("remove at end", () => source.RemoveAt(source.Collection.Count - 1), 200);
        await Step("move forward", () => source.Move(3, 60), 200);
        await Step("move backward", () => source.Move(60, 3), 200);
        await Step("move to the end", () => source.Move(0, source.Collection.Count - 1), 200);
        await Step("reset", () => source.Reset(300), 300);
        await Step("reset smaller", () => source.Reset(5), 5);
        await Step("reset empty", () => source.Reset(0), 0);
        await Step("reset after empty", () => source.Reset(50), 50);
        TestContext?.WriteLine($"{name} accepted every delta shape under MoveMode.{mode}");
    }

    // ---- Grouped list with sticky headers -------------------------------------------------------------------

    [TestMethod]
    public Task GroupedListView_KeepsHeadersAndLeasesThroughSectionChanges() => Ui.RunAsync(async () =>
    {
        using var source = TestSources.CreateGrouped(sections: 20, itemsPerSection: 30);
        var list = new ListView { ItemTemplateSelector = Ui.Selector() };
        var headerTemplate = Ui.Template("<TextBlock Text='{Binding Header.Value}' />");
        list.GroupStyle.Add(new GroupStyle { HeaderTemplate = headerTemplate });
        DeltaList.SetEnabled(list, true);
        list.ItemsSource = DeltaGrouping.CreateViewSource(source.Sections).View;
        Ui.Show(list);

        async Task Check(string step)
        {
            await Ui.SettleAsync(list);
            var headers = Ui.Descendants<ListViewHeaderItem>(list).Count();
            Assert.IsTrue(headers > 0, $"{step}: headers present");
            var containers = Ui.Containers(list);
            Assert.AreEqual(containers.Count, DeltaList.GetRealizedCount(list), $"{step}: binding vs containers");
            // dltest_live_leases counts item leases only: headers are pinned by the collection and are not counted,
            // so the leases are exactly the realized, loaded row containers.
            var loaded = containers.Count(c => ((DeltaSlot)list.ItemFromContainer(c)).IsLoaded);
            Assert.AreEqual(loaded, source.LiveLeases, $"{step}: item leases vs loaded row containers");
        }

        await Check("initial");
        source.InsertSection(0, 5); await Check("insert section at start");
        source.InsertSection(10, 0); await Check("insert empty section");
        source.RemoveSection(3); await Check("remove section");
        source.AddItem(0, 2); await Check("add item");
        source.RemoveItem(0, 0); await Check("remove item");
        source.UpdateHeader(1); await Check("update header");
        source.MoveSection(0, 5); await Check("move section");
        Ui.ScrollTo(Ui.ScrollViewerOf(list), 2_000); await Check("scrolled");
        source.RemoveSection(0); await Check("remove first section while scrolled");
    });

    /// <summary>The realized group header container whose group is <paramref name="section"/>, or null.</summary>
    private static ListViewHeaderItem? HeaderFor(ListView list, DeltaSection section) =>
        Ui.Descendants<ListViewHeaderItem>(list).FirstOrDefault(h =>
            IsSection(h.Content, section) || IsSection(h.DataContext, section));

    private static bool IsSection(object? o, DeltaSection section) =>
        ReferenceEquals(o, section) || (o is ICollectionViewGroup g && ReferenceEquals(g.Group, section));

    [TestMethod]
    public Task GroupedListView_EmptySectionKeepsItsHeader() => Ui.RunAsync(async () =>
    {
        // Section 0 is empty, section 1 has rows. GroupStyle.HidesIfEmpty must stay False.
        using var source = TestSources.CreateGrouped(sections: 0, itemsPerSection: 0);
        var list = new ListView { ItemTemplateSelector = Ui.Selector() };
        var headerTemplate = Ui.Template("<TextBlock Tag='header-content' Text='{Binding Header.Value}' />");
        list.GroupStyle.Add(new GroupStyle { HeaderTemplate = headerTemplate, HidesIfEmpty = false });
        DeltaList.SetEnabled(list, true);
        list.ItemsSource = DeltaGrouping.CreateViewSource(source.Sections).View;
        Ui.Show(list);
        source.InsertSection(0, 0);
        source.InsertSection(1, 3);
        await Ui.SettleAsync(list);
        Assert.AreEqual(2, source.Sections.Count, "two sections");
        var empty = source.Sections[0];
        var full = source.Sections[1];
        Assert.AreEqual(0, empty.Count);

        async Task AssertHeader(string step, DeltaSection section)
        {
            await Ui.SettleAsync(list);
            var header = HeaderFor(list, section);
            Assert.IsNotNull(header, $"{step}: header container for section {section.Key}");
            Assert.IsTrue(
                Ui.Descendants<TextBlock>(header).Any(t => (string?)t.Tag == "header-content"),
                $"{step}: header template content realized for section {section.Key}");
            Assert.IsNotNull(section.Header.Value, $"{step}: header value held for section {section.Key}");
        }

        await AssertHeader("empty section from the start", empty);
        await AssertHeader("non-empty section", full);

        source.RemoveAllItems(1);
        await Ui.SettleAsync(list);
        Assert.AreEqual(0, full.Count);
        Assert.AreEqual(2, source.Sections.Count, "both sections still present");
        await AssertHeader("both empty: first", empty);
        await AssertHeader("both empty: second", full);

        source.AddItem(1, 0);
        await Ui.SettleAsync(list);
        Assert.AreEqual(1, full.Count);
        await AssertHeader("item inserted back: first", empty);
        await AssertHeader("item inserted back: second", full);
    });

    // ---- UI Automation ---------------------------------------------------------------------------------------

    [TestMethod]
    public Task ListViewItemPeers_ReportPositionAndSetSize() => Ui.RunAsync(async () =>
    {
        using var source = TestSources.CreateFlat(500);
        var list = Ui.NewListView(source.Collection);
        Ui.Show(list);
        await Ui.SettleAsync(list);
        var containers = Ui.Containers(list);
        Assert.IsTrue(containers.Count > 0);
        // What a UI Automation client sees: the item peers the list's own peer exposes as its children. (A peer made
        // standalone with CreatePeerForElement(container) is not attached to the list peer and reports -1.)
        var listPeer = FrameworkElementAutomationPeer.CreatePeerForElement(list);
        var itemPeers = listPeer.GetChildren().OfType<ItemAutomationPeer>().ToDictionary(p => p.Item, ReferenceEqualityComparer.Instance);
        foreach (var container in containers)
        {
            var index = list.IndexFromContainer(container);
            var item = list.ItemFromContainer(container);
            Assert.IsTrue(itemPeers.TryGetValue(item, out var peer), $"item peer for row {index}");
            Assert.AreEqual(index + 1, peer!.GetPositionInSet(), $"position of row {index}");
            Assert.AreEqual(500, peer!.GetSizeOfSet(), $"set size at row {index}");
        }
    });

    [TestMethod]
    public Task ItemsRepeaterElements_ReportPositionAndSetSize_AndFollowCountChanges() => Ui.RunAsync(async () =>
    {
        using var source = TestSources.CreateFlat(500);
        var (scroll, repeater) = Ui.NewRepeater(source.Collection);
        Ui.Show(scroll);
        await Ui.SettleAsync(scroll);
        var elements = Ui.Elements(repeater);
        Assert.IsTrue(elements.Count > 0);
        foreach (var element in elements)
        {
            var index = repeater.GetElementIndex(element);
            Assert.AreEqual(index + 1, AutomationProperties.GetPositionInSet(element), $"position of element {index}");
            Assert.AreEqual(500, AutomationProperties.GetSizeOfSet(element), $"set size at element {index}");
            Assert.AreEqual(index + 1, FrameworkElementAutomationPeer.CreatePeerForElement((Microsoft.UI.Xaml.FrameworkElement)element).GetPositionInSet());
        }
    });

    [TestMethod]
    public Task ItemsRepeaterElements_SetSizeFollowsCountChange() => Ui.RunAsync(async () =>
    {
        using var source = TestSources.CreateFlat(500);
        var (scroll, repeater) = Ui.NewRepeater(source.Collection);
        Ui.Show(scroll);
        await Ui.SettleAsync(scroll);
        source.Add(0);
        await Ui.SettleAsync(scroll);
        // The refresh is coalesced onto a low-priority dispatcher tick.
        await Ui.UntilAsync(() => Ui.Elements(repeater).All(e => AutomationProperties.GetSizeOfSet(e) == 501),
            "every realized element reports a set size of 501");
        Assert.IsTrue(Ui.Elements(repeater).Count > 0);
    });
}
