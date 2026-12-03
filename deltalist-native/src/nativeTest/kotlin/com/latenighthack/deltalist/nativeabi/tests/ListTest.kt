@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import com.latenighthack.deltalist.AbstractSoftList
import com.latenighthack.deltalist.Change
import com.latenighthack.deltalist.Delta
import com.latenighthack.deltalist.Mutation.*
import com.latenighthack.deltalist.SoftValue
import com.latenighthack.deltalist.nativeabi.c.*
import com.latenighthack.deltalist.nativeabi.forDesktop
import com.latenighthack.deltalist.operators.withStableIds
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.flow.flow
import kotlin.concurrent.AtomicInt
import kotlin.experimental.ExperimentalNativeApi
import kotlin.test.*

class ListTest {
    private val baseline = AtomicInt(0)

    @BeforeTest fun setUp() {
        TestHost.start()
        Rec.reset()
        baseline.value = liveHandles()
    }

    @AfterTest fun tearDown() {
        assertEquals(baseline.value, liveHandles(), "no handle leaked")
        assertTrue(TestHost.unhandled.isEmpty() || failureExpected, "no exception escaped: ${TestHost.unhandled}")
    }

    private var failureExpected = false

    private fun keyed(src: Src) = src.flow.forDesktop(kind = ::kindOfItem, key = ::keyOfItem)

    private val a = listOf(10, 20, 30, 40)

    @Test
    fun firstDeliveryIsAlwaysAReloadAndNeverInsideCollect() {
        val src = Src()
        src.mutate(a, Insert(0, 4)) // even a mutation first becomes a reload: nothing to apply it to
        val c = collect(keyed(src))
        assertEquals(emptyList(), Rec.log, "callbacks never run inside dl_list_collect")
        assertEquals(0L, dl_view_count(c.view))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload(4)", "end"), Rec.log)
        assertHostSees(a, "after first delivery")
        c.release()
    }

    @Test
    fun insertRemoveUpdateMoveSequences() {
        val src = Src()
        val c = collect(keyed(src))
        src.reload(a)
        TestHost.runUntilIdle()

        val b = listOf(10, 50, 60, 20, 30, 40)
        deliverChecked(src, a, b, Insert(1, 2), expectedLog = listOf("begin", "insert(1,2)", "end"))
        val c2 = listOf(10, 60, 20, 30, 40)
        deliverChecked(src, b, c2, Remove(1, 1), expectedLog = listOf("begin", "remove(1,1)", "end"))
        val d = listOf(10, 61, 20, 30, 40)
        deliverChecked(src, c2, d, Update(1, 1), expectedLog = listOf("begin", "update(1,1)", "end"))
        val e = listOf(20, 10, 61, 30, 40)
        deliverChecked(src, d, e, Move(2, 0), expectedLog = listOf("begin", "move(2,0)", "end"))
        c.release()
    }

    @Test
    fun aMultiItemMoveIsDeliveredAsSingleMovesInRunningCoordinates() {
        val src = Src()
        val c = collect(keyed(src))
        src.reload(a)
        TestHost.runUntilIdle()
        // applyChange: remove(0), add(2) -> [20,30,10,40]; remove(1), add(3) -> [20,10,40,30]
        deliverChecked(src, a, listOf(20, 10, 40, 30), Move(0, 2, count = 2),
            expectedLog = listOf("begin", "move(0,2)", "move(1,3)", "end"))
        c.release()
    }

    @Test
    fun reloadDelta() {
        val src = Src()
        val c = collect(keyed(src))
        src.reload(a)
        TestHost.runUntilIdle()
        deliverChecked(src, a, listOf(70, 80), expectedLog = listOf("begin", "reload(2)", "end"))
        c.release()
    }

    @Test
    fun aChangeThatDoesNotFitBecomesAReload() {
        val src = Src()
        val c = collect(keyed(src))
        src.reload(a)
        TestHost.runUntilIdle()
        Rec.log.clear()
        // Remove past the end of the 4-row list the host has.
        src.mutate(listOf(10), Remove(7, 1))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload(1)", "end"), Rec.log)
        assertHostSees(listOf(10), "after the fallback reload")
        Rec.log.clear()
        // Valid ranges, but the final size disagrees with the snapshot.
        src.mutate(listOf(10, 20, 30), Insert(1, 1))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload(3)", "end"), Rec.log)
        assertHostSees(listOf(10, 20, 30), "after the size-mismatch reload")
        c.release()
    }

