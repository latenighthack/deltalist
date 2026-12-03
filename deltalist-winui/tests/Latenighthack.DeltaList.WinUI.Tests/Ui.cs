using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Latenighthack.DeltaList.WinUI.Tests;

/// <summary>Control construction and visual-tree helpers shared by the tests (no XAML pages: everything is built in code).</summary>
internal static class Ui
{
    public const double RowHeight = 32;

    public static DataTemplate Template(string xaml) => (DataTemplate)XamlReader.Load(
        "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" + xaml + "</DataTemplate>");

    public static DeltaSlotTemplateSelector Selector()
    {
        var selector = new DeltaSlotTemplateSelector
        {
            PlaceholderTemplate = Template($"<TextBlock Height='{RowHeight}' Text='...' />"),
        };
        selector.Templates.Add(new KindTemplate { Kind = 0, Template = Template($"<TextBlock Height='{RowHeight}' Text='{{Binding Value}}' />") });
        return selector;
    }

    // ---- Pumping the dispatcher -------------------------------------------------------------------------------
    // Native deltas reach the collections on a later turn of the UI thread's DispatcherQueue, never inside the call
    // that caused them. Test bodies run ON the UI thread (RunAsync) and await these turns; nothing blocks the queue.

    private static DispatcherQueue Queue => UnitTestApp.MainWindow!.DispatcherQueue;

    /// <summary>Runs <paramref name="body"/> on the UI thread and completes with it (an exception fails the test).</summary>
    public static Task RunAsync(Func<Task> body)
    {
        var tcs = new TaskCompletionSource();
        if (!Queue.TryEnqueue(async () =>
        {
            try { await body(); tcs.SetResult(); }
            catch (Exception e) { tcs.SetException(e); }
        })) tcs.SetException(new InvalidOperationException("DispatcherQueue is shut down"));
        return tcs.Task;
    }

    /// <summary>Completes on a later turn of the UI queue, after everything queued before it at that priority.</summary>
    public static Task NextTurn(DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        var tcs = new TaskCompletionSource();
        if (!Queue.TryEnqueue(priority, () => tcs.SetResult()))
            tcs.SetException(new InvalidOperationException("DispatcherQueue is shut down"));
        return tcs.Task;
    }

    /// <summary>Lets every delta already posted by native code (and what it posts in turn) run.</summary>
    public static async Task PumpAsync()
    {
        await NextTurn();
        await NextTurn();
        await NextTurn(DispatcherQueuePriority.Low); // coalesced work (for example the repeater's size-of-set refresh)
    }

    /// <summary>Pumps, then lays <paramref name="control"/> out so the rows the new content needs are realized.</summary>
    public static async Task SettleAsync(FrameworkElement control)
    {
        await PumpAsync();
        control.UpdateLayout();
        await PumpAsync(); // realizing rows can request more (RequestVisible), which arrives on a later turn
        control.UpdateLayout();
    }

    /// <summary>Yields to the dispatcher until <paramref name="condition"/> holds; fails with <paramref name="what"/> on timeout.</summary>
    public static async Task UntilAsync(Func<bool> condition, string what, int timeoutMs = 5000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for: {what}");
            await NextTurn(DispatcherQueuePriority.Low);
        }
    }

    public static Grid Host => ((UnitTestAppWindow)UnitTestApp.MainWindow!).HostGrid;

    public static void Show(FrameworkElement element)
    {
        Host.Children.Clear();
        Host.Children.Add(element);
        Host.UpdateLayout();
    }

    /// <summary>Removes everything from the host; Unloaded is raised by the framework on the next layout pass.</summary>
    public static void Hide()
    {
        Host.Children.Clear();
        Host.UpdateLayout();
    }

    public static ListView NewListView(object itemsSource, bool enabled = true)
    {
        var list = new ListView { ItemTemplateSelector = Selector() };
        if (enabled) DeltaList.SetEnabled(list, true);
        list.ItemsSource = itemsSource;
        return list;
    }

    public static (ScrollViewer Scroll, ItemsRepeater Repeater) NewRepeater(object itemsSource)
    {
        var repeater = new ItemsRepeater
        {
            Layout = new StackLayout(),
            ItemTemplate = Selector(),
        };
        DeltaList.SetEnabled(repeater, true);
        repeater.ItemsSource = itemsSource;
        return (new ScrollViewer { Content = repeater }, repeater);
    }

    public static void ScrollTo(ScrollViewer scroll, double offset)
    {
        scroll.ChangeView(null, offset, null, disableAnimation: true);
        scroll.UpdateLayout();
    }

    public static ScrollViewer ScrollViewerOf(DependencyObject root)
    {
        if (root is ScrollViewer sv) return sv;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = ScrollViewerOf(VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }
        return null!;
    }

    /// <summary>The containers a ListView currently holds a row in.</summary>
    public static List<SelectorItem> Containers(ListViewBase list)
    {
        var result = new List<SelectorItem>();
        if (list.ItemsPanelRoot == null) return result;
        foreach (var child in list.ItemsPanelRoot.Children)
            if (child is SelectorItem item && list.ItemFromContainer(item) is DeltaSlot) result.Add(item);
        return result;
    }

    /// <summary>The elements an ItemsRepeater currently has realized.</summary>
    public static List<UIElement> Elements(ItemsRepeater repeater)
    {
        var result = new List<UIElement>();
        var count = repeater.ItemsSourceView?.Count ?? 0;
        for (var i = 0; i < count; i++)
        {
            var element = repeater.TryGetElement(i);
            if (element != null) result.Add(element);
        }
        return result;
    }

    public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }
}
