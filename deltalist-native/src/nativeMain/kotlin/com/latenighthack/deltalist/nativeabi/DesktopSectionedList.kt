@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi

import cnames.structs.dl_slist_s
import cnames.structs.dl_sview_s
import cnames.structs.dl_lease_s
import com.latenighthack.deltalist.Change
import com.latenighthack.deltalist.Delta
import com.latenighthack.deltalist.ItemLease
import com.latenighthack.deltalist.acquireItemOrGet
import com.latenighthack.deltalist.isLoadedAt
import com.latenighthack.deltalist.Mutation
import com.latenighthack.deltalist.Section
import com.latenighthack.deltalist.SectionMutation
import com.latenighthack.deltalist.SectionedChange
import com.latenighthack.deltalist.SectionedDelta
import com.latenighthack.deltalist.SectionedDeltaList
import com.latenighthack.deltalist.SectionedIds
import com.latenighthack.deltalist.SectionedStableIds
import com.latenighthack.deltalist.SoftValue
import com.latenighthack.deltalist.getLoadedItemCountAt
import com.latenighthack.deltalist.nativeabi.c.dl_sectioned_callbacks
import com.latenighthack.deltalist.nativeabi.c.dl_value
import kotlinx.cinterop.COpaquePointer
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.invoke
import kotlinx.cinterop.pointed
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlin.experimental.ExperimentalNativeApi

/**
 * A [SectionedDeltaList] prepared for a desktop host. The host gets it as a `dl_slist*` ([toHandle]) and collects it
 * with `dl_sectioned_collect`; every collection is an independent collection of the cold flow.
 */
public class DesktopSectionedList<S, T> internal constructor(
    internal val source: SectionedDeltaList<Any?, Any?>,
    internal val kindOf: (Any?) -> Int,
    internal val headerKindOf: (Any?) -> Int,
)

/**
 * @param kind the row kind the host switches on for items.
 * @param headerKind the kind the host switches on for section headers.
 * Section and item keys are not configurable: they are [SectionedStableIds] ids (see `dl_sview_section_key`).
 */
@Suppress("UNCHECKED_CAST")
public fun <S, T> SectionedDeltaList<S, T>.forDesktop(
    kind: (T) -> Int = { 0 },
    headerKind: (S) -> Int = { 0 },
): DesktopSectionedList<S, T> = DesktopSectionedList(
    source = this as SectionedDeltaList<Any?, Any?>,
    kindOf = { kind(it as T) },
    headerKindOf = { headerKind(it as S) },
)

/** Gives a `dl_slist*` to the host. The host releases it once with `dl_slist_release`. */
public fun DesktopSectionedList<*, *>.toHandle(): CPointer<dl_slist_s> = Handles.create(HandleKind.SectionedList, this)

/** The host's callbacks, copied out of the host's struct at collect time. */
internal class CopiedSectionedCallbacks(c: dl_sectioned_callbacks) {
    val begin = c.begin
    val reload = c.reload
    val sectionsInserted = c.sections_inserted
    val sectionsRemoved = c.sections_removed
    val sectionMoved = c.section_moved
    val sectionUpdated = c.section_updated
    val items = c.items
    val end = c.end
    val failed = c.failed
}

/** Values of `dl_items_op`. */
internal object ItemsOp {
    const val INSERT = 0
    const val REMOVE = 1
    const val MOVE = 2
    const val UPDATE = 3
}

/** One section as the host has it: the running coordinates of its items, and how many of them it shows. */
private class SectionState(val items: RunningCoordinates, var visible: Int)

/** A section of the new ([isNew]) or the previous snapshot, by index. */
internal class SectionLoc(val isNew: Boolean, val index: Int)

/** How a delta is delivered, decided before the host hears anything. */
private sealed class Plan {
    object Reload : Plan()
    class Sections(val steps: List<Step>, val staged: Map<Long, SectionState>) : Plan()
    class Items(val section: Int, val state: SectionState, val steps: List<Step>) : Plan()
    /** The section's rows changed in a way its visible rows cannot express as steps. */
    class Refresh(val section: Int) : Plan()
}

/**
 * One collection of a [DesktopSectionedList]. All access is on the UI thread.
 *
 * Coordinates: one [RunningCoordinates] for the sections, and one per section (keyed by the section's token, so it
 * follows the section through moves) for its items. The item coordinates track every position of the section's
 * [SoftList]; the host sees only the contiguous loaded prefix, whose length is [SectionState.visible].
 *
 * Extension points for leases and requests: [tracked] (released with the view, as in [DesktopView]), [itemSlotRef]
 * (the snapshot list and index of a running item) and [headerAt] (the header of a running section).
 */
