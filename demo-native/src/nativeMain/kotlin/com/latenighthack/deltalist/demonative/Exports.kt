@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.demonative

import com.latenighthack.deltalist.Delta
import cnames.structs.dl_handle_s
import com.latenighthack.deltalist.nativeabi.forDesktop
import com.latenighthack.deltalist.nativeabi.itemOrNull
import com.latenighthack.deltalist.nativeabi.toHandle
import com.latenighthack.deltalist.operators.ifEmpty
import com.latenighthack.deltalist.operators.lazyMap
import com.latenighthack.deltalist.demo.EmptyStateRow
import com.latenighthack.deltalist.demo.Item
import com.latenighthack.deltalist.demo.ListViewModel
import com.latenighthack.deltalist.demo.PaginatedListViewModel
import com.latenighthack.deltalist.demo.SectionHeader
import com.latenighthack.deltalist.demo.SectionedListViewModel
import kotlinx.cinterop.ByteVar
import kotlinx.cinterop.COpaquePointer
import kotlinx.cinterop.COpaquePointerVar
import kotlinx.cinterop.CPointerVar
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.LongVar
import kotlinx.cinterop.StableRef
import kotlinx.cinterop.UByteVar
import kotlinx.cinterop.asStableRef
import kotlinx.cinterop.get
import kotlinx.cinterop.pointed
import kotlinx.cinterop.set
import kotlinx.cinterop.toKString
import kotlinx.cinterop.toLong
import kotlinx.cinterop.value
import kotlinx.coroutines.flow.map
import kotlin.experimental.ExperimentalNativeApi

/* The C exports declared in include/deltalist_demo.h. Every function is called on the UI thread after dl_runtime_init. */

/** No exception crosses the C boundary: a failure is logged and the function returns [default]. */
private inline fun <R> guarded(name: String, default: R, block: () -> R): R = try {
    block()
} catch (t: Throwable) {
    println("deltalist_demo: $name: unhandled ${t::class.simpleName}: ${t.message}")
    default
}

private val liveControllers = HashSet<Long>()

private fun newController(ctl: Any): COpaquePointer {
    val pointer = StableRef.create(ctl).asCPointer()
    liveControllers.add(pointer.toLong())
    return pointer
}

private inline fun <reified T : Any> controller(pointer: COpaquePointer?): T? {
    if (pointer == null || pointer.toLong() !in liveControllers) return null
    return pointer.asStableRef<Any>().get() as? T
}

private fun CPointer<LongVar>?.longKeys(n: Long): List<Any> = if (this == null) emptyList() else List(n.toInt()) { this[it] }

private fun CPointer<CPointerVar<ByteVar>>?.stringKeys(n: Long): List<Any> =
    if (this == null) emptyList() else List(n.toInt()) { this[it]!!.toKString() }

private fun CPointer<COpaquePointerVar>?.give(pointer: COpaquePointer) {
    if (this != null) this.pointed.value = pointer
}

// ---- Demo session ----------------------------------------------------------------------------------------------

private object DemoSession {
    var list = ListViewModel()
    var paginated: PaginatedListViewModel? = null
    var sectioned: SectionedListViewModel? = null

    fun paginated() = paginated ?: PaginatedListViewModel().also { paginated = it }
    fun sectioned() = sectioned ?: SectionedListViewModel().also { sectioned = it }
}

private fun demoKey(item: Any): Any = if (item is Item) item.id else "empty-row"

@CName("demo_reset")
public fun demo_reset() {
    guarded("demo_reset", Unit) {
        DemoSession.list = ListViewModel()
        DemoSession.paginated = null
        DemoSession.sectioned = null
    }
}

@CName("demo_flat_list")
public fun demo_flat_list(): COpaquePointer? =
    guarded("demo_flat_list", null) { DemoSession.list.items.forDesktop(key = { it.id }).toHandle() }

@CName("demo_empty_row_list")
public fun demo_empty_row_list(): COpaquePointer? = guarded("demo_empty_row_list", null) {
    DemoSession.list.itemsWithEmptyState.forDesktop(kind = { if (it === EmptyStateRow) 1 else 0 }, key = ::demoKey).toHandle()
}

@CName("demo_paginated_list")
public fun demo_paginated_list(): COpaquePointer? =
    guarded("demo_paginated_list", null) { DemoSession.paginated().paginatedNumbers.forDesktop(key = { it }).toHandle() }

@CName("demo_sectioned_list")
public fun demo_sectioned_list(): COpaquePointer? =
    guarded("demo_sectioned_list", null) { DemoSession.sectioned().sections.forDesktop().toHandle() }

