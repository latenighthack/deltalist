@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import cnames.structs.dl_error_s
import cnames.structs.dl_slist_s
import cnames.structs.dl_sview_s
import com.latenighthack.deltalist.AbstractSoftList
import com.latenighthack.deltalist.Mutation
import com.latenighthack.deltalist.Section
import com.latenighthack.deltalist.SectionMutation
import com.latenighthack.deltalist.SectionedChange
import com.latenighthack.deltalist.SectionedDelta
import com.latenighthack.deltalist.SoftValue
import com.latenighthack.deltalist.applyChange
import com.latenighthack.deltalist.Change
import com.latenighthack.deltalist.nativeabi.DesktopSectionedList
import com.latenighthack.deltalist.nativeabi.forDesktop
import com.latenighthack.deltalist.nativeabi.c.*
import com.latenighthack.deltalist.nativeabi.toHandle
import kotlinx.cinterop.*
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlin.experimental.ExperimentalNativeApi
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/*
 * A host for sectioned tests, like ListHarness: C callbacks writing to a log, a scripted source, and an oracle that
 * says what the host must see after every callback.
 */

object SRec {
    val log = mutableListOf<String>()
    val errors = mutableListOf<String>()
    var after: (String) -> Unit = {}
    var view: CPointer<dl_sview_s>? = null

    fun reset() {
        log.clear()
        errors.clear()
        after = {}
        view = null
    }
}

private fun rec(event: String) {
    SRec.log.add(event)
    try { SRec.after(event) } catch (t: Throwable) { SRec.errors.add("$event: ${t.message}") }
}

private fun onBegin(ctx: COpaquePointer?) = rec("begin")
private fun onReload(ctx: COpaquePointer?) = rec("reload")
private fun onSectionsInserted(ctx: COpaquePointer?, index: Long, count: Long) = rec("sections_inserted($index,$count)")
private fun onSectionsRemoved(ctx: COpaquePointer?, index: Long, count: Long) = rec("sections_removed($index,$count)")
private fun onSectionMoved(ctx: COpaquePointer?, from: Long, to: Long) = rec("section_moved($from,$to)")
private fun onSectionUpdated(ctx: COpaquePointer?, index: Long) = rec("section_updated($index)")
private fun onItems(ctx: COpaquePointer?, section: Long, op: Int, a: Long, b: Long) {
    val name = when (op) {
        DL_ITEMS_INSERT.toInt() -> "insert"
        DL_ITEMS_REMOVE.toInt() -> "remove"
        DL_ITEMS_MOVE.toInt() -> "move"
        DL_ITEMS_UPDATE.toInt() -> "update"
        else -> "op$op"
    }
    rec("items($section,$name,$a,$b)")
}
private fun onEnd(ctx: COpaquePointer?) = rec("end")
private fun onFailed(ctx: COpaquePointer?, error: CPointer<dl_error_s>?) {
    val text = "failed(${dl_error_kind(error)}:${dl_error_message(error)?.toKString()})"
    dl_error_release(error)
    rec(text)
}

class SCollected(val list: CPointer<dl_slist_s>, val view: CPointer<dl_sview_s>) {
    fun release() {
        dl_sview_release(view)
        dl_slist_release(list)
    }
}

fun collectSectioned(list: DesktopSectionedList<*, *>): SCollected {
    val handle = list.toHandle()
    val view = memScoped {
        val callbacks = alloc<dl_sectioned_callbacks>()
        callbacks.begin = staticCFunction(::onBegin)
        callbacks.reload = staticCFunction(::onReload)
        callbacks.sections_inserted = staticCFunction(::onSectionsInserted)
        callbacks.sections_removed = staticCFunction(::onSectionsRemoved)
        callbacks.section_moved = staticCFunction(::onSectionMoved)
        callbacks.section_updated = staticCFunction(::onSectionUpdated)
        callbacks.items = staticCFunction(::onItems)
        callbacks.end = staticCFunction(::onEnd)
        callbacks.failed = staticCFunction(::onFailed)
        dl_sectioned_collect(handle, callbacks.ptr, null)
    }
    SRec.view = view
    return SCollected(handle, view!!)
}

/**
 * A section as the oracle sees it: [items] are the rows the host shows, [hidden] counts unloaded positions after
 * them. A header is its id; an item is `id * 10 + revision`.
 */
data class Sec(val header: Int, val items: List<Int>, val hidden: Int = 0)