internal class DesktopSectionedView(
    private val list: DesktopSectionedList<*, *>,
    private val callbacks: CopiedSectionedCallbacks,
    private val ctx: COpaquePointer?,
) : HandleOwner, LeaseOwner {
    private val scope = CoroutineScope(SupervisorJob())
    private var job: Job? = null

    private val sections = RunningCoordinates()
    private val states = HashMap<Long, SectionState>()
    private val stableIds = SectionedStableIds()

    private var current: List<Section<Any?, Any?>>? = null
    private var previous: List<Section<Any?, Any?>>? = null
    private var ids: SectionedIds? = null
    private var previousIds: SectionedIds? = null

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

    // ---- delivery ----

    private fun prefixOf(section: Section<*, *>): Int =
        SectionedDelta(listOf(section), SectionedChange.Reload).getLoadedItemCountAt(0)

    private fun newState(section: Section<*, *>) =
        SectionState(RunningCoordinates().also { it.reload(section.items.size) }, prefixOf(section))

    private fun reloadAll(new: List<Section<Any?, Any?>>) {
        sections.reload(new.size)
        states.clear()
        for (i in new.indices) states[sections.tokenAt(i.toLong())!!] = newState(new[i])
    }

    private fun plan(delta: SectionedDelta<Any?, Any?>): Plan {
        val new = delta.sections
        if (!sections.hasBaseline) return Plan.Reload
        return when (val change = delta.change) {
            is SectionedChange.Reload -> Plan.Reload
            is SectionedChange.Sections -> planSections(change, new)
            is SectionedChange.Items -> planItems(change, new)
        }
    }

    private fun planSections(change: SectionedChange.Sections, new: List<Section<Any?, Any?>>): Plan {
        val mutations = change.mutations.map {
            when (it) {
                is SectionMutation.Insert -> Mutation.Insert(it.index, it.count)
                is SectionMutation.Remove -> Mutation.Remove(it.index, it.count)
                is SectionMutation.Move -> Mutation.Move(it.fromIndex, it.toIndex, 1)
                is SectionMutation.Update -> Mutation.Update(it.index, 1)
            }
        }
        val steps = sections.plan(Change.Mutations(mutations), new.size) ?: return Plan.Reload
        // The final order of the sections, to find each one's state and to check that no survivor's rows changed.
        val order = ArrayList<Long>(sections.size)
        for (i in 0 until sections.size) order.add(sections.tokenAt(i.toLong())!!)
        for (step in steps) {
            when (step) {
                is Step.Insert -> for (k in 0 until step.count) order.add(step.index + k, step.tokens[k])
                is Step.Remove -> repeat(step.count) { order.removeAt(step.index) }
                is Step.Move -> order.add(step.to, order.removeAt(step.from))
                is Step.Update -> {}
            }
        }
        val staged = HashMap<Long, SectionState>()
        for (i in order.indices) {
            val existing = states[order[i]]
            if (existing == null) {
                staged[order[i]] = newState(new[i])
            } else if (existing.items.size != new[i].items.size || existing.visible != prefixOf(new[i])) {
                return Plan.Reload
            }
        }
        return Plan.Sections(steps, staged)
    }

    private fun planItems(change: SectionedChange.Items, new: List<Section<Any?, Any?>>): Plan {
        val s = change.section
        if (s < 0 || s >= new.size || new.size != sections.size) return Plan.Reload
        val state = states[sections.tokenAt(s.toLong())!!] ?: return Plan.Reload
        val steps = state.items.plan(Change.Mutations(change.mutations), new[s].items.size) ?: return Plan.Reload
        // What the host sees is the prefix. Steps apply to it only while they stay inside it and end on the new prefix.
        var count = state.visible
        for (step in steps) {
            val fits = when (step) {
                is Step.Insert -> (step.index <= count).also { count += step.count }
                is Step.Remove -> (step.index + step.count <= count).also { count -= step.count }
                is Step.Update -> step.index + step.count <= count
                is Step.Move -> step.from < count && step.to < count
            }
            if (!fits) return refresh(s, state, new)
        }
        return if (count == prefixOf(new[s])) Plan.Items(s, state, steps) else refresh(s, state, new)
    }

    private fun refresh(s: Int, state: SectionState, new: List<Section<Any?, Any?>>): Plan {
        state.items.reload(new[s].items.size)
        state.visible = prefixOf(new[s])
        return Plan.Refresh(s)
    }

    private fun deliver(delta: SectionedDelta<Any?, Any?>) {
        val new = delta.sections
        val newIds = stableIds.apply(delta)
        val oldIds = ids
        val old = current
        val plan = plan(delta)
        current = new
        ids = newIds
        if (plan is Plan.Reload) {
            reloadAll(new)
            previous = null
            previousIds = null
        } else {
            previous = old
            previousIds = oldIds
        }
        callbacks.begin?.invoke(ctx)
        if (stopped) return finishDelta(abandoned = true)
        when (plan) {
            is Plan.Reload -> callbacks.reload?.invoke(ctx)
            is Plan.Refresh -> callbacks.sectionUpdated?.invoke(ctx, plan.section.toLong())
            is Plan.Sections -> {
                states.putAll(plan.staged)
                for (step in plan.steps) {
                    if (stopped) return finishDelta(abandoned = true)
                    sections.apply(step)
                    when (step) {
                        is Step.Insert -> callbacks.sectionsInserted?.invoke(ctx, step.index.toLong(), step.count.toLong())
                        is Step.Remove -> callbacks.sectionsRemoved?.invoke(ctx, step.index.toLong(), step.count.toLong())
                        is Step.Move -> callbacks.sectionMoved?.invoke(ctx, step.from.toLong(), step.to.toLong())
                        is Step.Update -> callbacks.sectionUpdated?.invoke(ctx, step.index.toLong())
                    }
                }
            }
            is Plan.Items -> {
                val s = plan.section.toLong()
                for (step in plan.steps) {
                    if (stopped) return finishDelta(abandoned = true)
                    plan.state.items.apply(step)
                    when (step) {
                        is Step.Insert -> {
                            plan.state.visible += step.count
                            callbacks.items?.invoke(ctx, s, ItemsOp.INSERT, step.index.toLong(), step.count.toLong())
                        }
                        is Step.Remove -> {
                            plan.state.visible -= step.count
                            callbacks.items?.invoke(ctx, s, ItemsOp.REMOVE, step.index.toLong(), step.count.toLong())
                        }
                        is Step.Move -> callbacks.items?.invoke(ctx, s, ItemsOp.MOVE, step.from.toLong(), step.to.toLong())
                        is Step.Update -> callbacks.items?.invoke(ctx, s, ItemsOp.UPDATE, step.index.toLong(), step.count.toLong())
                    }
                }
            }
        }
        if (stopped) return finishDelta(abandoned = true)
        finishDelta(abandoned = false)
        callbacks.end?.invoke(ctx)
    }

    private fun finishDelta(abandoned: Boolean) {
        if (abandoned) {
            sections.abandon()
            for (state in states.values) state.items.abandon()
        } else {
            sections.finish()
            for (state in states.values) state.items.finish()
            val live = HashSet<Long>()
            for (i in 0 until sections.size) live.add(sections.tokenAt(i.toLong())!!)
            states.keys.retainAll(live)
        }
        previous = null
        previousIds = null
    }

    /** Routes a source or mapper failure to `failed` once, and stops the collection. */
    fun fail(t: Throwable) {
        if (stopped) return
        failedState = true
        job?.cancel()
        sections.abandon()
        for (state in states.values) state.items.abandon()
        previous = null
        previousIds = null
        DesktopRuntime.unhandledHandler("dl_sview", t)
        callbacks.failed?.invoke(ctx, errorHandle(t))
    }

    override fun onRelease() {
        released = true
        job?.cancel()
        job = null
        val toRelease = tracked.toList()
        tracked.clear()
        for (lease in toRelease) {
            try { lease.releaseTracked() } catch (t: Throwable) { DesktopRuntime.unhandledHandler("dl_sview_release", t) }
        }
        current = null
        previous = null
        ids = null
        previousIds = null
        states.clear()
    }

    // ---- reading ----

    fun sectionCount(): Long = if (released || current == null) 0 else sections.size.toLong()

    /** Where the section the host has at running [section] lives, or null when out of range. */
    private fun sectionLoc(section: Long): SectionLoc? {
        if (released) return null
        val ref = sections.refAt(section) ?: return null
        val isNew = ref >= 0
        val index = if (isNew) ref else -ref - 1
        val snapshot = (if (isNew) current else previous) ?: return null
        return if (index < snapshot.size) SectionLoc(isNew, index) else null
    }

    private fun sectionsOf(loc: SectionLoc) = if (loc.isNew) current!! else previous!!
    private fun idsOf(isNew: Boolean) = if (isNew) ids else previousIds

    /** The header of the section at running [section], or null when out of range. */
    fun headerAt(section: Long): Any? {
        val loc = sectionLoc(section) ?: return null
        return sectionsOf(loc)[loc.index].header
    }

    fun headerKind(section: Long): Int {
        if (sectionLoc(section) == null) return -1
        return try {
            list.headerKindOf(headerAt(section))
        } catch (t: Throwable) {
            fail(t)
            -1
        }
    }

    fun sectionKey(section: Long): Any? {
        val loc = sectionLoc(section) ?: return null
        return idsOf(loc.isNew)?.sectionId(loc.index)
    }

    /** The number of rows the host shows in running [section]: its contiguous loaded prefix. */
    fun itemCount(section: Long): Long {
        if (released) return 0
        val token = sections.tokenAt(section) ?: return 0
        return (states[token]?.visible ?: 0).toLong()
    }

    /** Where the item the host has at running ([section], [index]) lives. */
    private class ItemLoc(val isNew: Boolean, val section: Int, val item: Int)

    private fun itemLoc(section: Long, index: Long, limit: Long = itemCount(section)): ItemLoc? {
        if (index < 0 || index >= limit) return null
        val loc = sectionLoc(section) ?: return null
        val state = states[sections.tokenAt(section) ?: return null] ?: return null
        val ref = state.items.refAt(index) ?: return null
        // A running item of a section that is in the new snapshot is in the new one, or in the previous one when this
        // delta removes it; a section this delta removes is read through the previous snapshot.
        val isNew = loc.isNew && ref >= 0
        val item = if (ref >= 0) ref else -ref - 1
        val items = sectionsOf(SectionLoc(isNew, loc.index)).getOrNull(loc.index)?.items ?: return null
        return if (item < items.size) ItemLoc(isNew, loc.index, item) else null
    }

    /** The snapshot list and index of the item at running ([section], [index]), or null when it is not shown. */
    fun itemSlotRef(section: Long, index: Long): SlotRef? {
        val loc = itemLoc(section, index) ?: return null
        return SlotRef(sectionsOf(SectionLoc(loc.isNew, loc.section))[loc.section].items, loc.item)
    }

    /**
     * Pins the item at running ([section], [index]) as an owned `dl_lease*`; null when it is outside the loaded prefix
     * or not loaded. Never requests a page.
     */
    fun acquireItem(section: Long, index: Long): CPointer<dl_lease_s>? {
        val slot = itemSlotRef(section, index) ?: return null
        return try {
            val lease = slot.snapshot.acquireItemOrGet(slot.index) ?: return null
            DesktopLease.create(this, lease)
        } catch (t: Throwable) {
            fail(t)
            null
        }
    }

    /** Leases the running header of [section] (a plain value, so the lease's release does nothing). */
    fun acquireHeader(section: Long): CPointer<dl_lease_s>? {
        if (stopped || sectionLoc(section) == null) return null
        val header = headerAt(section) ?: return null
        return DesktopLease.create(this, ItemLease(header) {})
    }

    /**
     * `SoftValue.NotLoaded.request()` for an unloaded position of [section] (the next page is at `item_count`);
     * does nothing for a loaded position. Never acquires.
     */
    fun requestItem(section: Long, index: Long) {
        if (stopped) return
        val token = sections.tokenAt(section) ?: return
        val size = states[token]?.items?.size?.toLong() ?: return
        val loc = itemLoc(section, index, size) ?: return
        try {
            val items = sectionsOf(SectionLoc(loc.isNew, loc.section))[loc.section].items
            if (Delta(items, Change.Reload).isLoadedAt(loc.item)) return
            deferringDelivery { (items.softGet(loc.item) as? SoftValue.NotLoaded)?.request() }
        } catch (t: Throwable) {
            fail(t)
        }
    }

    fun isLoaded(section: Long, index: Long): Boolean = itemLoc(section, index) != null

    /** The loaded item at running ([section], [index]), or null. */
    fun itemAt(section: Long, index: Long): Any? {
        val slot = itemSlotRef(section, index) ?: return null
        return (slot.snapshot.softGet(slot.index) as? SoftValue.Present)?.value
    }

    fun itemKind(section: Long, index: Long): Int {
        return try {
            list.kindOf(itemAt(section, index) ?: return -1)
        } catch (t: Throwable) {
            fail(t)
            -1
        }
    }

    fun itemKey(section: Long, index: Long): Any? {
        val loc = itemLoc(section, index) ?: return null
        return idsOf(loc.isNew)?.itemId(loc.section, loc.item)
    }
}

