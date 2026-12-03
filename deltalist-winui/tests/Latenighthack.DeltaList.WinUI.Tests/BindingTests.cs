using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;

namespace Latenighthack.DeltaList.WinUI.Tests;

[TestClass]
public class BindingTests
{
    public TestContext? TestContext { get; set; }

    private const int Rows = 10_000;

    // ---- Leases follow containers ---------------------------------------------------------------------------

    [UITestMethod]
    public void ListView_LeasesEqualRealizedContainers_WhileScrolling()
    {
        using var source = TestSources.CreateFlat(Rows);
        var list = Ui.NewListView(source.Collection);
        Ui.Show(list);
        source.Settle();
        var scroll = Ui.ScrollViewerOf(list);

        foreach (var offset in new[] { 0, 3_200, 90_000, 150_000, 319_000, 0 })
        {
            Ui.ScrollTo(scroll, offset);
            source.Settle();
            var containers = Ui.Containers(list);
            Assert.IsTrue(containers.Count > 0 && containers.Count < 500, $"virtualized: {containers.Count} containers at {offset}");
            var loaded = containers.Count(c => ((DeltaSlot)list.ItemFromContainer(c)).IsLoaded);
            Assert.AreEqual(loaded, source.LiveLeases, $"leases vs loaded containers at offset {offset}");
            Assert.AreEqual(containers.Count, DeltaList.GetRealizedCount(list), $"binding tracks every container at offset {offset}");
        }
    }

    [UITestMethod]
    public void ItemsRepeater_LeasesEqualRealizedElements_WhileScrolling()
    {
        using var source = TestSources.CreateFlat(Rows);
        var (scroll, repeater) = Ui.NewRepeater(source.Collection);
        Ui.Show(scroll);
        source.Settle();

        foreach (var offset in new[] { 0, 3_200, 90_000, 150_000, 319_000, 0 })
        {
            Ui.ScrollTo(scroll, offset);
            source.Settle();
            var elements = Ui.Elements(repeater);
            Assert.IsTrue(elements.Count > 0 && elements.Count < 500, $"virtualized: {elements.Count} elements at {offset}");
            var loaded = elements.Count(e => repeater.ItemsSourceView.GetAt(repeater.GetElementIndex(e)) is DeltaSlot { IsLoaded: true });
            Assert.AreEqual(loaded, source.LiveLeases, $"leases vs loaded elements at offset {offset}");
            Assert.AreEqual(elements.Count, DeltaList.GetRealizedCount(repeater), $"binding tracks every element at offset {offset}");
        }
    }

    [UITestMethod]
    public void ListView_DisablingReleasesEverything()
    {
        using var source = TestSources.CreateFlat(Rows);
        var list = Ui.NewListView(source.Collection);
        Ui.Show(list);
        source.Settle();
        Assert.IsTrue(source.LiveLeases > 0);
        DeltaList.SetEnabled(list, false);
        Assert.AreEqual(0, source.LiveLeases);
        Assert.AreEqual(0, DeltaList.GetRealizedCount(list));
    }

    [UITestMethod]
    public void ListView_ItemsSourceChangeReleasesTheOldSource()
    {
        using var first = TestSources.CreateFlat(Rows);
        using var second = TestSources.CreateFlat(Rows);
        var list = Ui.NewListView(first.Collection);
        Ui.Show(list);
        first.Settle();
        Assert.IsTrue(first.LiveLeases > 0);
        list.ItemsSource = second.Collection;
        list.UpdateLayout();
        Assert.AreEqual(0, first.LiveLeases);
    }

