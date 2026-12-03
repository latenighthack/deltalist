package com.latenighthack.deltalist.demonative

import com.latenighthack.deltalist.AbstractSoftList
import com.latenighthack.deltalist.Change
import com.latenighthack.deltalist.Delta
import com.latenighthack.deltalist.DeltaList
import com.latenighthack.deltalist.ItemLease
import com.latenighthack.deltalist.LeasedLazyList
import com.latenighthack.deltalist.Mutation
import com.latenighthack.deltalist.Section
import com.latenighthack.deltalist.SectionMutation
import com.latenighthack.deltalist.SectionedChange
import com.latenighthack.deltalist.SectionedDelta
import com.latenighthack.deltalist.SectionedDeltaList
import com.latenighthack.deltalist.SoftList
import com.latenighthack.deltalist.SoftValue
import com.latenighthack.deltalist.acquireItemOrGet
import com.latenighthack.deltalist.acquireOrGet
import com.latenighthack.deltalist.releaseAllIfLazy
import com.latenighthack.deltalist.releaseIfLazy
import com.latenighthack.deltalist.nativeabi.DesktopDispatchers
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Runnable
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.flowOn
import kotlin.coroutines.CoroutineContext

/*
 * Scripted sources for the `dltest_` exports. A controller owns the current content and, on every call, applies ONE change
 * and publishes ONE delta, synchronously. The delta reaches collectors on a later turn of the host's loop (the collection
 * runs on DesktopDispatchers.Main). Several collections of the same source are allowed; each starts with a Reload of the
 * content at that moment.
 */

/**
 * Always posts to the host's loop (DesktopDispatchers.Main runs inline on the UI thread), so a controller call never
 * delivers its delta inside the call: the host pumps its queue and the delta arrives then.
 */
internal object PostingDispatcher : CoroutineDispatcher() {
    override fun isDispatchNeeded(context: CoroutineContext): Boolean = true
    override fun dispatch(context: CoroutineContext, block: Runnable) = DesktopDispatchers.Main.dispatch(context, block)
}

/** An item: its key (Long or String) and a version that `update` bumps, so an updated item is a different item. */
internal data class TItem(val key: Any, val version: Int)

/** A section header: its key and a version. */
internal data class THeader(val key: Long, val version: Int)

/** A position: the item it will be, and whether it is loaded yet. */
internal data class Slot(val item: TItem, val loaded: Boolean)

/** The placeholder row of the empty-row list. */
internal data object ScriptedEmptyRow

internal class ScriptedFailure(message: String) : RuntimeException(message)

/** Outstanding item leases across every scripted list (flat, empty-row and sectioned items; headers are plain values). */
internal object LeaseCount {
    var outstanding = 0L
}

/** Pins shared by all snapshots of one list, so every lease is counted until it is released. */
internal class PinBook {
    private val pins = HashMap<Int, Int>()

    /** Outstanding leases of this list; every change is mirrored into [LeaseCount]. */
    var outstanding = 0L
        private set

    private fun count(delta: Long) {
        outstanding += delta
        LeaseCount.outstanding += delta
    }

    fun pin(index: Int) {
        pins[index] = (pins[index] ?: 0) + 1
        count(1)
    }

    fun unpin(index: Int) {
        val n = pins[index] ?: return
        if (n == 1) pins.remove(index) else pins[index] = n - 1
        count(-1)
    }

    fun clear() {
        count(-pins.values.sum().toLong())
        pins.clear()
    }

    fun isPinned(index: Int) = index in pins
}

/** A snapshot. Unloaded positions are `NotLoaded` whose request is reported to [sink]. */
internal class ScriptList(
    private val slots: List<Slot>,
    private val book: PinBook,
    private val sink: (Int) -> Unit,
) : AbstractSoftList<TItem>(), LeasedLazyList<TItem> {
    override val size: Int get() = slots.size

    override fun softGet(index: Int): SoftValue<TItem>? {
        if (index !in slots.indices) return null
        val slot = slots[index]
        return if (slot.loaded) SoftValue.Present(slot.item) else SoftValue.NotLoaded { sink(index) }
    }

    override fun acquire(index: Int): SoftValue<TItem> {
        val value = softGet(index) ?: SoftValue.NotLoaded()
        if (value is SoftValue.Present) book.pin(index)
        return value
    }

    override fun acquireItem(index: Int): ItemLease<TItem>? =
        (acquire(index) as? SoftValue.Present)?.let { ItemLease(it.value) { release(index) } }

    override fun release(index: Int) = book.unpin(index)

    override fun releaseAll() = book.clear()

    override fun isAcquired(index: Int) = book.isPinned(index)
}