private fun sviewOf(view: CPointer<dl_sview_s>?): DesktopSectionedView? = Handles.get(view, HandleKind.SectionedView)

@CName("dl_sectioned_collect")
public fun dl_sectioned_collect(
    list: CPointer<dl_slist_s>?,
    callbacks: CPointer<dl_sectioned_callbacks>?,
    ctx: COpaquePointer?,
): CPointer<dl_sview_s>? = exported("dl_sectioned_collect", null) {
    val sectioned = Handles.get<DesktopSectionedList<*, *>>(list, HandleKind.SectionedList) ?: return@exported null
    if (callbacks == null) return@exported null
    val view = DesktopSectionedView(sectioned, CopiedSectionedCallbacks(callbacks.pointed), ctx)
    val handle = Handles.create<dl_sview_s>(HandleKind.SectionedView, view)
    view.start()
    handle
}

@CName("dl_sview_release")
public fun dl_sview_release(view: CPointer<dl_sview_s>?) {
    exported("dl_sview_release", Unit) { Handles.release(view, "dl_sview_release") }
}

@CName("dl_slist_release")
public fun dl_slist_release(list: CPointer<dl_slist_s>?) {
    exported("dl_slist_release", Unit) { Handles.release(list, "dl_slist_release") }
}

@CName("dl_sview_section_count")
public fun dl_sview_section_count(view: CPointer<dl_sview_s>?): Long =
    exported("dl_sview_section_count", 0L) { sviewOf(view)?.sectionCount() ?: 0L }