@CName("demo_flat_add")
public fun demo_flat_add() { guarded("demo_flat_add", Unit) { DemoSession.list.addItem() } }

@CName("demo_flat_remove")
public fun demo_flat_remove(index: Long) { guarded("demo_flat_remove", Unit) { DemoSession.list.removeItem(index.toInt()) } }

@CName("demo_flat_insert_before")
public fun demo_flat_insert_before(index: Long) { guarded("demo_flat_insert_before", Unit) { DemoSession.list.insertBefore(index.toInt()) } }

@CName("demo_flat_insert_after")
public fun demo_flat_insert_after(index: Long) { guarded("demo_flat_insert_after", Unit) { DemoSession.list.insertAfter(index.toInt()) } }

@CName("demo_flat_batch_add")
public fun demo_flat_batch_add() { guarded("demo_flat_batch_add", Unit) { DemoSession.list.batchAdd() } }

@CName("demo_flat_clear")
public fun demo_flat_clear() { guarded("demo_flat_clear", Unit) { DemoSession.list.clear() } }

@CName("demo_paginated_toggle_divisor")
public fun demo_paginated_toggle_divisor(divisor: Long) {
    guarded("demo_paginated_toggle_divisor", Unit) { DemoSession.paginated().toggleDivisorFilter(divisor.toInt()) }
}

@CName("demo_sectioned_add_section")
public fun demo_sectioned_add_section() { guarded("demo_sectioned_add_section", Unit) { DemoSession.sectioned().addSection() } }

@CName("demo_sectioned_remove_section")
public fun demo_sectioned_remove_section(index: Long) {
    guarded("demo_sectioned_remove_section", Unit) { DemoSession.sectioned().removeSection(index.toInt()) }
}

@CName("demo_sectioned_add_item")
public fun demo_sectioned_add_item(section: Long) {
    guarded("demo_sectioned_add_item", Unit) { DemoSession.sectioned().addItemToSection(section.toInt()) }
}

@CName("demo_sectioned_remove_item")
public fun demo_sectioned_remove_item(section: Long, index: Long) {
    guarded("demo_sectioned_remove_item", Unit) { DemoSession.sectioned().removeItemFromSection(section.toInt(), index.toInt()) }
}

@CName("demo_sectioned_move_section")
public fun demo_sectioned_move_section(from: Long, to: Long) {
    guarded("demo_sectioned_move_section", Unit) { DemoSession.sectioned().moveSection(from.toInt(), to.toInt()) }
}

@CName("demo_sectioned_clear")
public fun demo_sectioned_clear() { guarded("demo_sectioned_clear", Unit) { DemoSession.sectioned().clearSections() } }

// ---- Item reads ------------------------------------------------------------------------------------------------

/**
 * Returns the UTF-8 length of [text] (-1 for null). When [buffer] holds more than that ([capacity] counts the NUL),
 * writes the text and a NUL; otherwise writes only a NUL, if there is room for one.
 */
private fun copyOut(text: String?, buffer: CPointer<ByteVar>?, capacity: Long): Long {
    val bytes = text?.encodeToByteArray()
    if (buffer != null && capacity > 0) {
        val n = if (bytes != null && bytes.size < capacity) bytes.size else 0
        for (i in 0 until n) buffer[i] = bytes!![i]
        buffer[n] = 0
    }
    return bytes?.size?.toLong() ?: -1L
}

@CName("demo_item_title")
public fun demo_item_title(item: CPointer<dl_handle_s>?, buffer: CPointer<ByteVar>?, capacity: Long): Long =
    guarded("demo_item_title", -1L) {
        val title = when (val value = item.itemOrNull<Any>()) {
            is Item -> value.title
            is Int -> "Number $value"
            EmptyStateRow -> ""
            else -> null
        }
        copyOut(title, buffer, capacity)
    }

@CName("demo_header_title")
public fun demo_header_title(header: CPointer<dl_handle_s>?, buffer: CPointer<ByteVar>?, capacity: Long): Long =
    guarded("demo_header_title", -1L) { copyOut(header.itemOrNull<SectionHeader>()?.title, buffer, capacity) }

@CName("dltest_item_key")
public fun dltest_item_key(item: CPointer<dl_handle_s>?, out: CPointer<LongVar>?): Int =
    guarded("dltest_item_key", INVALID) {
        val key = item.itemOrNull<TItem>()?.key as? Long
        if (key == null || out == null) return@guarded INVALID
        out[0] = key
        OK
    }

@CName("dltest_item_version")
public fun dltest_item_version(item: CPointer<dl_handle_s>?): Long =
    guarded("dltest_item_version", -1L) { item.itemOrNull<TItem>()?.version?.toLong() ?: -1L }