    /// <summary>Unloaded is raised by the framework after layout, so this one waits for the dispatcher.</summary>
    [TestMethod]
    public async Task ListView_AndRepeater_ReleaseEverythingOnUnload()
    {
        using var source = TestSources.CreateFlat(Rows);
        using var other = TestSources.CreateFlat(Rows);
        Microsoft.UI.Xaml.Controls.ListView? list = null;
        Microsoft.UI.Xaml.Controls.ItemsRepeater? repeater = null;
        await OnUi(() =>
        {
            list = Ui.NewListView(source.Collection);
            Ui.Show(list);
            source.Settle();
            Assert.IsTrue(source.LiveLeases > 0);
        });
        await OnUi(() => Ui.Hide());
        await OnUi(() => Assert.AreEqual(0, source.LiveLeases, "ListView unloaded"));

        await OnUi(() =>
        {
            var (scroll, r) = Ui.NewRepeater(other.Collection);
            repeater = r;
            Ui.Show(scroll);
            other.Settle();
            Assert.IsTrue(other.LiveLeases > 0);
        });
        await OnUi(() => Ui.Hide());
        await OnUi(() => Assert.AreEqual(0, other.LiveLeases, "ItemsRepeater unloaded"));
        GC.KeepAlive(list);
        GC.KeepAlive(repeater);
    }

    // ---- Delta shapes under both move modes -----------------------------------------------------------------

    // The Move question: does ListView accept a CollectionChanged Move (MoveMode.Move), or is Remove+Add needed
    // (MoveMode.RemoveAdd)? Each mode is its own test; the one that passes on Windows CI answers it.
    [UITestMethod] public void DeltaShapes_MoveMode_Move() => DeltaShapes(MoveMode.Move, useRepeater: false);
    [UITestMethod] public void DeltaShapes_MoveMode_RemoveAdd() => DeltaShapes(MoveMode.RemoveAdd, useRepeater: false);
    [UITestMethod] public void DeltaShapes_Repeater_MoveMode_Move() => DeltaShapes(MoveMode.Move, useRepeater: true);
    [UITestMethod] public void DeltaShapes_Repeater_MoveMode_RemoveAdd() => DeltaShapes(MoveMode.RemoveAdd, useRepeater: true);

    private void DeltaShapes(MoveMode mode, bool useRepeater)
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
        Ui.Show(control);
        source.Settle();

        void Step(string name, Action change)
        {
            change();
            source.Settle();
            control.UpdateLayout();
            Assert.IsTrue(realized() > 0, $"{name}: still showing rows ({mode})");
            TestContext?.WriteLine($"{(useRepeater ? "ItemsRepeater" : "ListView")} {mode}: {name} accepted, {source.LiveLeases} leases");
        }