// The exported key functions keep their logic in internal functions: the owner may still rename the export.
internal fun writeSectionKey(view: DesktopSectionedView, section: Long, out: CPointer<dl_value>) =
    writeKey(view.sectionKey(section), out)

internal fun writeSectionedItemKey(view: DesktopSectionedView, section: Long, index: Long, out: CPointer<dl_value>) =
    writeKey(view.itemKey(section, index), out)

@CName("dl_sview_section_key_into")
public fun dl_sview_section_key_into(view: CPointer<dl_sview_s>?, section: Long, out: CPointer<dl_value>?) {
    exported("dl_sview_section_key_into", Unit) {
        if (out == null) return@exported
        val v = sviewOf(view)
        if (v == null) out.setNull() else writeSectionKey(v, section, out)
    }
}

@CName("dl_sview_header_kind")
public fun dl_sview_header_kind(view: CPointer<dl_sview_s>?, section: Long): Int =
    exported("dl_sview_header_kind", -1) { sviewOf(view)?.headerKind(section) ?: -1 }

@CName("dl_sview_item_count")
public fun dl_sview_item_count(view: CPointer<dl_sview_s>?, section: Long): Long =
    exported("dl_sview_item_count", 0L) { sviewOf(view)?.itemCount(section) ?: 0L }