/**
 * Counts the leases taken on [rows], whatever they are: used above operators (lazyMap -> ifEmpty) whose snapshots do not
 * lease from the [ScriptList] below them, and whose placeholder is a plain list.
 */
internal class CountingList<T>(
    private val rows: SoftList<T>,
    private val book: PinBook,
) : AbstractSoftList<T>(), LeasedLazyList<T> {
    override val size: Int get() = rows.size

    override fun softGet(index: Int): SoftValue<T>? = rows.softGet(index)

    override fun acquire(index: Int): SoftValue<T> {
        val value = rows.acquireOrGet(index)
        if (value is SoftValue.Present) book.pin(index)
        return value
    }

    override fun acquireItem(index: Int): ItemLease<T>? {
        val lease = rows.acquireItemOrGet(index) ?: return null
        book.pin(index)
        return ItemLease(lease.item) {
            book.unpin(index)
            lease.release()
        }
    }

    override fun release(index: Int) {
        rows.releaseIfLazy(index)
        book.unpin(index)
    }

    override fun releaseAll() {
        rows.releaseAllIfLazy()
        book.clear()
    }

    override fun isAcquired(index: Int) = book.isPinned(index)
}

/**
 * The mutations that make [applyChange][com.latenighthack.deltalist.applyChange] move the block of [count] items at
 * [from] so that it starts at [to] in the list without the block.
 *
 * A `Move(from, to, count)` is `count` single moves, the k-th from `from + k` to `to + k`. Backwards (`to < from`) that is
 * the block move. Forwards it is not: each step must take the block's current first item, still at `from`, and put it at
 * the block's final last position, `to + count - 1`, where it lands behind the items moved before it.
 */
private fun blockMove(from: Int, count: Int, to: Int): List<Mutation> =
    if (to < from) listOf(Mutation.Move(from, to, count))
    else List(count) { Mutation.Move(from, to + count - 1, 1) }

/** [list] with the block moved as [blockMove] describes. */
private fun <T> movedBlock(list: List<T>, from: Int, count: Int, to: Int): List<T> {
    val rest = list.take(from) + list.drop(from + count)
    return rest.take(to) + list.subList(from, from + count) + rest.drop(to)
}

private class Failure(val message: String)

/** The result of a controller call: 0 done, -1 invalid argument (nothing changed). */
internal const val OK = 0
internal const val INVALID = -1

/** A flat scripted list. */
internal class FlatCtl(initial: List<Slot>, private val failMessage: String = "dltest: scripted failure") {
    var slots: List<Slot> = initial
        private set
    private val book = PinBook()
    val liveLeases: Long get() = book.outstanding
    val requests = ArrayList<Int>()
    private val events = MutableSharedFlow<Any>(extraBufferCapacity = 100_000)

    private fun snapshot() = ScriptList(slots, book) { requests.add(it) }

    /** Counts the leases of [derived] (a snapshot of a list built from [flow]) as this controller's. */
    fun <T> counting(derived: SoftList<T>): SoftList<T> = CountingList(derived, book)

    val flow: DeltaList<TItem> = flow {
        emit(Delta(snapshot(), Change.Reload))
        events.collect { e ->
            when (e) {
                is Failure -> throw ScriptedFailure(e.message)
                else -> {
                    @Suppress("UNCHECKED_CAST")
                    emit(e as Delta<TItem>)
                }
            }
        }
    }.flowOn(PostingDispatcher)

    private fun publish(new: List<Slot>, change: Change): Int {
        slots = new
        events.tryEmit(Delta(snapshot(), change))
        return OK
    }

    private fun items(keys: List<Any>) = keys.map { Slot(TItem(it, 0), true) }

    fun insert(index: Int, keys: List<Any>): Int {
        if (index !in 0..slots.size || keys.isEmpty()) return INVALID
        return publish(slots.take(index) + items(keys) + slots.drop(index), Change.Mutations(Mutation.Insert(index, keys.size)))
    }

    fun remove(index: Int, count: Int): Int {
        if (index < 0 || count <= 0 || index + count > slots.size) return INVALID
        return publish(slots.take(index) + slots.drop(index + count), Change.Mutations(Mutation.Remove(index, count)))
    }

