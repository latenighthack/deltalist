using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Latenighthack.DeltaList.WinUI;

/// <summary>
/// Tracks which slot each container of one control holds. Realize(new) always precedes Unrealize(old), and every
/// Realize is paired with exactly one Unrealize (recycle, reuse, unload, disable, ItemsSource change).
/// </summary>
internal abstract class ContainerBinding
{
    private sealed class Held
    {
        public required DeltaSlot Slot;
        public required PropertyChangedEventHandler Handler;
    }

    private readonly FrameworkElement _control;
    private readonly Dictionary<DependencyObject, Held> _held = new();
    private readonly Dictionary<IDeltaRealizer, int> _realizers = new();
    private readonly Dictionary<IDeltaRealizer, NotifyCollectionChangedEventHandler> _countHandlers = new();
    private bool _started;
    private bool _attached;
    private bool _flushPending;

    protected ContainerBinding(FrameworkElement control) => _control = control;

    public int HeldCount => _held.Count;

    protected FrameworkElement Control => _control;

    /// <summary>True when this binding also needs to hear about its realizers' count changes.</summary>
    protected virtual bool WatchesRealizerCounts => false;

    protected abstract void AttachCore();
    protected abstract void DetachCore();

    /// <summary>After a slot's kind changed: re-run template selection for its container, if the control supports it.</summary>
    protected virtual void KindChanged(DependencyObject container, DeltaSlot slot) { }

    /// <summary>Runs once per UI tick after containers changed, for subclass work such as accessibility.</summary>
    protected virtual void Flush() { }

    public void Start()
    {
        _started = true;
        _control.Loaded += OnLoaded;
        _control.Unloaded += OnUnloaded;
        Attach();
    }

    public void Stop()
    {
        _started = false;
        _control.Loaded -= OnLoaded;
        _control.Unloaded -= OnUnloaded;
        Detach();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_started) Attach();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();

    private void Attach()
    {
        if (_attached) return;
        _attached = true;
        AttachCore();
    }

    private void Detach()
    {
        if (!_attached) return;
        _attached = false;
        DetachCore();
        ReleaseAll();
    }

    /// <summary>Called by subclasses when the control's ItemsSource changed: the old source's slots are released.</summary>
    protected void ItemsSourceChanged() => ReleaseAll();

    public void ReleaseAll()
    {
        if (_held.Count == 0) return;
        var all = _held.ToArray();
        _held.Clear();
        foreach (var (_, held) in all) Drop(held);
        ScheduleFlush();
    }

    protected bool IsHeld(DependencyObject container) => _held.ContainsKey(container);

    protected DeltaSlot? HeldSlot(DependencyObject container) => _held.TryGetValue(container, out var h) ? h.Slot : null;

    protected IEnumerable<KeyValuePair<DependencyObject, DeltaSlot>> HeldContainers() =>
        _held.Select(kv => new KeyValuePair<DependencyObject, DeltaSlot>(kv.Key, kv.Value.Slot)).ToArray();

    /// <summary>The container now shows <paramref name="item"/> (anything that is not a slot with an owner counts as nothing).</summary>
    protected void Prepare(DependencyObject container, object? item)
    {
        var slot = item as DeltaSlot;
        if (slot?.Owner == null) { Clear(container); return; }
        if (_held.TryGetValue(container, out var old))
        {
            if (ReferenceEquals(old.Slot, slot)) return; // same row prepared again: still one lease
        }
        slot.Owner.Realize(slot); // successor first
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName == nameof(DeltaSlot.Kind)) KindChanged(container, slot);
        };
        slot.PropertyChanged += handler;
        _held[container] = new Held { Slot = slot, Handler = handler };
        TrackRealizer(slot.Owner);
        if (old != null) Drop(old);
        ScheduleFlush();
    }

    /// <summary>The container is recycled or cleared: release exactly what it realized.</summary>
    protected void Clear(DependencyObject container)
    {
        if (!_held.Remove(container, out var held)) return;
        Drop(held);
        ScheduleFlush();
    }

    private void Drop(Held held)
    {
        held.Slot.PropertyChanged -= held.Handler;
        var owner = held.Slot.Owner;
        if (owner != null)
        {
            owner.Unrealize(held.Slot);
            UntrackRealizer(owner);
        }
    }

    private void TrackRealizer(IDeltaRealizer owner)
    {
        _realizers.TryGetValue(owner, out var n);
        _realizers[owner] = n + 1;
        if (n == 0 && WatchesRealizerCounts && owner is INotifyCollectionChanged ncc)
        {
            NotifyCollectionChangedEventHandler h = (_, _) => ScheduleFlush();
            _countHandlers[owner] = h;
            ncc.CollectionChanged += h;
        }
    }

    private void UntrackRealizer(IDeltaRealizer owner)
    {
        if (!_realizers.TryGetValue(owner, out var n)) return;
        if (n > 1) { _realizers[owner] = n - 1; return; }
        _realizers.Remove(owner);
        if (_countHandlers.Remove(owner, out var h) && owner is INotifyCollectionChanged ncc) ncc.CollectionChanged -= h;
    }

    /// <summary>Coalesces paging requests and refreshes to one low-priority callback per UI tick.</summary>
    protected void ScheduleFlush()
    {
        if (_flushPending) return;
        var queue = _control.DispatcherQueue;
        if (queue == null) return;
        _flushPending = true;
        if (!queue.TryEnqueue(DispatcherQueuePriority.Low, RunFlush)) _flushPending = false;
    }

    private void RunFlush()
    {
        _flushPending = false;
        if (!_attached) return;
        RequestVisible();
        Flush();
    }

    /// <summary>Per realizer, asks for the min..max index of the slots its containers currently hold.</summary>
    private void RequestVisible()
    {
        var ranges = new Dictionary<IDeltaRealizer, (int Min, int Max)>();
        foreach (var held in _held.Values)
        {
            var owner = held.Slot.Owner;
            if (owner == null) continue;
            var index = owner.IndexOf(held.Slot);
            if (index < 0) continue;
            ranges[owner] = ranges.TryGetValue(owner, out var r) ? (Math.Min(r.Min, index), Math.Max(r.Max, index)) : (index, index);
        }
        foreach (var (owner, range) in ranges) owner.RequestVisible(range.Min, range.Max);
    }
}

