using System.Collections.Specialized;
using Xunit;
using static Latenighthack.DeltaList.Tests.DemoTestNative;

namespace Latenighthack.DeltaList.Tests;

/// <summary>Helpers shared by the native-backed tests. Everything here runs on the UI thread (inside Ui.Run).</summary>
internal static class NativeTest
{
    public static readonly MoveMode[] Modes = { MoveMode.Move, MoveMode.RemoveAdd };
    public static IEnumerable<object[]> ModeData() => Modes.Select(m => new object[] { m });

    public static long Live => dltest_live_leases();

    /// <summary>A random range move (any direction) of a list of n >= 2 items: (from, count, to) with to != from, to in [0, n - count].</summary>
    public static (int From, int Count, int To) RandomRangeMove(Random rng, int n, int maxCount)
    {
        var cnt = rng.Next(1, Math.Min(maxCount, n - 1) + 1);
        var from = rng.Next(n - cnt + 1);
        var to = rng.Next(n - cnt);
        if (to >= from) to++;
        return (from, cnt, to);
    }

    public static void Wait(Func<bool> condition, string what)
    {
        Assert.True(Ui.PumpUntil(condition, TimeSpan.FromSeconds(10)), "Timed out waiting for " + what);
    }

    /// <summary>Compact description of collection events: +i add, -i remove, i>j move, ~ reset.</summary>
    public static string Describe(NotifyCollectionChangedEventArgs e) => e.Action switch
    {
        NotifyCollectionChangedAction.Add => $"+{e.NewStartingIndex}",
        NotifyCollectionChangedAction.Remove => $"-{e.OldStartingIndex}",
        NotifyCollectionChangedAction.Move => $"{e.OldStartingIndex}>{e.NewStartingIndex}",
        NotifyCollectionChangedAction.Reset => "~",
        _ => e.Action.ToString(),
    };
}

/// <summary>
/// A DeltaCollection over a real scripted flat list. Keeps the scripted model, replays every collection event onto a
/// plain list, and checks after every delta that the replay equals the collection (same slot instances) and the model
/// (same keys), and that the native lease count equals the number of realized loaded slots.
/// </summary>
internal sealed class FlatHarness : IDisposable
{
    public readonly nint Ctl;
    public readonly NativeList Source;
    public readonly DeltaCollection C;
    public readonly List<object> Model = new();
    public readonly List<string> Events = new();
    public readonly List<DeltaSlot> Replay = new();
    public bool CheckKeys = true;
    private int _eventCount;
    private int _synced;

    public FlatHarness(nint ctl, nint list, MoveMode mode, IEnumerable<object>? model = null)
    {
        Ui.Thread.Drain();
        Ctl = ctl;
        if (model != null) Model.AddRange(model); else CheckKeys = false;
        Source = NativeList.FromOwnedHandle(list);
        C = new DeltaCollection(Source) { MoveMode = mode };
        C.CollectionChanged += OnChanged;
        NativeTest.Wait(() => _eventCount > 0, "the initial reload");
        _synced = _eventCount;
        Verify();
    }

    public static FlatHarness Ints(MoveMode mode, params long[] keys)
    {
        var (c, l) = FlatNew(keys);
        return new FlatHarness(c, l, mode, keys.Select(k => (object)k));
    }

    public static FlatHarness Strings(MoveMode mode, params string[] keys)
    {
        var (c, l) = FlatNewStrings(keys);
        return new FlatHarness(c, l, mode, keys.Cast<object>());
    }