    /** Moves [count] items at [from] so the first of them ends at [to] (an index in the list after removing them). */
    fun move(from: Int, count: Int, to: Int): Int {
        if (from < 0 || count <= 0 || from + count > slots.size) return INVALID
        if (to !in 0..slots.size - count || to == from) return INVALID
        return publish(movedBlock(slots, from, count, to), Change.Mutations(blockMove(from, count, to)))
    }

    fun update(index: Int): Int {
        if (index !in slots.indices) return INVALID
        val old = slots[index]
        val new = slots.toMutableList().also { it[index] = old.copy(item = TItem(old.item.key, old.item.version + 1)) }
        return publish(new, Change.Mutations(Mutation.Update(index, 1)))
    }

    /** Replaces the whole content in one delta: the common prefix and suffix stay, the middle is removed and inserted. */
    fun set(keys: List<Any>): Int {
        val new = items(keys)
        var prefix = 0
        while (prefix < slots.size && prefix < new.size && slots[prefix].item.key == new[prefix].item.key) prefix++
        var suffix = 0
        while (suffix < slots.size - prefix && suffix < new.size - prefix &&
            slots[slots.size - 1 - suffix].item.key == new[new.size - 1 - suffix].item.key
        ) suffix++
        val removed = slots.size - prefix - suffix
        val inserted = new.size - prefix - suffix
        val ops = ArrayList<Mutation>()
        if (removed > 0) ops.add(Mutation.Remove(prefix, removed))
        if (inserted > 0) ops.add(Mutation.Insert(prefix, inserted))
        if (ops.isEmpty()) return INVALID
        // Keep the old items (and versions) of the kept prefix and suffix.
        val result = slots.take(prefix) + new.subList(prefix, prefix + inserted) + slots.takeLast(suffix)
        return publish(result, Change.Mutations(ops))
    }

    /** A Reload delta with this content (all loaded). */
    fun reload(keys: List<Any>): Int = publish(items(keys), Change.Reload)

    /** Marks [count] positions from [index] loaded; delivered as one Update. */
    fun load(index: Int, count: Int): Int {
        if (index < 0 || count <= 0 || index + count > slots.size) return INVALID
        val new = slots.mapIndexed { i, s -> if (i in index until index + count) s.copy(loaded = true) else s }
        return publish(new, Change.Mutations(Mutation.Update(index, count)))
    }

    /** Loads every requested position that is still unloaded, as one delta; clears the requests. Returns how many. */
    fun loadRequested(): Int {
        val wanted = requests.distinct().sorted().filter { it in slots.indices && !slots[it].loaded }
        requests.clear()
        if (wanted.isEmpty()) return 0
        val new = slots.mapIndexed { i, s -> if (i in wanted) s.copy(loaded = true) else s }
        val ops = ArrayList<Mutation>()
        var i = 0
        while (i < wanted.size) {
            var j = i
            while (j + 1 < wanted.size && wanted[j + 1] == wanted[j] + 1) j++
            ops.add(Mutation.Update(wanted[i], j - i + 1))
            i = j + 1
        }
        publish(new, Change.Mutations(ops))
        return wanted.size
    }

    /** Makes every collection fail with the scripted message. */
    fun fail(): Int {
        events.tryEmit(Failure(failMessage))
        return OK
    }
}

/** A sectioned scripted list. */
internal class SectionedCtl(private val failMessage: String = "dltest: scripted failure") {
    class Sec(val header: THeader, val slots: List<Slot>)

    var secs: List<Sec> = emptyList()
        private set
    private val book = PinBook()
    val liveLeases: Long get() = book.outstanding
    /** (section key, item index) of every request, in order. */
    val requests = ArrayList<Pair<Long, Int>>()
    private val events = MutableSharedFlow<Any>(extraBufferCapacity = 100_000)

    private fun snapshot(): List<Section<THeader, TItem>> = secs.map { sec ->
        Section(sec.header, ScriptList(sec.slots, book) { requests.add(sec.header.key to it) })
    }

    val flow: SectionedDeltaList<THeader, TItem> = flow {
        emit(SectionedDelta(snapshot(), SectionedChange.Reload))
        events.collect { e ->
            when (e) {
                is Failure -> throw ScriptedFailure(e.message)
                else -> {
                    @Suppress("UNCHECKED_CAST")
                    emit(e as SectionedDelta<THeader, TItem>)
                }
            }
        }
    }.flowOn(PostingDispatcher)

    private fun publish(new: List<Sec>, change: SectionedChange): Int {
        secs = new
        events.tryEmit(SectionedDelta(snapshot(), change))
        return OK
    }

