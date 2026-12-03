@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi

import cnames.structs.dl_error_s
import cnames.structs.dl_lease_s
import cnames.structs.dl_list_s
import cnames.structs.dl_view_s
import com.latenighthack.deltalist.Change
import com.latenighthack.deltalist.Delta
import com.latenighthack.deltalist.DeltaList
import com.latenighthack.deltalist.SoftList
import com.latenighthack.deltalist.SoftValue
import com.latenighthack.deltalist.Stable
import com.latenighthack.deltalist.acquireItemOrGet
import com.latenighthack.deltalist.isLoadedAt
import com.latenighthack.deltalist.nativeabi.c.dl_list_callbacks
import com.latenighthack.deltalist.nativeabi.c.dl_value
import kotlinx.cinterop.COpaquePointer
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.invoke
import kotlinx.cinterop.pointed
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.Runnable
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlin.coroutines.CoroutineContext
import kotlin.experimental.ExperimentalNativeApi

/**
 * A [DeltaList] prepared for a desktop host. The host gets it as a `dl_list*` ([toHandle]) and collects it with
 * `dl_list_collect`; every collection is an independent collection of the cold flow.
 */
public class DesktopList<T> internal constructor(
    internal val source: DeltaList<Any?>,
    internal val kindOf: (Any?) -> Int,
    internal val keyOf: ((Any?) -> Any)?,
)

/**
 * @param kind the row kind the host switches on (basekit passes its child-type index).
 * @param key a nominal key per item. Without it the key is the item's own [Stable.stableId] when it is [Stable]
 * (e.g. `withStableIds()` output), otherwise a session-stable id the view assigns: it follows the item through moves
 * and is new for every item after a reload. See [writeViewKey] for how key values map to `dl_value`.
 */
@Suppress("UNCHECKED_CAST")
public fun <T> DeltaList<T>.forDesktop(
    kind: (T) -> Int = { 0 },
    key: ((T) -> Any)? = null,
): DesktopList<T> = DesktopList(
    source = this as DeltaList<Any?>,
    kindOf = { kind(it as T) },
    keyOf = key?.let { k -> { item: Any? -> k(item as T) } },
)

/** Gives a `dl_list*` to the host. The host releases it once with `dl_list_release`. */
public fun DesktopList<*>.toHandle(): CPointer<dl_list_s> = Handles.create(HandleKind.List, this)

/** A snapshot position: [snapshot] is the snapshot to read, [index] the position in it. */
internal class SlotRef(val snapshot: SoftList<Any?>, val index: Int)

/** The host's callbacks, copied out of the host's struct at collect time. */
internal class CopiedCallbacks(c: dl_list_callbacks) {
    val begin = c.begin
    val reload = c.reload
    val insert = c.insert
    val remove = c.remove
    val move = c.move
    val update = c.update
    val end = c.end
    val failed = c.failed
}

/** Starts the collection body on the next turn of the host's loop, so callbacks never run inside dl_list_collect. */
internal object PostingDispatcher : CoroutineDispatcher() {
    override fun isDispatchNeeded(context: CoroutineContext): Boolean = true
    override fun dispatch(context: CoroutineContext, block: Runnable) = DesktopDispatchers.Main.dispatch(context, block)
}

/**
 * One collection of a [DesktopList]. All access is on the UI thread.
 *
 * Extension points: T04 registers leases in [tracked] and reads through [slotRef]; T05's sectioned view mirrors this
 * class with one [RunningCoordinates] per section plus one for the sections.
 */