    @Test
    fun runningCoordinateReadsBetweenCallbacksOfOneDelta() {
        val src = Src()
        val c = collect(keyed(src))
        val old = listOf(10, 20, 30, 40, 50)
        src.reload(old)
        TestHost.runUntilIdle()
        // Left-to-right mutations: inserts take newItems[index]. Key 1 is removed and later inserted again (a new row
        // with an old key), and a row is moved across inserted ones, then updated.
        //   [10,20,30,40,50] insert(0,2) -> [60,70,10,20,30,40,50]; remove(2) -> [60,70,20,30,40,50]
        //   remove(2,2) -> [60,70,40,50]; move(3,2) -> [60,70,50,40]; insert(3) -> [60,70,50,11,40]
        //   update(4) -> [60,70,50,11,41]
        deliverChecked(
            src, old, listOf(60, 70, 50, 11, 41),
            Insert(0, 2), Remove(2, 1), Remove(2, 2), Move(3, 2), Insert(3, 1), Update(4, 1),
            expectedLog = listOf(
                "begin", "insert(0,2)", "remove(2,1)", "remove(2,2)", "move(3,2)", "insert(3,1)", "update(4,1)", "end",
            ),
        )
        c.release()
    }

    @Test
    fun releaseStopsCallbacksAndCancelsCollection() {
        val cancelled = AtomicInt(0)
        val started = AtomicInt(0)
        val source = flow {
            started.value = 1
            try {
                emit(Delta(a, Change.Reload))
                awaitCancellation()
            } finally {
                cancelled.value = 1
            }
        }
        val c = collect(source.forDesktop(kind = ::kindOfItem))
        TestHost.runUntilIdle()
        assertEquals(1, started.value)
        assertEquals(listOf("begin", "reload(4)", "end"), Rec.log)
        Rec.log.clear()
        dl_view_release(c.view)
        assertEquals(1, cancelled.value, "release cancelled the collection before returning")
        assertEquals(0L, dl_view_count(c.view), "a released view reads as empty")
        TestHost.runUntilIdle()
        assertEquals(emptyList(), Rec.log)
        dl_view_release(c.view) // second release is a no-op
        dl_list_release(c.list)
    }