/** Loaded values, then [hidden] not-loaded positions. */
class PagedItems(private val loaded: List<Int>, private val hidden: Int) : AbstractSoftList<Int>() {
    override val size: Int get() = loaded.size + hidden
    override fun softGet(index: Int): SoftValue<Int>? = when {
        index < 0 || index >= size -> null
        index < loaded.size -> SoftValue.Present(loaded[index])
        else -> SoftValue.NotLoaded()
    }
}

fun Sec.toSection(): Section<Int, Int> = Section(header, PagedItems(items, hidden))

class SSrc {
    private val channel = Channel<SectionedDelta<Int, Int>>(Channel.UNLIMITED)
    val flow: Flow<SectionedDelta<Int, Int>> = channel.receiveAsFlow()
    fun push(sections: List<Sec>, change: SectionedChange) {
        channel.trySend(SectionedDelta(sections.map { it.toSection() }, change))
    }
    fun reload(sections: List<Sec>) = push(sections, SectionedChange.Reload)
    fun sections(sections: List<Sec>, vararg ops: SectionMutation) = push(sections, SectionedChange.Sections(ops.toList()))
    fun items(sections: List<Sec>, section: Int, vararg ops: Mutation) = push(sections, SectionedChange.Items(section, ops.toList()))
}

fun headerKindOf(header: Int) = idOf(header) % 5
fun sectionedItemKind(item: Int) = idOf(item) % 3

fun sectionedList(src: SSrc) = src.flow.forDesktop(kind = ::sectionedItemKind, headerKind = ::headerKindOf)

fun sKeyText(out: dl_value): String = when (out.kind) {
    dl_kind.DL_NULL -> "null"
    dl_kind.DL_INT -> "int:${out.i}"
    dl_kind.DL_STRING -> "str:" + out.bytes.ptr!!.readBytes(out.bytes.len.toInt()).decodeToString()
    else -> "other:${out.kind}"
}

fun sectionKeyText(view: CPointer<dl_sview_s>?, section: Long): String = memScoped {
    val out = alloc<dl_value>()
    dl_sview_section_key(view, section).place(out.ptr)
    sKeyText(out).also { dl_value_free(out.ptr) }
}

fun itemKeyText(view: CPointer<dl_sview_s>?, section: Long, index: Long): String = memScoped {
    val out = alloc<dl_value>()
    dl_sview_item_key(view, section, index).place(out.ptr)
    sKeyText(out).also { dl_value_free(out.ptr) }
}

/**
 * Checks the keys the host reads against identity: a section (labelled by its header) or an item (labelled by its id)
 * keeps its key while it is present, and a key is never given to another label.
 */
class KeyOracle {
    private val sectionKeys = mutableMapOf<Int, String>()
    private val itemKeys = mutableMapOf<Int, String>()
    private val everUsed = mutableSetOf<String>()

    private val sectionHeaders = mutableMapOf<Int, Int>()

    /** A reload regenerates item keys, and a section's key unless an equal header was present before. */
    fun forgetOnReload(new: List<Sec>) {
        itemKeys.clear()
        for (sec in new) if (sectionHeaders[idOf(sec.header)] != sec.header) sectionKeys.remove(idOf(sec.header))
    }

    fun check(view: CPointer<dl_sview_s>?, expected: List<Sec>, context: String) {
        val sectionsNow = expected.map { idOf(it.header) }.toSet()
        for (sec in expected) sectionHeaders[idOf(sec.header)] = sec.header
        val itemsNow = expected.flatMap { it.items.map(::idOf) }.toSet()
        sectionKeys.keys.retainAll(sectionsNow)
        itemKeys.keys.retainAll(itemsNow)
        val present = mutableSetOf<String>()
        expected.forEachIndexed { s, sec ->
            val key = sectionKeyText(view, s.toLong())
            assertTrue(key.startsWith("int:"), "section key is DL_INT $context: $key")
            track(sectionKeys, idOf(sec.header), key, "section ${sec.header} $context")
            assertTrue(present.add(key), "section key $key is unique $context")
            sec.items.forEachIndexed { i, item ->
                val k = itemKeyText(view, s.toLong(), i.toLong())
                assertTrue(k.startsWith("int:"), "item key is DL_INT $context: $k")
                track(itemKeys, idOf(item), k, "item ${idOf(item)} $context")
                assertTrue(present.add(k), "item key $k is unique $context")
            }
        }
    }

    private fun track(map: MutableMap<Int, String>, label: Int, key: String, what: String) {
        val known = map[label]
        if (known == null) {
            assertTrue(everUsed.add(key), "$what: a new label gets a new key ($key was used before)")
            map[label] = key
        } else {
            assertEquals(known, key, "$what keeps its key")
        }
    }
}