internal class DesktopView(
    private val list: DesktopList<*>,
    private val callbacks: CopiedCallbacks,
    private val ctx: COpaquePointer?,
) : HandleOwner, LeaseOwner {
    private val scope = CoroutineScope(SupervisorJob())
    private var job: Job? = null

    internal val coords = RunningCoordinates()
    private var current: SoftList<Any?>? = null
    private var previous: SoftList<Any?>? = null

    override var released = false
        private set
    var failedState = false
        private set

    /** Leases the view must release when it is released. */
    override val tracked: MutableSet<TrackedLease> = LinkedHashSet()

    private val stopped: Boolean get() = released || failedState

    fun start() {
        job = scope.launch(PostingDispatcher) {
            try {
                withContext(DesktopDispatchers.Main) {
                    list.source.collect { delta -> if (!stopped) deliver(delta) }
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (t: Throwable) {
                fail(t)
            }
        }
    }

    private fun deliver(delta: Delta<Any?>) {
        val newSnapshot = delta.items
        val steps = coords.plan(delta.change, newSnapshot.size)
        val old = current
        // Not invoking the host before the snapshot swap: reads inside any callback see the new snapshot.
        current = newSnapshot
        // First delivery, a Reload, or a change that does not fit the previous emission: the host's list is the new
        // snapshot from `begin` on. Otherwise the host's list is the old one until each step is applied.
        if (steps == null) {
            coords.reload(newSnapshot.size)
            previous = null
        } else {
            previous = old
        }
        callbacks.begin?.invoke(ctx)
        if (stopped) return finishDelta(abandoned = true)
        if (steps == null) {
            callbacks.reload?.invoke(ctx, newSnapshot.size.toLong())
        } else {
            for (step in steps) {
                if (stopped) return finishDelta(abandoned = true)
                coords.apply(step)
                when (step) {
                    is Step.Insert -> callbacks.insert?.invoke(ctx, step.index.toLong(), step.count.toLong())
                    is Step.Remove -> callbacks.remove?.invoke(ctx, step.index.toLong(), step.count.toLong())
                    is Step.Move -> callbacks.move?.invoke(ctx, step.from.toLong(), step.to.toLong())
                    is Step.Update -> callbacks.update?.invoke(ctx, step.index.toLong(), step.count.toLong())
                }
            }
        }
        if (stopped) return finishDelta(abandoned = true)
        finishDelta(abandoned = false)
        callbacks.end?.invoke(ctx)
    }

    private fun finishDelta(abandoned: Boolean) {
        if (abandoned) coords.abandon() else coords.finish()
        previous = null
    }

    /** Routes a source or mapper failure to `failed` once, and stops the collection. */
    fun fail(t: Throwable) {
        if (stopped) return
        failedState = true
        job?.cancel()
        coords.abandon()
        previous = null
        DesktopRuntime.unhandledHandler("dl_view", t)
        callbacks.failed?.invoke(ctx, errorHandle(t))
    }

    override fun onRelease() {
        released = true
        job?.cancel()
        job = null
        val toRelease = tracked.toList()
        tracked.clear()
        for (lease in toRelease) {
            try { lease.releaseTracked() } catch (t: Throwable) { DesktopRuntime.unhandledHandler("dl_view_release", t) }
        }
        current = null
        previous = null
    }

    // ---- reading ----

    fun count(): Long = if (released) 0 else (if (current == null) 0 else coords.size.toLong())

    /** The snapshot and index holding the item the host sees at running [index], or null when out of range. */
    fun slotRef(index: Long): SlotRef? {
        if (released) return null
        val ref = coords.refAt(index) ?: return null
        val snapshot = (if (ref >= 0) current else previous) ?: return null
        val at = if (ref >= 0) ref else -ref - 1
        return if (at < snapshot.size) SlotRef(snapshot, at) else null
    }

    /** True when the slot is loaded; never maps a lazily mapped row, pins or requests. */
    fun isLoaded(index: Long): Boolean {
        val slot = slotRef(index) ?: return false
        return Delta(slot.snapshot, Change.Reload).isLoadedAt(slot.index)
    }

    /**
     * Pins the item at running [index] and returns an owned `dl_lease*`, or null when it is not loaded, out of range, or
     * a row being removed whose snapshot no longer holds it. Never requests a page.
     */
    fun acquire(index: Long): CPointer<dl_lease_s>? {
        val slot = slotRef(index) ?: return null
        return try {
            val lease = slot.snapshot.acquireItemOrGet(slot.index) ?: return null
            DesktopLease.create(this, lease)
        } catch (t: Throwable) {
            fail(t)
            null
        }
    }

    /** `SoftValue.NotLoaded.request()` for the slot at running [index]; does nothing for a loaded slot. Never acquires. */
    fun request(index: Long) {
        if (stopped) return
        val slot = slotRef(index) ?: return
        try {
            if (Delta(slot.snapshot, Change.Reload).isLoadedAt(slot.index)) return
            deferringDelivery { (slot.snapshot.softGet(slot.index) as? SoftValue.NotLoaded)?.request() }
        } catch (t: Throwable) {
            fail(t)
        }
    }

    /** Requests every unloaded position in the inclusive range, clamped to the list. Stateless, like React's. */
    fun visibleRange(first: Long, last: Long) {
        val size = coords.size.toLong()
        if (released || size == 0L || last < first) return
        val from = maxOf(first, 0L)
        val to = minOf(last, size - 1)
        var i = from
        while (i <= to) {
            request(i)
            i++
        }
    }

    /** The loaded item at running [index], or null (not loaded, out of range). A throwing source is routed to `failed`. */
    fun itemAt(index: Long): Any? {
        val slot = slotRef(index) ?: return null
        return (slot.snapshot.softGet(slot.index) as? SoftValue.Present)?.value
    }

    fun kind(index: Long): Int {
        if (!isLoaded(index)) return -1
        return try {
            val item = itemAt(index) ?: return -1
            list.kindOf(item)
        } catch (t: Throwable) {
            fail(t)
            -1
        }
    }

    /** The key of the item at running [index] as a Kotlin value, or null when the slot is not loaded. */
    fun keyAt(index: Long): Any? {
        if (!isLoaded(index)) return null
        return try {
            val item = itemAt(index) ?: return null
            list.keyOf?.invoke(item) ?: (item as? Stable)?.stableId ?: coords.tokenAt(index)
        } catch (t: Throwable) {
            fail(t)
            null
        }
    }
}

/**
 * Writes the key of row [index] of [view] into [out].
 *
 * Which key: the `key` function's value if the list has one, else the item's own `Stable.stableId` if it is
 * [Stable], else a session-stable id the view synthesizes. A slot that is not loaded, an index out of range and a
 * throwing `key` function (which also fails the view) write DL_NULL.
 *
 * How it crosses: Byte/Short/Int/Long and their unsigned counterparts become DL_INT; String becomes DL_STRING; Char
 * and enums (by name) become DL_STRING; any other type (Double, Boolean, UUID, data classes, ...) becomes DL_STRING of
 * its `toString()`. A key's DL_STRING form must be unique among the list's rows, as the key itself must.
 */
internal fun writeViewKey(view: DesktopView, index: Long, out: CPointer<dl_value>) = writeKey(view.keyAt(index), out)

/** The key-to-`dl_value` mapping documented on [writeViewKey]; null writes DL_NULL. */
internal fun writeKey(key: Any?, out: CPointer<dl_value>) {
    when (key) {
        null -> out.setNull()
        is Long -> out.setInt(key)
        is Int -> out.setInt(key.toLong())
        is Short -> out.setInt(key.toLong())
        is Byte -> out.setInt(key.toLong())
        is UInt -> out.setInt(key.toLong())
        is UShort -> out.setInt(key.toLong())
        is UByte -> out.setInt(key.toLong())
        is ULong -> out.setInt(key.toLong())
        is String -> out.setString(key)
        is Char -> out.setString(key.toString())
        is Enum<*> -> out.setString(key.name)
        else -> out.setString(key.toString())
    }
}

private fun viewOf(view: CPointer<dl_view_s>?): DesktopView? = Handles.get(view, HandleKind.View)

@CName("dl_list_collect")
public fun dl_list_collect(
    list: CPointer<dl_list_s>?,
    callbacks: CPointer<dl_list_callbacks>?,
    ctx: COpaquePointer?,
): CPointer<dl_view_s>? = exported("dl_list_collect", null) {
    val desktopList = Handles.get<DesktopList<*>>(list, HandleKind.List) ?: return@exported null
    if (callbacks == null) return@exported null
    val view = DesktopView(desktopList, CopiedCallbacks(callbacks.pointed), ctx)
    val handle = Handles.create<dl_view_s>(HandleKind.View, view)
    view.start()
    handle
}

@CName("dl_view_release")
public fun dl_view_release(view: CPointer<dl_view_s>?) {
    exported("dl_view_release", Unit) { Handles.release(view, "dl_view_release") }
}

@CName("dl_list_release")
public fun dl_list_release(list: CPointer<dl_list_s>?) {
    exported("dl_list_release", Unit) { Handles.release(list, "dl_list_release") }
}

@CName("dl_view_count")
public fun dl_view_count(view: CPointer<dl_view_s>?): Long =
    exported("dl_view_count", 0L) { viewOf(view)?.count() ?: 0L }

/** Returns a `dl_slot`: 0 DL_SLOT_LOADED, 1 DL_SLOT_NOT_LOADED (also for an index out of range). */
@CName("dl_view_slot")
public fun dl_view_slot(view: CPointer<dl_view_s>?, index: Long): Int =
    exported("dl_view_slot", 1) { if (viewOf(view)?.isLoaded(index) == true) 0 else 1 }

@CName("dl_view_kind")
public fun dl_view_kind(view: CPointer<dl_view_s>?, index: Long): Int =
    exported("dl_view_kind", -1) { viewOf(view)?.kind(index) ?: -1 }

// The exported key function (name and shape pending the owner's answer to Q2). All behavior is in writeViewKey.
@CName("dl_view_key_into")
public fun dl_view_key_into(view: CPointer<dl_view_s>?, index: Long, out: CPointer<dl_value>?) {
    exported("dl_view_key_into", Unit) {
        if (out == null) return@exported
        val v = viewOf(view)
        if (v == null) out.setNull() else writeViewKey(v, index, out)
    }
}

/** Pins the item at running [index]; NULL when not loaded or out of range. Never requests a page. */
@CName("dl_view_acquire")
public fun dl_view_acquire(view: CPointer<dl_view_s>?, index: Long): CPointer<dl_lease_s>? =
    exported("dl_view_acquire", null) { viewOf(view)?.acquire(index) }

@CName("dl_view_request")
public fun dl_view_request(view: CPointer<dl_view_s>?, index: Long) {
    exported("dl_view_request", Unit) { viewOf(view)?.request(index) }
}

@CName("dl_view_visible_range")
public fun dl_view_visible_range(view: CPointer<dl_view_s>?, first: Long, last: Long) {
    exported("dl_view_visible_range", Unit) { viewOf(view)?.visibleRange(first, last) }
}