    @Test
    fun releasingInsideACallbackStopsTheRestOfTheDelta() {
        val src = Src()
        val c = collect(keyed(src))
        src.reload(a)
        TestHost.runUntilIdle()
        Rec.log.clear()
        Rec.after = { if (it == "insert(0,1)") dl_view_release(c.view) }
        src.mutate(listOf(60, 10, 20, 30), Insert(0, 1), Update(1, 1), Remove(3, 1))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "insert(0,1)"), Rec.log)
        dl_list_release(c.list)
    }

    @Test
    fun aThrowingSourceReachesFailed() {
        failureExpected = true
        val source = flow<Delta<Int>> {
            emit(Delta(a, Change.Reload))
            throw IllegalStateException("source broke")
        }
        val c = collect(source.forDesktop())
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload(4)", "end", "failed(1:source broke)"), Rec.log)
        c.release()
    }

    @Test
    fun aThrowingKindMapperReachesFailed() {
        failureExpected = true
        val src = Src()
        val c = collect(src.flow.forDesktop(kind = { if (it == 20) error("kind broke") else 0 }))
        src.reload(a)
        TestHost.runUntilIdle()
        assertEquals(0, dl_view_kind(c.view, 0))
        assertEquals(-1, dl_view_kind(c.view, 1), "the throwing read answers -1")
        assertEquals(listOf("begin", "reload(4)", "end", "failed(1:kind broke)"), Rec.log)
        c.release()
    }

    @Test
    fun aThrowingKeyMapperReachesFailed() {
        failureExpected = true
        val src = Src()
        val c = collect(src.flow.forDesktop(key = { if (it == 20) error("key broke") else it }))
        src.reload(a)
        TestHost.runUntilIdle()
        assertEquals("int:10", keyText(c.view, 0))
        assertEquals("null", keyText(c.view, 1))
        assertEquals(listOf("begin", "reload(4)", "end", "failed(1:key broke)"), Rec.log)
        c.release()
    }

    @Test
    fun explicitKeysCrossAsIntOrString() {
        val src = Src()
        val c = collect(src.flow.forDesktop(key = { if (it < 25) it.toLong() * 100 else "s$it" }))
        src.reload(a)
        TestHost.runUntilIdle()
        assertEquals(listOf("int:1000", "int:2000", "str:s30", "str:s40"), List(4) { keyText(c.view, it.toLong()) })
        assertEquals("null", keyText(c.view, 4), "out of range")
        c.release()

        val other = Src()
        val c2 = collect(other.flow.forDesktop<Int>(key = { it % 3 }))
        other.reload(listOf(4))
        TestHost.runUntilIdle()
        assertEquals("int:1", keyText(c2.view, 0), "Int maps to DL_INT")
        c2.release()

        val c3 = collect(other.flow.forDesktop<Int>(key = { it / 2.0 }))
        other.reload(listOf(3))
        TestHost.runUntilIdle()
        assertEquals("str:1.5", keyText(c3.view, 0), "other types map to their toString as DL_STRING")
        c3.release()
    }

    @Test
    fun defaultKeysUseStableIdsOfStableItems() {
        val src = Src()
        val c = collect(src.flow.withStableIds().forDesktop(kind = { it.value % 3 }))
        src.reload(a)
        TestHost.runUntilIdle()
        val first = List(4) { keyText(c.view, it.toLong()) }
        assertEquals(listOf("int:0", "int:1", "int:2", "int:3"), first)
        src.mutate(listOf(20, 10, 30, 40), Move(1, 0))
        TestHost.runUntilIdle()
        assertEquals(listOf("int:1", "int:0", "int:2", "int:3"), List(4) { keyText(c.view, it.toLong()) }, "ids follow moves")
        c.release()
    }

    @Test
    fun defaultKeysWithoutIdsAreSynthesizedAndFollowTheItem() {
        val src = Src()
        val c = collect(src.flow.forDesktop())
        src.reload(a)
        TestHost.runUntilIdle()
        val first = List(4) { keyText(c.view, it.toLong()) }
        assertEquals(4, first.toSet().size)
        assertTrue(first.all { it.startsWith("int:") })

        src.mutate(listOf(20, 10, 30, 40), Move(1, 0))
        TestHost.runUntilIdle()
        val moved = List(4) { keyText(c.view, it.toLong()) }
        assertEquals(listOf(first[1], first[0], first[2], first[3]), moved)

        src.mutate(listOf(20, 10, 30, 40, 50), Insert(4, 1))
        TestHost.runUntilIdle()
        val inserted = List(5) { keyText(c.view, it.toLong()) }
        assertEquals(moved, inserted.take(4))
        assertFalse(inserted[4] in first, "an inserted row gets a new key")

        src.reload(listOf(20, 10, 30, 40, 50))
        TestHost.runUntilIdle()
        val reloaded = List(5) { keyText(c.view, it.toLong()) }
        assertTrue(reloaded.none { it in inserted }, "a reload regenerates keys, never reusing one")
        c.release()
    }

    private class Gappy(override val size: Int) : AbstractSoftList<Int>() {
        override fun softGet(index: Int): SoftValue<Int>? = when {
            index !in 0 until size -> null
            index == 1 -> SoftValue.NotLoaded()
            else -> SoftValue.Present(index * 10)
        }
    }

    @Test
    fun unloadedSlotsHaveNoKindOrKey() {
        val source = flow { emit(Delta(Gappy(3), Change.Reload)) }
        val c = collect(source.forDesktop(kind = { 7 }, key = { "x$it" }))
        TestHost.runUntilIdle()
        assertEquals(3L, dl_view_count(c.view))
        assertEquals(dl_slot.DL_SLOT_LOADED, dl_view_slot(c.view, 0))
        assertEquals(dl_slot.DL_SLOT_NOT_LOADED, dl_view_slot(c.view, 1))
        assertEquals(dl_slot.DL_SLOT_NOT_LOADED, dl_view_slot(c.view, 9), "out of range")
        assertEquals(7, dl_view_kind(c.view, 0))
        assertEquals(-1, dl_view_kind(c.view, 1))
        assertEquals("str:x0", keyText(c.view, 0))
        assertEquals("null", keyText(c.view, 1))
        c.release()
    }

    @Test
    fun keyReadsThroughTheInlineWrapperOnARealView() {
        val src = Src()
        val c = collect(src.flow.forDesktop(key = { if (it % 2 == 0) it * 10L else "key-$it" }))
        src.reload(listOf(0, 1, 2, 3, 4))
        TestHost.runUntilIdle()
        assertEquals("int:40", keyText(c.view, 4))
        assertEquals("str:key-3", keyText(c.view, 3))
        c.release()
    }
}