/** What the host sees now must be exactly [expected]. */
fun assertSectionedHostSees(expected: List<Sec>, keys: KeyOracle?, context: String) {
    val view = SRec.view
    assertEquals(expected.size.toLong(), dl_sview_section_count(view), "section count $context")
    expected.forEachIndexed { s, sec ->
        val sl = s.toLong()
        assertEquals(headerKindOf(sec.header), dl_sview_header_kind(view, sl), "header kind[$s] $context")
        assertEquals(sec.items.size.toLong(), dl_sview_item_count(view, sl), "item count[$s] $context")
        sec.items.forEachIndexed { i, item ->
            assertEquals(sectionedItemKind(item), dl_sview_item_kind(view, sl, i.toLong()), "kind[$s,$i] $context")
            assertEquals(dl_slot.DL_SLOT_LOADED, dl_sview_item_slot(view, sl, i.toLong()), "slot[$s,$i] $context")
        }
        val past = sec.items.size.toLong()
        assertEquals(-1, dl_sview_item_kind(view, sl, past), "kind past the prefix[$s] $context")
        assertEquals(dl_slot.DL_SLOT_NOT_LOADED, dl_sview_item_slot(view, sl, past), "slot past the prefix[$s] $context")
        assertEquals("null", itemKeyText(view, sl, past), "key past the prefix[$s] $context")
    }
    assertEquals(-1, dl_sview_header_kind(view, expected.size.toLong()), "header kind past the end $context")
    assertEquals(0L, dl_sview_item_count(view, expected.size.toLong()), "item count past the end $context")
    assertEquals("null", sectionKeyText(view, expected.size.toLong()), "section key past the end $context")
    keys?.check(view, expected, context)
}

/** The host's sections after each callback of a delta, from the sequential contract. */
fun expectedSectionStates(old: List<Sec>, new: List<Sec>, change: SectionedChange): List<List<Sec>> {
    when (change) {
        is SectionedChange.Reload -> return listOf(new, new, new)
        is SectionedChange.Sections -> {
            val states = mutableListOf(old)
            var running = old
            for (m in change.mutations) {
                running = when (m) {
                    is SectionMutation.Insert ->
                        running.take(m.index) + new.subList(m.index, m.index + m.count) + running.drop(m.index)
                    is SectionMutation.Remove -> running.take(m.index) + running.drop(m.index + m.count)
                    is SectionMutation.Move -> running.toMutableList().also { it.add(m.toIndex, it.removeAt(m.fromIndex)) }
                    is SectionMutation.Update -> running.toMutableList().also { it[m.index] = new[m.index] }
                }
                states.add(running)
            }
            assertEquals(new, running, "the scripted section mutations produce the new sections")
            states.add(new)
            return states
        }
        is SectionedChange.Items -> {
            val states = mutableListOf(old)
            var running = old
            val newItems = new[change.section].items
            for (op in change.mutations) {
                val singles = if (op is Mutation.Move) List(op.count) { Mutation.Move(op.fromIndex + it, op.toIndex + it) } else listOf(op)
                for (single in singles) {
                    val items = applyChange(running[change.section].items, Change.Mutations(single), newItems)
                    running = running.toMutableList().also { it[change.section] = it[change.section].copy(items = items) }
                    states.add(running)
                }
            }
            assertEquals(new, running, "the scripted item mutations produce the new sections")
            states.add(new)
            return states
        }
    }
}

/**
 * Pushes one delta and delivers it, checking after every callback that the host's reads (counts, kinds, slots and
 * keys of every section and row) match the sections the host would have after applying the callbacks so far.
 */
fun deliverSectionedChecked(
    src: SSrc, old: List<Sec>, new: List<Sec>, change: SectionedChange, keys: KeyOracle?, expectedLog: List<String>,
) {
    val states = expectedSectionStates(old, new, change)
    var event = 0
    SRec.log.clear()
    if (change is SectionedChange.Reload) keys?.forgetOnReload(new)
    SRec.after = { name ->
        assertSectionedHostSees(states[minOf(event, states.lastIndex)], keys, "after #$event $name")
        event++
    }
    src.push(new, change)
    TestHost.runUntilIdle()
    SRec.after = {}
    assertEquals(emptyList(), SRec.errors.toList())
    assertEquals(expectedLog, SRec.log.toList())
    assertEquals(states.size, event, "one check per callback")
}