    private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _eventCount++;
        Events.Add(NativeTest.Describe(e));
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                Assert.Single(e.NewItems!);
                Replay.Insert(e.NewStartingIndex, (DeltaSlot)e.NewItems![0]!);
                break;
            case NotifyCollectionChangedAction.Remove:
                Assert.Single(e.OldItems!);
                Assert.Same(e.OldItems![0], Replay[e.OldStartingIndex]);
                Replay.RemoveAt(e.OldStartingIndex);
                break;
            case NotifyCollectionChangedAction.Move:
                Assert.Single(e.NewItems!);
                Assert.Same(e.NewItems![0], Replay[e.OldStartingIndex]);
                var moved = Replay[e.OldStartingIndex];
                Replay.RemoveAt(e.OldStartingIndex);
                Replay.Insert(e.NewStartingIndex, moved);
                break;
            case NotifyCollectionChangedAction.Reset:
                Replay.Clear();
                Replay.AddRange(C);
                break;
            default: throw new InvalidOperationException(e.Action.ToString());
        }
    }

    /// <summary>The native lease count of this controller's list (dltest_ctl_live_leases).</summary>
    public long Live => dltest_ctl_live_leases(Ctl);
    public string[] TakeEvents() { var r = Events.ToArray(); Events.Clear(); return r; }

    private bool Matches()
    {
        if (Replay.Count != C.Count) return false;
        for (var i = 0; i < C.Count; i++) if (!ReferenceEquals(Replay[i], C[i])) return false;
        if (!CheckKeys) return true;
        if (Replay.Count != Model.Count) return false;
        for (var i = 0; i < C.Count; i++) if (!Equals(Replay[i].Key, Model[i])) return false;
        return true;
    }

    /// <summary>Waits for the delta of the operation just issued, then verifies everything.</summary>
    public void Sync()
    {
        NativeTest.Wait(() => _eventCount > _synced && Matches(), "a delta (model " + string.Join(",", Model) + ", replay " + string.Join(",", Replay.Select(s => s.Key)) + ")");
        _synced = _eventCount;
        Verify();
    }

    /// <summary>For deltas that raise no collection event (updates): waits for the queue to go quiet.</summary>
    public void Settle() { Ui.Thread.Settle(); Verify(); }

    public int ExpectedLeases() => C.Count(s => s.RealizeCount > 0 && s.IsLoaded);

    public void Verify()
    {
        Assert.Equal(C.Count, Replay.Count);
        for (var i = 0; i < C.Count; i++) Assert.Same(C[i], Replay[i]);
        if (CheckKeys)
        {
            Assert.Equal(Model.Count, C.Count);
            for (var i = 0; i < C.Count; i++)
            {
                Assert.Equal(Model[i], C[i].Key);
                Assert.True(C[i].IsLoaded);
                Assert.Equal(0, C[i].Kind);
            }
        }
        Assert.Equal(ExpectedLeases(), Live);
    }

    public void Realize(int index) => C.Realize(C[index]);
    public void Unrealize(int index) => C.Unrealize(C[index]);

    // ---- Scripted operations (each one delta; Sync waits for it) ---------------------------------------------

    public void Insert(int index, params long[] keys)
    {
        Model.InsertRange(index, keys.Select(k => (object)k));
        DemoTestNative.Insert(Ctl, index, keys);
        Sync();
    }

    public void InsertStrings(int index, params string[] keys)
    {
        Model.InsertRange(index, keys);
        DemoTestNative.InsertStrings(Ctl, index, keys);
        Sync();
    }

    public void Remove(int index, int n)
    {
        Model.RemoveRange(index, n);
        Check(dltest_flat_remove(Ctl, index, n), "remove");
        Sync();
    }

    public void Move(int from, int to)
    {
        var m = Model[from]; Model.RemoveAt(from); Model.Insert(to, m);
        Check(dltest_flat_move(Ctl, from, to), "move");
        Sync();
    }

    public void MoveRange(int from, int count, int to)
    {
        // `to` is the index of the first moved item after the block left `from`; forward (to > from) and backward ranges.
        Assert.InRange(to, 0, Model.Count - count);
        var chunk = Model.GetRange(from, count); Model.RemoveRange(from, count); Model.InsertRange(to, chunk);
        Check(dltest_flat_move_range(Ctl, from, count, to), "move_range");
        Sync();
    }

    /// <summary>Bumps the item's version. Raises no collection event, so this does not wait.</summary>
    public void UpdateNoWait(int index) => Check(dltest_flat_update(Ctl, index), "update");

    public void SetKeys(params long[] keys)
    {
        Model.Clear(); Model.AddRange(keys.Select(k => (object)k));
        DemoTestNative.Set(Ctl, keys);
        Sync();
    }

    public void ReloadKeys(params long[] keys)
    {
        Model.Clear(); Model.AddRange(keys.Select(k => (object)k));
        DemoTestNative.Reload(Ctl, keys);
        Sync();
    }

    public void Dispose()
    {
        C.Dispose();
        Source.Dispose();
        dltest_ctl_release(Ctl);
    }
}