// ---- Scripted lists --------------------------------------------------------------------------------------------

private fun flatHandle(ctl: FlatCtl, out: CPointer<COpaquePointerVar>?): COpaquePointer? {
    out.give(ctl.flow.forDesktop(key = { it.key }).toHandle())
    return newController(ctl)
}

@CName("dltest_ctl_release")
public fun dltest_ctl_release(ctl: COpaquePointer?) {
    guarded("dltest_ctl_release", Unit) {
        if (ctl != null && liveControllers.remove(ctl.toLong())) ctl.asStableRef<Any>().dispose()
    }
}

@CName("dltest_flat_new")
public fun dltest_flat_new(keys: CPointer<LongVar>?, n: Long, out: CPointer<COpaquePointerVar>?): COpaquePointer? =
    guarded("dltest_flat_new", null) {
        flatHandle(FlatCtl(keys.longKeys(n).map { Slot(TItem(it, 0), true) }), out)
    }

@CName("dltest_flat_new_strings")
public fun dltest_flat_new_strings(keys: CPointer<CPointerVar<ByteVar>>?, n: Long, out: CPointer<COpaquePointerVar>?): COpaquePointer? =
    guarded("dltest_flat_new_strings", null) {
        flatHandle(FlatCtl(keys.stringKeys(n).map { Slot(TItem(it, 0), true) }), out)
    }

@CName("dltest_flat_range_new")
public fun dltest_flat_range_new(n: Long, out: CPointer<COpaquePointerVar>?): COpaquePointer? =
    guarded("dltest_flat_range_new", null) {
        flatHandle(FlatCtl(List(n.toInt()) { Slot(TItem(it.toLong(), 0), true) }), out)
    }

@CName("dltest_soft_new")
public fun dltest_soft_new(count: Long, out: CPointer<COpaquePointerVar>?): COpaquePointer? =
    guarded("dltest_soft_new", null) {
        flatHandle(FlatCtl(List(count.toInt()) { Slot(TItem(it.toLong(), 0), false) }), out)
    }

@CName("dltest_flat_new_soft")
public fun dltest_flat_new_soft(
    keys: CPointer<LongVar>?, loaded: CPointer<UByteVar>?, n: Long, out: CPointer<COpaquePointerVar>?,
): COpaquePointer? = guarded("dltest_flat_new_soft", null) {
    val ks = keys.longKeys(n)
    flatHandle(FlatCtl(ks.mapIndexed { i, k -> Slot(TItem(k, 0), loaded != null && loaded[i].toInt() != 0) }), out)
}

@CName("dltest_failing_new")
public fun dltest_failing_new(message: CPointer<ByteVar>?, out: CPointer<COpaquePointerVar>?): COpaquePointer? =
    guarded("dltest_failing_new", null) {
        flatHandle(FlatCtl(emptyList(), message?.toKString() ?: "dltest: scripted failure"), out)
    }

@CName("dltest_empty_row_new")
public fun dltest_empty_row_new(out: CPointer<COpaquePointerVar>?): COpaquePointer? = guarded("dltest_empty_row_new", null) {
    val ctl = FlatCtl(emptyList())
    val rows = ctl.flow.lazyMap<TItem, Any> { it }.ifEmpty { ScriptedEmptyRow }
        .map { Delta(ctl.counting(it.items), it.change) }
    out.give(
        rows.forDesktop(
            kind = { if (it === ScriptedEmptyRow) 1 else 0 },
            key = { if (it is TItem) it.key else "empty-row" },
        ).toHandle()
    )
    newController(ctl)
}

private inline fun flat(name: String, ctl: COpaquePointer?, block: (FlatCtl) -> Int): Int =
    guarded(name, INVALID) { controller<FlatCtl>(ctl)?.let(block) ?: INVALID }

@CName("dltest_flat_insert")
public fun dltest_flat_insert(ctl: COpaquePointer?, index: Long, keys: CPointer<LongVar>?, n: Long): Int =
    flat("dltest_flat_insert", ctl) { it.insert(index.toInt(), keys.longKeys(n)) }

@CName("dltest_flat_insert_strings")
public fun dltest_flat_insert_strings(ctl: COpaquePointer?, index: Long, keys: CPointer<CPointerVar<ByteVar>>?, n: Long): Int =
    flat("dltest_flat_insert_strings", ctl) { it.insert(index.toInt(), keys.stringKeys(n)) }