    private fun items(keys: List<Any>, loaded: Int = keys.size) =
        keys.mapIndexed { i, k -> Slot(TItem(k, 0), i < loaded) }

    fun insertSection(index: Int, key: Long, itemKeys: List<Any>, loaded: Int): Int {
        if (index !in 0..secs.size || secs.any { it.header.key == key } || loaded !in 0..itemKeys.size) return INVALID
        val sec = Sec(THeader(key, 0), items(itemKeys, loaded))
        return publish(secs.take(index) + sec + secs.drop(index), SectionedChange.Sections(SectionMutation.Insert(index, 1)))
    }

    fun removeSections(index: Int, count: Int): Int {
        if (index < 0 || count <= 0 || index + count > secs.size) return INVALID
        return publish(secs.take(index) + secs.drop(index + count), SectionedChange.Sections(SectionMutation.Remove(index, count)))
    }

    fun moveSection(from: Int, to: Int): Int {
        if (from !in secs.indices || to !in secs.indices || from == to) return INVALID
        val m = secs.toMutableList()
        m.add(to, m.removeAt(from))
        return publish(m, SectionedChange.Sections(SectionMutation.Move(from, to)))
    }

    fun updateHeader(section: Int): Int {
        if (section !in secs.indices) return INVALID
        val old = secs[section]
        val m = secs.toMutableList().also { it[section] = Sec(THeader(old.header.key, old.header.version + 1), old.slots) }
        return publish(m, SectionedChange.Sections(SectionMutation.Update(section)))
    }

    private fun withSlots(section: Int, slots: List<Slot>, op: Mutation): Int = withSlots(section, slots, listOf(op))

    private fun withSlots(section: Int, slots: List<Slot>, ops: List<Mutation>): Int {
        val m = secs.toMutableList().also { it[section] = Sec(secs[section].header, slots) }
        return publish(m, SectionedChange.Items(section, ops))
    }

    fun insertItems(section: Int, index: Int, keys: List<Any>): Int {
        if (section !in secs.indices || keys.isEmpty()) return INVALID
        val slots = secs[section].slots
        if (index !in 0..slots.size) return INVALID
        return withSlots(section, slots.take(index) + items(keys) + slots.drop(index), Mutation.Insert(index, keys.size))
    }

    fun removeItems(section: Int, index: Int, count: Int): Int {
        if (section !in secs.indices) return INVALID
        val slots = secs[section].slots
        if (index < 0 || count <= 0 || index + count > slots.size) return INVALID
        return withSlots(section, slots.take(index) + slots.drop(index + count), Mutation.Remove(index, count))
    }

    fun moveItems(section: Int, from: Int, count: Int, to: Int): Int {
        if (section !in secs.indices) return INVALID
        val slots = secs[section].slots
        if (from < 0 || count <= 0 || from + count > slots.size) return INVALID
        if (to !in 0..slots.size - count || to == from) return INVALID
        return withSlots(section, movedBlock(slots, from, count, to), blockMove(from, count, to))
    }

    fun updateItem(section: Int, index: Int): Int {
        if (section !in secs.indices) return INVALID
        val slots = secs[section].slots
        if (index !in slots.indices) return INVALID
        val old = slots[index]
        val n = slots.toMutableList().also { it[index] = old.copy(item = TItem(old.item.key, old.item.version + 1)) }
        return withSlots(section, n, Mutation.Update(index, 1))
    }

    /** Loads the next [count] unloaded positions of [section], growing its loaded prefix. */
    fun load(section: Int, count: Int): Int {
        if (section !in secs.indices || count <= 0) return INVALID
        val slots = secs[section].slots
        val first = slots.indexOfFirst { !it.loaded }
        if (first < 0) return INVALID
        val last = minOf(first + count, slots.size)
        val n = slots.mapIndexed { i, s -> if (i in first until last) s.copy(loaded = true) else s }
        return withSlots(section, n, Mutation.Update(first, last - first))
    }

    /** For each section with a request, loads [count] more positions (one delta per section); clears the requests. */
    fun loadRequested(count: Int): Int {
        val keys = requests.map { it.first }.distinct()
        requests.clear()
        var delivered = 0
        for (key in keys) {
            val s = secs.indexOfFirst { it.header.key == key }
            if (s >= 0 && load(s, count) == OK) delivered++
        }
        return delivered
    }

    fun reload(): Int = publish(secs, SectionedChange.Reload)

    fun fail(): Int {
        events.tryEmit(Failure(failMessage))
        return OK
    }
}