internal sealed class ListViewBaseBinding : ContainerBinding
{
    private readonly ListViewBase _list;
    private long _itemsSourceToken;

    public ListViewBaseBinding(ListViewBase list) : base(list) => _list = list;

    protected override void AttachCore()
    {
        _list.ContainerContentChanging += OnContainerContentChanging;
        _itemsSourceToken = _list.RegisterPropertyChangedCallback(ItemsControl.ItemsSourceProperty, OnItemsSourceChanged);
    }

    protected override void DetachCore()
    {
        _list.ContainerContentChanging -= OnContainerContentChanging;
        _list.UnregisterPropertyChangedCallback(ItemsControl.ItemsSourceProperty, _itemsSourceToken);
    }

    private void OnItemsSourceChanged(DependencyObject sender, DependencyProperty dp) => ItemsSourceChanged();

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) Clear(args.ItemContainer);
        else Prepare(args.ItemContainer, args.Item);
    }

    protected override void KindChanged(DependencyObject container, DeltaSlot slot)
    {
        // A placeholder that finished loading changes kind in place; the container is not re-prepared, so re-select.
        if (_list.ItemTemplateSelector is not { } selector || container is not ContentControl cc) return;
        if (selector is DeltaSlotTemplateSelector d) d.Reselect(cc, slot);
        else cc.ContentTemplate = selector.SelectTemplate(slot, cc);
    }
}

internal sealed class ItemsRepeaterBinding : ContainerBinding
{
    private readonly ItemsRepeater _repeater;
    private long _itemsSourceToken;

    public ItemsRepeaterBinding(ItemsRepeater repeater) : base(repeater) => _repeater = repeater;

    protected override bool WatchesRealizerCounts => true;

    protected override void AttachCore()
    {
        _repeater.ElementPrepared += OnElementPrepared;
        _repeater.ElementClearing += OnElementClearing;
        _repeater.ElementIndexChanged += OnElementIndexChanged;
        _itemsSourceToken = _repeater.RegisterPropertyChangedCallback(ItemsRepeater.ItemsSourceProperty, OnItemsSourceChanged);
    }

    protected override void DetachCore()
    {
        _repeater.ElementPrepared -= OnElementPrepared;
        _repeater.ElementClearing -= OnElementClearing;
        _repeater.ElementIndexChanged -= OnElementIndexChanged;
        _repeater.UnregisterPropertyChangedCallback(ItemsRepeater.ItemsSourceProperty, _itemsSourceToken);
        foreach (var (element, _) in HeldContainers()) ClearAutomation(element);
    }

    private void OnItemsSourceChanged(DependencyObject sender, DependencyProperty dp) => ItemsSourceChanged();

    private void OnElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        object? item = null;
        var view = sender.ItemsSourceView;
        if (view != null && args.Index >= 0 && args.Index < view.Count) item = view.GetAt(args.Index);
        item ??= (args.Element as FrameworkElement)?.DataContext;
        Prepare(args.Element, item);
        if (IsHeld(args.Element)) Annotate(args.Element, args.Index, view?.Count ?? 0);
    }

    private void OnElementClearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        Clear(args.Element);
        ClearAutomation(args.Element);
    }

    private void OnElementIndexChanged(ItemsRepeater sender, ItemsRepeaterElementIndexChangedEventArgs args)
    {
        if (IsHeld(args.Element)) Annotate(args.Element, args.NewIndex, sender.ItemsSourceView?.Count ?? 0);
    }

    protected override void KindChanged(DependencyObject container, DeltaSlot slot)
    {
        if (_repeater.ItemTemplate is not DataTemplateSelector selector || container is not ContentControl cc) return;
        if (selector is DeltaSlotTemplateSelector d) d.Reselect(cc, slot);
        else cc.ContentTemplate = selector.SelectTemplate(slot, cc);
    }

    /// <summary>ItemsRepeater has no list peer, so position and set size go on its elements.</summary>
    protected override void Flush()
    {
        var count = _repeater.ItemsSourceView?.Count ?? 0;
        foreach (var (element, _) in HeldContainers())
        {
            if (element is not UIElement ui) continue;
            var index = _repeater.GetElementIndex(ui);
            if (index >= 0) Annotate(element, index, count);
        }
    }

    private static void Annotate(DependencyObject element, int index, int count)
    {
        if (index < 0) return;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetPositionInSet(element, index + 1);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetSizeOfSet(element, count);
    }

    private static void ClearAutomation(DependencyObject element)
    {
        element.ClearValue(Microsoft.UI.Xaml.Automation.AutomationProperties.PositionInSetProperty);
        element.ClearValue(Microsoft.UI.Xaml.Automation.AutomationProperties.SizeOfSetProperty);
    }
}