@CName("dltest_flat_remove")
public fun dltest_flat_remove(ctl: COpaquePointer?, index: Long, n: Long): Int =
    flat("dltest_flat_remove", ctl) { it.remove(index.toInt(), n.toInt()) }

@CName("dltest_flat_move")
public fun dltest_flat_move(ctl: COpaquePointer?, from: Long, to: Long): Int =
    flat("dltest_flat_move", ctl) { it.move(from.toInt(), 1, to.toInt()) }

@CName("dltest_flat_move_range")
public fun dltest_flat_move_range(ctl: COpaquePointer?, from: Long, count: Long, to: Long): Int =
    flat("dltest_flat_move_range", ctl) { it.move(from.toInt(), count.toInt(), to.toInt()) }

@CName("dltest_flat_update")
public fun dltest_flat_update(ctl: COpaquePointer?, index: Long): Int =
    flat("dltest_flat_update", ctl) { it.update(index.toInt()) }

@CName("dltest_flat_set")
public fun dltest_flat_set(ctl: COpaquePointer?, keys: CPointer<LongVar>?, n: Long): Int =
    flat("dltest_flat_set", ctl) { it.set(keys.longKeys(n)) }

@CName("dltest_flat_set_strings")
public fun dltest_flat_set_strings(ctl: COpaquePointer?, keys: CPointer<CPointerVar<ByteVar>>?, n: Long): Int =
    flat("dltest_flat_set_strings", ctl) { it.set(keys.stringKeys(n)) }

@CName("dltest_flat_reload")
public fun dltest_flat_reload(ctl: COpaquePointer?, keys: CPointer<LongVar>?, n: Long): Int =
    flat("dltest_flat_reload", ctl) { it.reload(keys.longKeys(n)) }

@CName("dltest_fail")
public fun dltest_fail(ctl: COpaquePointer?): Int = flat("dltest_fail", ctl) { it.fail() }

@CName("dltest_soft_requests")
public fun dltest_soft_requests(ctl: COpaquePointer?, outIndexes: CPointer<LongVar>?, cap: Long): Long =
    guarded("dltest_soft_requests", 0L) {
        val c = controller<FlatCtl>(ctl) ?: return@guarded 0L
        if (outIndexes != null) for (i in 0 until minOf(cap.toInt(), c.requests.size)) outIndexes[i] = c.requests[i].toLong()
        c.requests.size.toLong()
    }

@CName("dltest_soft_clear_requests")
public fun dltest_soft_clear_requests(ctl: COpaquePointer?) {
    guarded("dltest_soft_clear_requests", Unit) { controller<FlatCtl>(ctl)?.requests?.clear() }
}

@CName("dltest_soft_load")
public fun dltest_soft_load(ctl: COpaquePointer?, index: Long, count: Long): Int =
    flat("dltest_soft_load", ctl) { it.load(index.toInt(), count.toInt()) }

@CName("dltest_soft_load_requested")
public fun dltest_soft_load_requested(ctl: COpaquePointer?): Long =
    guarded("dltest_soft_load_requested", -1L) { controller<FlatCtl>(ctl)?.loadRequested()?.toLong() ?: -1L }

@CName("dltest_live_leases")
public fun dltest_live_leases(): Long = LeaseCount.outstanding

@CName("dltest_ctl_live_leases")
public fun dltest_ctl_live_leases(ctl: COpaquePointer?): Long = guarded("dltest_ctl_live_leases", -1L) {
    when (val c = controller<Any>(ctl)) {
        is FlatCtl -> c.liveLeases
        is SectionedCtl -> c.liveLeases
        else -> -1L
    }
}

// ---- Scripted sectioned lists ----------------------------------------------------------------------------------

private inline fun sectioned(name: String, ctl: COpaquePointer?, block: (SectionedCtl) -> Int): Int =
    guarded(name, INVALID) { controller<SectionedCtl>(ctl)?.let(block) ?: INVALID }

private fun newSectioned(message: String?, out: CPointer<COpaquePointerVar>?): COpaquePointer {
    val ctl = if (message == null) SectionedCtl() else SectionedCtl(message)
    out.give(ctl.flow.forDesktop().toHandle())
    return newController(ctl)
}

@CName("dltest_sectioned_new")
public fun dltest_sectioned_new(out: CPointer<COpaquePointerVar>?): COpaquePointer? =
    guarded("dltest_sectioned_new", null) { newSectioned(null, out) }

@CName("dltest_sectioned_failing_new")
public fun dltest_sectioned_failing_new(message: CPointer<ByteVar>?, out: CPointer<COpaquePointerVar>?): COpaquePointer? =
    guarded("dltest_sectioned_failing_new", null) { newSectioned(message?.toKString(), out) }

