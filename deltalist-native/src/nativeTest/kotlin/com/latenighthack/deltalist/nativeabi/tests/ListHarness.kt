@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import cnames.structs.dl_error_s
import cnames.structs.dl_list_s
import cnames.structs.dl_view_s
import com.latenighthack.deltalist.Change
import com.latenighthack.deltalist.Delta
import com.latenighthack.deltalist.Mutation
import com.latenighthack.deltalist.applyChange
import com.latenighthack.deltalist.nativeabi.DesktopList
import com.latenighthack.deltalist.nativeabi.c.*
import com.latenighthack.deltalist.nativeabi.toHandle
import kotlinx.cinterop.*
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlin.experimental.ExperimentalNativeApi
import kotlin.test.assertEquals

/*
 * A host for list tests: a C-callbacks recorder (staticCFunction callbacks writing to a global log, ctx unused) and
 * a scripted source. Tests call the exported functions through the C shim, as a host would.
 */

object Rec {
    val log = mutableListOf<String>()
    val errors = mutableListOf<String>()
    /** Called after each callback has been logged; tests read the view from it, as a host does. */
    var after: (String) -> Unit = {}
    var view: CPointer<dl_view_s>? = null

    fun reset() {
        log.clear()
        errors.clear()
        after = {}
        view = null
    }
}

private fun rec(event: String) {
    Rec.log.add(event)
    // A C callback must not throw; a failed check is recorded and reported by the test.
    try { Rec.after(event) } catch (t: Throwable) { Rec.errors.add("$event: ${t.message}") }
}

private fun onBegin(ctx: COpaquePointer?) = rec("begin")
private fun onReload(ctx: COpaquePointer?, count: Long) = rec("reload($count)")
private fun onInsert(ctx: COpaquePointer?, index: Long, count: Long) = rec("insert($index,$count)")
private fun onRemove(ctx: COpaquePointer?, index: Long, count: Long) = rec("remove($index,$count)")
private fun onMove(ctx: COpaquePointer?, from: Long, to: Long) = rec("move($from,$to)")
private fun onUpdate(ctx: COpaquePointer?, index: Long, count: Long) = rec("update($index,$count)")
private fun onEnd(ctx: COpaquePointer?) = rec("end")
private fun onFailed(ctx: COpaquePointer?, error: CPointer<dl_error_s>?) {
    val text = "failed(${dl_error_kind(error)}:${dl_error_message(error)?.toKString()})"
    dl_error_release(error)
    rec(text)
}

class Collected(val list: CPointer<dl_list_s>, val view: CPointer<dl_view_s>) {
    fun release() {
        dl_view_release(view)
        dl_list_release(list)
    }
}

/**
 * Collects [list] through the C functions. The host's callbacks struct lives only for the call, as the ABI allows,
 * so the copy Kotlin keeps is what later callbacks use.
 */
fun collect(list: DesktopList<*>): Collected {
    val handle = list.toHandle()
    val view = memScoped {
        val callbacks = alloc<dl_list_callbacks>()
        callbacks.begin = staticCFunction(::onBegin)
        callbacks.reload = staticCFunction(::onReload)
        callbacks.insert = staticCFunction(::onInsert)
        callbacks.remove = staticCFunction(::onRemove)
        callbacks.move = staticCFunction(::onMove)
        callbacks.update = staticCFunction(::onUpdate)
        callbacks.end = staticCFunction(::onEnd)
        callbacks.failed = staticCFunction(::onFailed)
        dl_list_collect(handle, callbacks.ptr, null)
    }
    Rec.view = view
    return Collected(handle, view!!)
}

/** A scripted source: tests push deltas, then run the host queue to deliver them. */
class Src {
    private val channel = Channel<Delta<Int>>(Channel.UNLIMITED)
    val flow: Flow<Delta<Int>> = channel.receiveAsFlow()
    fun push(items: List<Int>, change: Change) { channel.trySend(Delta(items, change)) }
    fun reload(items: List<Int>) = push(items, Change.Reload)
    fun mutate(items: List<Int>, vararg ops: Mutation) = push(items, Change.Mutations(ops.toList()))
}

/** An item is `id * 10 + revision`. The key and kind depend on the id only, so an updated row keeps both. */
fun idOf(item: Int) = item / 10
fun kindOfItem(item: Int) = idOf(item) % 3
fun keyOfItem(item: Int) = "k${idOf(item)}"

fun keyText(view: CPointer<dl_view_s>?, index: Long): String = memScoped {
    val out = alloc<dl_value>()
    dl_view_key(view, index).place(out.ptr)
    val text = when (out.kind) {
        dl_kind.DL_NULL -> "null"
        dl_kind.DL_INT -> "int:${out.i}"
        dl_kind.DL_STRING -> "str:" + out.bytes.ptr!!.readBytes(out.bytes.len.toInt()).decodeToString()
        else -> "other:${out.kind}"
    }
    dl_value_free(out.ptr)
    text
}

/** What the host sees right now must be exactly [expected] (idOf/kindOfItem/keyOfItem derive the reads). */
fun assertHostSees(expected: List<Int>, context: String) {
    val view = Rec.view
    assertEquals(expected.size.toLong(), dl_view_count(view), "count $context")
    expected.forEachIndexed { i, item ->
        assertEquals(kindOfItem(item), dl_view_kind(view, i.toLong()), "kind[$i] $context")
        assertEquals("str:" + keyOfItem(item), keyText(view, i.toLong()), "key[$i] $context")
        assertEquals(dl_slot.DL_SLOT_LOADED, dl_view_slot(view, i.toLong()), "slot[$i] $context")
    }
    assertEquals(-1, dl_view_kind(view, expected.size.toLong()), "kind past the end $context")
}

/** The host's list after each callback of a delta, from the sequential contract (`applyChange`). */
fun expectedStates(old: List<Int>, new: List<Int>, change: Change): List<List<Int>> {
    if (change !is Change.Mutations) return listOf(new, new, new)
    val states = mutableListOf(old)
    var running = old
    for (op in change.operations) {
        val singles = if (op is Mutation.Move) List(op.count) { Mutation.Move(op.fromIndex + it, op.toIndex + it) } else listOf(op)
        for (single in singles) {
            running = applyChange(running, Change.Mutations(single), new)
            states.add(running)
        }
    }
    assertEquals(new, running, "the scripted mutations produce the new list")
    states.add(new)
    return states
}

/**
 * Pushes one delta and delivers it, checking after every callback that the host's reads (count, kind, key, slot) match
 * the list the host would have after applying the callbacks so far.
 */
fun deliverChecked(src: Src, old: List<Int>, new: List<Int>, vararg ops: Mutation, expectedLog: List<String>) {
    val change = if (ops.isEmpty()) Change.Reload else Change.Mutations(ops.toList())
    val states = expectedStates(old, new, change)
    var event = 0
    Rec.log.clear()
    Rec.after = { name ->
        assertHostSees(states[minOf(event, states.lastIndex)], "after #$event $name")
        event++
    }
    src.push(new, change)
    TestHost.runUntilIdle()
    Rec.after = {}
    assertEquals(emptyList(), Rec.errors.toList())
    assertEquals(expectedLog, Rec.log.toList())
    assertEquals(states.size, event, "one check per callback")
}