/** Returns a `dl_slot`: 0 DL_SLOT_LOADED (inside the loaded prefix), 1 DL_SLOT_NOT_LOADED. */
@CName("dl_sview_item_slot")
public fun dl_sview_item_slot(view: CPointer<dl_sview_s>?, section: Long, index: Long): Int =
    exported("dl_sview_item_slot", 1) { if (sviewOf(view)?.isLoaded(section, index) == true) 0 else 1 }

@CName("dl_sview_item_kind")
public fun dl_sview_item_kind(view: CPointer<dl_sview_s>?, section: Long, index: Long): Int =
    exported("dl_sview_item_kind", -1) { sviewOf(view)?.itemKind(section, index) ?: -1 }

@CName("dl_sview_item_key_into")
public fun dl_sview_item_key_into(view: CPointer<dl_sview_s>?, section: Long, index: Long, out: CPointer<dl_value>?) {
    exported("dl_sview_item_key_into", Unit) {
        if (out == null) return@exported
        val v = sviewOf(view)
        if (v == null) out.setNull() else writeSectionedItemKey(v, section, index, out)
    }
}

/** Pins the item at running ([section], [index]); NULL when outside the loaded prefix. Never requests a page. */
@CName("dl_sview_acquire_item")
public fun dl_sview_acquire_item(view: CPointer<dl_sview_s>?, section: Long, index: Long): CPointer<dl_lease_s>? =
    exported("dl_sview_acquire_item", null) { sviewOf(view)?.acquireItem(section, index) }

/** Pins the header of running [section]; NULL when out of range. */
@CName("dl_sview_acquire_header")
public fun dl_sview_acquire_header(view: CPointer<dl_sview_s>?, section: Long): CPointer<dl_lease_s>? =
    exported("dl_sview_acquire_header", null) { sviewOf(view)?.acquireHeader(section) }

/** Requests an unloaded position (the next page is at `dl_sview_item_count`). Never acquires. */
@CName("dl_sview_request_item")
public fun dl_sview_request_item(view: CPointer<dl_sview_s>?, section: Long, index: Long) {
    exported("dl_sview_request_item", Unit) { sviewOf(view)?.requestItem(section, index) }
}
