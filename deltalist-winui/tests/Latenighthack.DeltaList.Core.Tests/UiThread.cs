using System.Runtime.ExceptionServices;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Latenighthack.DeltaList.Tests;

/// <summary>
/// A dedicated long-lived "UI thread" with a queue-based dispatcher. The Kotlin debug binary aborts when a dl_
/// function runs off the thread that called dl_runtime_init, so every ABI call in a test goes through <see cref="Ui"/>.
/// </summary>
public sealed class UiThread : IUiDispatcher
{
    private readonly object _gate = new();
    private readonly Queue<Action> _queue = new();
    private readonly List<Exception> _unhandled = new();
    private readonly Thread _thread;

    public UiThread()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "DeltaList test UI thread" };
        _thread.Start();
    }

    public int ThreadId => _thread.ManagedThreadId;
    public bool HasThreadAccess => Environment.CurrentManagedThreadId == _thread.ManagedThreadId;

    /// <summary>Exceptions thrown by posted actions (they never unwind the pump).</summary>
    public IReadOnlyList<Exception> UnhandledExceptions
    {
        get { lock (_gate) return _unhandled.ToArray(); }
    }

    public void Post(Action action)
    {
        lock (_gate)
        {
            _queue.Enqueue(action);
            Monitor.PulseAll(_gate);
        }
    }

    private void Loop()
    {
        SynchronizationContext.SetSynchronizationContext(new UiSyncContext(this));
        while (true) Execute(Dequeue(Timeout.Infinite));
    }

    private Action? Dequeue(int timeoutMs)
    {
        var deadline = timeoutMs == Timeout.Infinite ? long.MaxValue : Environment.TickCount64 + timeoutMs;
        lock (_gate)
        {
            while (_queue.Count == 0)
            {
                if (timeoutMs == Timeout.Infinite) { Monitor.Wait(_gate); continue; }
                var remaining = deadline - Environment.TickCount64;
                if (remaining <= 0) return null;
                Monitor.Wait(_gate, (int)remaining);
            }
            return _queue.Dequeue();
        }
    }

    private long _executed;

    /// <summary>How many posted actions have run (lets a test wait for the queue to go quiet).</summary>
    public long ExecutedCount => Interlocked.Read(ref _executed);

    private void Execute(Action? action)
    {
        if (action == null) return;
        Interlocked.Increment(ref _executed);
        try { action(); }
        catch (Exception e) { lock (_gate) _unhandled.Add(e); }
    }

    /// <summary>Runs <paramref name="body"/> on the UI thread and waits; exceptions propagate. Inline when already on it.</summary>
    public T Run<T>(Func<T> body)
    {
        if (HasThreadAccess) return body();
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { tcs.SetResult(body()); }
            catch (Exception e) { tcs.SetException(e); }
        });
        return tcs.Task.GetAwaiter().GetResult();
    }

    public void Run(Action body) => Run<object?>(() => { body(); return null; });

    /// <summary>Runs an async body on the UI thread (continuations resume on it) and returns its task.</summary>
    public Task<T> RunAsync<T>(Func<Task<T>> body)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() => _ = Wrap());
        return tcs.Task;

        async Task Wrap()
        {
            try { tcs.SetResult(await body()); }
            catch (Exception e) { tcs.SetException(e); }
        }
    }

    public Task RunAsync(Func<Task> body) => RunAsync<object?>(async () => { await body(); return null; });

    /// <summary>
    /// Runs queued posts on the calling (UI) thread until <paramref name="condition"/> holds or the timeout elapses.
    /// Returns whether the condition held. Wakes at least every 10 ms to re-check it.
    /// </summary>
    public bool PumpUntil(Func<bool> condition, TimeSpan? timeout = null)
    {
        if (!HasThreadAccess) throw new InvalidOperationException("PumpUntil must run on the UI thread.");
        var deadline = Environment.TickCount64 + (long)(timeout ?? TimeSpan.FromSeconds(10)).TotalMilliseconds;
        while (true)
        {
            if (condition()) return true;
            var remaining = deadline - Environment.TickCount64;
            if (remaining <= 0) return false;
            Execute(Dequeue((int)Math.Min(remaining, 10)));
        }
    }

    /// <summary>Pumps until no post has run for <paramref name="quiet"/> (default 30 ms): for deltas with no observable effect.</summary>
    public void Settle(TimeSpan? quiet = null)
    {
        var q = quiet ?? TimeSpan.FromMilliseconds(30);
        while (true)
        {
            var before = ExecutedCount;
            PumpUntil(() => false, q);
            if (ExecutedCount == before) return;
        }
    }

    /// <summary>Runs every currently queued post, including ones they enqueue, on the UI thread.</summary>
    public void Drain()
    {
        if (!HasThreadAccess) throw new InvalidOperationException("Drain must run on the UI thread.");
        while (true)
        {
            Action? a;
            lock (_gate) a = _queue.Count > 0 ? _queue.Dequeue() : null;
            if (a == null) return;
            Execute(a);
        }
    }

    private sealed class UiSyncContext(UiThread ui) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => ui.Post(() => d(state));
        public override void Send(SendOrPostCallback d, object? state) => ui.Run(() => d(state));
    }
}

/// <summary>The process-wide UI thread; the runtime is initialized on it once (through the configured library name).</summary>
public static class Ui
{
    private static readonly Lazy<UiThread> Instance = new(() =>
    {
        var ui = new UiThread();
        ui.Run(() => DeltaListRuntime.Initialize(ui));
        return ui;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    public static UiThread Thread => Instance.Value;
    public static void Run(Action body) => Thread.Run(body);
    public static T Run<T>(Func<T> body) => Thread.Run(body);
    public static Task RunAsync(Func<Task> body) => Thread.RunAsync(body);
    public static Task<T> RunAsync<T>(Func<Task<T>> body) => Thread.RunAsync(body);
    public static bool PumpUntil(Func<bool> condition, TimeSpan? timeout = null) => Thread.PumpUntil(condition, timeout);
}

/// <summary>Shared by every test class: [Collection(NativeCollection.Name)] and take a NativeFixture.</summary>
public sealed class NativeFixture
{
    public NativeFixture() { _ = Ui.Thread; }
    public UiThread UiThread => Ui.Thread;
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NativeCollection : ICollectionFixture<NativeFixture>
{
    public const string Name = "Native";
}