        Step("add at start", () => source.Add(0));
        Step("add in middle", () => source.Add(100));
        Step("add at end", () => source.Add(source.Collection.Count));
        Step("remove at start", () => source.RemoveAt(0));
        Step("remove in middle", () => source.RemoveAt(50));
        Step("remove at end", () => source.RemoveAt(source.Collection.Count - 1));
        Step("move forward", () => source.Move(3, 60));
        Step("move backward", () => source.Move(60, 3));
        Step("move to the end", () => source.Move(0, source.Collection.Count - 1));
        Step("reset", () => source.Reset(300));
        Step("reset smaller", () => source.Reset(5));
        Step("reset empty", () => source.Reset(0));
        Step("reset after empty", () => source.Reset(50));
    }

    // ---- Grouped list with sticky headers -------------------------------------------------------------------

    [UITestMethod]
    public void GroupedListView_KeepsHeadersAndLeasesThroughSectionChanges()
    {
        using var source = TestSources.CreateGrouped(sections: 20, itemsPerSection: 30);
        var list = new ListView { ItemTemplateSelector = Ui.Selector() };
        var headerTemplate = Ui.Template("<TextBlock Text='{Binding Header.Value}' />");
        list.GroupStyle.Add(new GroupStyle { HeaderTemplate = headerTemplate });
        DeltaList.SetEnabled(list, true);
        list.ItemsSource = DeltaGrouping.CreateViewSource(source.Sections).View;
        Ui.Show(list);
        source.Settle();

        void Check(string step)
        {
            source.Settle();
            list.UpdateLayout();
            var headers = Ui.Descendants<ListViewHeaderItem>(list).Count();
            Assert.IsTrue(headers > 0, $"{step}: headers present");
            var containers = Ui.Containers(list);
            // Header leases are held by the collection itself; the binding holds one lease per row container.
            Assert.AreEqual(containers.Count, DeltaList.GetRealizedCount(list), $"{step}: binding vs containers");
        }

        Check("initial");
        source.InsertSection(0, 5); Check("insert section at start");
        source.InsertSection(10, 0); Check("insert empty section");
        source.RemoveSection(3); Check("remove section");
        source.AddItem(0, 2); Check("add item");
        source.RemoveItem(0, 0); Check("remove item");
        Ui.ScrollTo(Ui.ScrollViewerOf(list), 2_000); Check("scrolled");
        source.RemoveSection(0); Check("remove first section while scrolled");
    }

    // ---- UI Automation ---------------------------------------------------------------------------------------

    [UITestMethod]
    public void ListViewItemPeers_ReportPositionAndSetSize()
    {
        using var source = TestSources.CreateFlat(500);
        var list = Ui.NewListView(source.Collection);
        Ui.Show(list);
        source.Settle();
        var containers = Ui.Containers(list);
        Assert.IsTrue(containers.Count > 0);
        foreach (var container in containers)
        {
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(container);
            var index = list.IndexFromContainer(container);
            Assert.AreEqual(index + 1, peer.GetPositionInSet(), $"position of row {index}");
            Assert.AreEqual(500, peer.GetSizeOfSet(), $"set size at row {index}");
        }
    }

    [UITestMethod]
    public void ItemsRepeaterElements_ReportPositionAndSetSize_AndFollowCountChanges()
    {
        using var source = TestSources.CreateFlat(500);
        var (scroll, repeater) = Ui.NewRepeater(source.Collection);
        Ui.Show(scroll);
        source.Settle();
        var elements = Ui.Elements(repeater);
        Assert.IsTrue(elements.Count > 0);
        foreach (var element in elements)
        {
            var index = repeater.GetElementIndex(element);
            Assert.AreEqual(index + 1, AutomationProperties.GetPositionInSet(element), $"position of element {index}");
            Assert.AreEqual(500, AutomationProperties.GetSizeOfSet(element), $"set size at element {index}");
            Assert.AreEqual(index + 1, FrameworkElementAutomationPeer.CreatePeerForElement((Microsoft.UI.Xaml.FrameworkElement)element).GetPositionInSet());
        }
    }

    [TestMethod]
    public async Task ItemsRepeaterElements_SetSizeFollowsCountChange()
    {
        using var source = TestSources.CreateFlat(500);
        Microsoft.UI.Xaml.Controls.ItemsRepeater? repeater = null;
        await OnUi(() =>
        {
            var (scroll, r) = Ui.NewRepeater(source.Collection);
            repeater = r;
            Ui.Show(scroll);
            source.Settle();
            source.Add(0);
        });
        // The refresh is coalesced onto a low-priority dispatcher tick.
        await OnUi(() => { }, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
        await OnUi(() =>
        {
            foreach (var element in Ui.Elements(repeater!))
                Assert.AreEqual(501, AutomationProperties.GetSizeOfSet(element));
        }, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    private static Task OnUi(Action action, Microsoft.UI.Dispatching.DispatcherQueuePriority priority = Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal)
    {
        var tcs = new TaskCompletionSource();
        var queue = UnitTestApp.MainWindow!.DispatcherQueue;
        if (!queue.TryEnqueue(priority, () =>
        {
            try { action(); tcs.SetResult(); }
            catch (Exception e) { tcs.SetException(e); }
        })) tcs.SetException(new InvalidOperationException("DispatcherQueue is shut down"));
        return tcs.Task;
    }
}