@CName("dltest_sections_insert")
public fun dltest_sections_insert(ctl: COpaquePointer?, index: Long, sectionKey: Long, itemKeys: CPointer<LongVar>?, n: Long): Int =
    sectioned("dltest_sections_insert", ctl) { it.insertSection(index.toInt(), sectionKey, itemKeys.longKeys(n), n.toInt()) }

@CName("dltest_sections_insert_paged")
public fun dltest_sections_insert_paged(
    ctl: COpaquePointer?, index: Long, sectionKey: Long, itemKeys: CPointer<LongVar>?, n: Long, loaded: Long,
): Int = sectioned("dltest_sections_insert_paged", ctl) {
    it.insertSection(index.toInt(), sectionKey, itemKeys.longKeys(n), loaded.toInt())
}

@CName("dltest_sections_remove")
public fun dltest_sections_remove(ctl: COpaquePointer?, index: Long, count: Long): Int =
    sectioned("dltest_sections_remove", ctl) { it.removeSections(index.toInt(), count.toInt()) }

@CName("dltest_sections_move")
public fun dltest_sections_move(ctl: COpaquePointer?, from: Long, to: Long): Int =
    sectioned("dltest_sections_move", ctl) { it.moveSection(from.toInt(), to.toInt()) }

@CName("dltest_section_header_update")
public fun dltest_section_header_update(ctl: COpaquePointer?, section: Long): Int =
    sectioned("dltest_section_header_update", ctl) { it.updateHeader(section.toInt()) }

@CName("dltest_section_items_insert")
public fun dltest_section_items_insert(ctl: COpaquePointer?, section: Long, index: Long, keys: CPointer<LongVar>?, n: Long): Int =
    sectioned("dltest_section_items_insert", ctl) { it.insertItems(section.toInt(), index.toInt(), keys.longKeys(n)) }

@CName("dltest_section_items_remove")
public fun dltest_section_items_remove(ctl: COpaquePointer?, section: Long, index: Long, n: Long): Int =
    sectioned("dltest_section_items_remove", ctl) { it.removeItems(section.toInt(), index.toInt(), n.toInt()) }

@CName("dltest_section_items_move")
public fun dltest_section_items_move(ctl: COpaquePointer?, section: Long, from: Long, count: Long, to: Long): Int =
    sectioned("dltest_section_items_move", ctl) { it.moveItems(section.toInt(), from.toInt(), count.toInt(), to.toInt()) }

@CName("dltest_section_items_update")
public fun dltest_section_items_update(ctl: COpaquePointer?, section: Long, index: Long): Int =
    sectioned("dltest_section_items_update", ctl) { it.updateItem(section.toInt(), index.toInt()) }

@CName("dltest_sectioned_reload")
public fun dltest_sectioned_reload(ctl: COpaquePointer?): Int = sectioned("dltest_sectioned_reload", ctl) { it.reload() }

@CName("dltest_sectioned_fail")
public fun dltest_sectioned_fail(ctl: COpaquePointer?): Int = sectioned("dltest_sectioned_fail", ctl) { it.fail() }

@CName("dltest_sectioned_load")
public fun dltest_sectioned_load(ctl: COpaquePointer?, section: Long, count: Long): Int =
    sectioned("dltest_sectioned_load", ctl) { it.load(section.toInt(), count.toInt()) }

@CName("dltest_sectioned_load_requested")
public fun dltest_sectioned_load_requested(ctl: COpaquePointer?, count: Long): Long =
    guarded("dltest_sectioned_load_requested", -1L) { controller<SectionedCtl>(ctl)?.loadRequested(count.toInt())?.toLong() ?: -1L }

@CName("dltest_sectioned_requests")
public fun dltest_sectioned_requests(ctl: COpaquePointer?, outSections: CPointer<LongVar>?, outIndexes: CPointer<LongVar>?, cap: Long): Long =
    guarded("dltest_sectioned_requests", 0L) {
        val c = controller<SectionedCtl>(ctl) ?: return@guarded 0L
        for (i in 0 until minOf(cap.toInt(), c.requests.size)) {
            val (key, index) = c.requests[i]
            if (outSections != null) outSections[i] = c.secs.indexOfFirst { it.header.key == key }.toLong()
            if (outIndexes != null) outIndexes[i] = index.toLong()
        }
        c.requests.size.toLong()
    }

@CName("dltest_sectioned_clear_requests")
public fun dltest_sectioned_clear_requests(ctl: COpaquePointer?) {
    guarded("dltest_sectioned_clear_requests", Unit) { controller<SectionedCtl>(ctl)?.requests?.clear() }
}
