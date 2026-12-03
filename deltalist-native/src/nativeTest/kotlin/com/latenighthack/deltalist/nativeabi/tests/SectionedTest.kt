@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import com.latenighthack.deltalist.Mutation
import com.latenighthack.deltalist.SectionMutation
import com.latenighthack.deltalist.SectionedChange
import com.latenighthack.deltalist.SectionedDelta
import com.latenighthack.deltalist.nativeabi.c.*
import com.latenighthack.deltalist.nativeabi.forDesktop
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.flow.flow
import kotlin.concurrent.AtomicInt
import kotlin.experimental.ExperimentalNativeApi
import kotlin.test.*

class SectionedTest {
    private val baseline = AtomicInt(0)

    @BeforeTest fun setUp() {
        TestHost.start()
        SRec.reset()
        baseline.value = liveHandles()
    }

    @AfterTest fun tearDown() {
        assertEquals(baseline.value, liveHandles(), "no handle leaked")
        assertTrue(TestHost.unhandled.isEmpty() || failureExpected, "no exception escaped: ${TestHost.unhandled}")
    }

    private var failureExpected = false

    // Headers are ids with a revision (10 -> 11 is an update); items are `id * 10 + revision`.
    private val s10 = Sec(10, listOf(100, 110, 120))
    private val s20 = Sec(20, listOf(200, 210))
    private val s30 = Sec(30, listOf(300))
    private val base = listOf(s10, s20, s30)

    private fun started(initial: List<Sec> = base): Triple<SSrc, SCollected, KeyOracle> {
        val src = SSrc()
        val c = collectSectioned(sectionedList(src))
        src.reload(initial)
        TestHost.runUntilIdle()
        val keys = KeyOracle()
        assertSectionedHostSees(initial, keys, "after the first delivery")
        SRec.log.clear()
        return Triple(src, c, keys)
    }

    private fun sections(vararg ops: SectionMutation) = SectionedChange.Sections(ops.toList())
    private fun items(section: Int, vararg ops: Mutation) = SectionedChange.Items(section, ops.toList())

    @Test
    fun firstDeliveryIsAReloadAndNeverInsideCollect() {
        val src = SSrc()
        src.sections(base, SectionMutation.Insert(0, 3)) // a mutation first becomes a reload: nothing to apply it to
        val c = collectSectioned(sectionedList(src))
        assertEquals(emptyList(), SRec.log, "callbacks never run inside dl_sectioned_collect")
        assertEquals(0L, dl_sview_section_count(c.view))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload", "end"), SRec.log)
        assertSectionedHostSees(base, KeyOracle(), "after the first delivery")
        c.release()
    }

    @Test
    fun sectionInsert() {
        val (src, c, keys) = started()
        val new = listOf(s10, Sec(40, listOf(400, 410)), Sec(50, emptyList()), s20, s30)
        deliverSectionedChecked(src, base, new, sections(SectionMutation.Insert(1, 2)), keys,
            listOf("begin", "sections_inserted(1,2)", "end"))
        c.release()
    }

    @Test
    fun sectionRemove() {
        val (src, c, keys) = started()
        deliverSectionedChecked(src, base, listOf(s10, s30), sections(SectionMutation.Remove(1, 1)), keys,
            listOf("begin", "sections_removed(1,1)", "end"))
        c.release()
    }

    @Test
    fun sectionMove() {
        val (src, c, keys) = started()
        deliverSectionedChecked(src, base, listOf(s20, s30, s10), sections(SectionMutation.Move(0, 2)), keys,
            listOf("begin", "section_moved(0,2)", "end"))
        c.release()
    }

    @Test
    fun severalSectionMovesAreDeliveredAsSingleMovesInRunningCoordinates() {
        val (src, c, keys) = started()
        // [s10,s20,s30] -> move(0,2) [s20,s30,s10] -> move(0,1) [s30,s20,s10]
        deliverSectionedChecked(src, base, listOf(s30, s20, s10),
            sections(SectionMutation.Move(0, 2), SectionMutation.Move(0, 1)), keys,
            listOf("begin", "section_moved(0,2)", "section_moved(0,1)", "end"))
        c.release()
    }

    @Test
    fun sectionUpdateKeepsTheSectionKeyAndItsRows() {
        val (src, c, keys) = started()
        val updated = Sec(21, s20.items)
        deliverSectionedChecked(src, base, listOf(s10, updated, s30), sections(SectionMutation.Update(1)), keys,
            listOf("begin", "section_updated(1)", "end"))
        c.release()
    }

    @Test
    fun mixedSectionMutationsInOneDeltaAreCheckedStepByStep() {
        val (src, c, keys) = started()
        val s40 = Sec(40, listOf(400))
        // insert s40 at 2 -> [10,20,40,30]; remove s20 -> [10,40,30]; move s30 to 0 -> [30,10,40]; update s10 -> [30,11,40]
        val s11 = Sec(11, s10.items)
        deliverSectionedChecked(src, base, listOf(s30, s11, s40),
            sections(
                SectionMutation.Insert(2, 1), SectionMutation.Remove(1, 1),
                SectionMutation.Move(2, 0), SectionMutation.Update(1),
            ), keys,
            listOf("begin", "sections_inserted(2,1)", "sections_removed(1,1)", "section_moved(2,0)",
                "section_updated(1)", "end"))
        c.release()
    }

    @Test
    fun itemInsertRemoveUpdateMovePerSection() {
        val (src, c, keys) = started()
        // Section 0: insert two rows at 1.
        val a = listOf(Sec(10, listOf(100, 130, 140, 110, 120)), s20, s30)
        deliverSectionedChecked(src, base, a, items(0, Mutation.Insert(1, 2)), keys,
            listOf("begin", "items(0,insert,1,2)", "end"))
        // Section 1: remove its first row.
        val b = listOf(a[0], Sec(20, listOf(210)), s30)
        deliverSectionedChecked(src, a, b, items(1, Mutation.Remove(0, 1)), keys,
            listOf("begin", "items(1,remove,0,1)", "end"))
        // Section 0: update row 2 (revision 1: same id, same key).
        val c2 = listOf(Sec(10, listOf(100, 130, 141, 110, 120)), b[1], s30)
        deliverSectionedChecked(src, b, c2, items(0, Mutation.Update(2, 1)), keys,
            listOf("begin", "items(0,update,2,1)", "end"))
        // Section 0: move row 4 to the front.
        val d = listOf(Sec(10, listOf(120, 100, 130, 141, 110)), b[1], s30)
        deliverSectionedChecked(src, c2, d, items(0, Mutation.Move(4, 0)), keys,
            listOf("begin", "items(0,move,4,0)", "end"))
        c.release()
    }

    @Test
    fun aMultiItemMoveIsDeliveredAsSingleMovesInRunningCoordinates() {
        val src = SSrc()
        val c = collectSectioned(sectionedList(src))
        val four = listOf(Sec(10, listOf(100, 110, 120, 130)), s20)
        src.reload(four)
        TestHost.runUntilIdle()
        val keys = KeyOracle()
        assertSectionedHostSees(four, keys, "first")
        // [100,110,120,130]: move(0,2) -> [110,120,100,130]; move(1,3) -> [110,100,130,120]
        deliverSectionedChecked(src, four, listOf(Sec(10, listOf(110, 100, 130, 120)), s20), items(0, Mutation.Move(0, 2, count = 2)), keys,
            listOf("begin", "items(0,move,0,2)", "items(0,move,1,3)", "end"))
        c.release()
    }

    @Test
    fun runningItemCoordinatesAcrossAMultiStepItemDelta() {
        val (src, c, keys) = started(listOf(Sec(10, listOf(100, 110, 120, 130, 140)), s20))
        val before = listOf(Sec(10, listOf(100, 110, 120, 130, 140)), s20)
        val fresh = listOf(Sec(10, listOf(150, 160, 110, 121, 140, 130)), s20)
        deliverSectionedChecked(src, before, fresh, items(0,
            Mutation.Insert(0, 2), // [150,160,100,110,120,130,140]
            Mutation.Remove(2, 1), // [150,160,110,120,130,140]
            Mutation.Move(5, 4),   // [150,160,110,120,140,130]
            Mutation.Update(3, 1), // row 3 is 121 now
        ), keys,
            listOf("begin", "items(0,insert,0,2)", "items(0,remove,2,1)", "items(0,move,5,4)", "items(0,update,3,1)", "end"))
        c.release()
    }

    @Test
    fun mixedSectionAndItemDeltasInSequenceAgainstTheOracle() {
        val (src, c, keys) = started()
        var model = base
        fun step(new: List<Sec>, change: SectionedChange, log: List<String>) {
            deliverSectionedChecked(src, model, new, change, keys, log)
            model = new
        }
        // A new section, then rows into it.
        val s40 = Sec(40, listOf(400))
        step(listOf(s10, s40, s20, s30), sections(SectionMutation.Insert(1, 1)), listOf("begin", "sections_inserted(1,1)", "end"))
        step(listOf(s10, Sec(40, listOf(400, 410, 420)), s20, s30), items(1, Mutation.Insert(1, 2)),
            listOf("begin", "items(1,insert,1,2)", "end"))
        // Move that section to the end; its rows follow it and keep their keys.
        step(listOf(s10, s20, s30, Sec(40, listOf(400, 410, 420))), sections(SectionMutation.Move(1, 3)),
            listOf("begin", "section_moved(1,3)", "end"))
        // Item changes address the section where the host has it now.
        step(listOf(s10, s20, s30, Sec(40, listOf(420, 400, 411))), items(3, Mutation.Move(2, 0), Mutation.Update(2, 1)),
            listOf("begin", "items(3,move,2,0)", "items(3,update,2,1)", "end"))
        // Remove the first section: the last one is now at 2.
        step(listOf(s20, s30, Sec(40, listOf(420, 400, 411))), sections(SectionMutation.Remove(0, 1)),
            listOf("begin", "sections_removed(0,1)", "end"))
        step(listOf(s20, s30, Sec(40, listOf(420, 411))), items(2, Mutation.Remove(1, 1)),
            listOf("begin", "items(2,remove,1,1)", "end"))
        c.release()
    }

    @Test
    fun reloadDelta() {
        val (src, c, keys) = started()
        // s20 keeps its header (so its key); every row key is regenerated.
        val new = listOf(Sec(60, listOf(600)), s20)
        deliverSectionedChecked(src, base, new, SectionedChange.Reload, keys, listOf("begin", "reload", "end"))
        c.release()
    }

    @Test
    fun sectionKeysSurviveAReloadForEqualHeadersOnly() {
        val (src, c, _) = started()
        val before = List(3) { sectionKeyText(c.view, it.toLong()) }
        src.reload(listOf(s30, Sec(21, s20.items), s10))
        TestHost.runUntilIdle()
        assertEquals(before[2], sectionKeyText(c.view, 0), "s30 kept its key")
        assertEquals(before[0], sectionKeyText(c.view, 2), "s10 kept its key")
        assertFalse(sectionKeyText(c.view, 1) in before, "a changed header is a new section")
        c.release()
    }

    @Test
    fun aChangeThatDoesNotFitBecomesAReload() {
        val (src, c, _) = started()
        // Remove past the end of the sections the host has.
        src.sections(listOf(s10), SectionMutation.Remove(5, 1))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload", "end"), SRec.log)
        assertSectionedHostSees(listOf(s10), null, "after the fallback reload")
        SRec.log.clear()
        // An item change for a section the host does not have.
        src.items(listOf(s10), 4, Mutation.Insert(0, 1))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload", "end"), SRec.log)
        SRec.log.clear()
        // Valid ranges, but the final size disagrees with the snapshot.
        src.items(listOf(Sec(10, listOf(100, 110, 120))), 0, Mutation.Insert(0, 1))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload", "end"), SRec.log)
        assertSectionedHostSees(listOf(Sec(10, listOf(100, 110, 120))), null, "after the size-mismatch reload")
        SRec.log.clear()
        // Section mutations whose result is not the new sections.
        src.sections(listOf(s10, s20), SectionMutation.Insert(0, 1))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload", "end"), SRec.log)
        assertSectionedHostSees(listOf(s10, s20), null, "after the sections mismatch reload")
        c.release()
    }

    @Test
    fun eachSectionShowsItsContiguousLoadedPrefix() {
        val paged = listOf(Sec(10, listOf(100, 110), hidden = 3), Sec(20, listOf(200)), Sec(30, emptyList(), hidden = 2))
        val (src, c, keys) = started(paged)
        val view = c.view
        assertEquals(listOf(2L, 1L, 0L), List(3) { dl_sview_item_count(view, it.toLong()) })
        assertEquals(dl_slot.DL_SLOT_LOADED, dl_sview_item_slot(view, 0, 1))
        assertEquals(dl_slot.DL_SLOT_NOT_LOADED, dl_sview_item_slot(view, 0, 2), "the first unloaded position")
        assertEquals(-1, dl_sview_item_kind(view, 0, 2))
        assertEquals("null", itemKeyText(view, 0, 2))
        assertEquals(dl_slot.DL_SLOT_NOT_LOADED, dl_sview_item_slot(view, 2, 0))

        // A change inside the prefix with an unloaded tail behind it: a row inserted at 1 grows the prefix by one.
        val a = listOf(Sec(10, listOf(100, 120, 110), hidden = 3), paged[1], paged[2])
        deliverSectionedChecked(src, paged, a, items(0, Mutation.Insert(1, 1)), keys,
            listOf("begin", "items(0,insert,1,1)", "end"))
        // Paging: the prefix grows past its end. The host is told to re-read the section.
        val b = listOf(Sec(10, listOf(100, 120, 110, 130, 140), hidden = 1), a[1], a[2])
        SRec.log.clear()
        SRec.after = {}
        src.items(b, 0, Mutation.Update(3, 2))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "section_updated(0)", "end"), SRec.log)
        assertSectionedHostSees(b, keys, "after paging")
        c.release()
    }

    @Test
    fun aSectionChangeThatChangesASurvivingSectionsRowsIsAReload() {
        val paged = listOf(Sec(10, listOf(100), hidden = 2), s20)
        val (src, c, _) = started(paged)
        // The surviving section 10 shows 2 rows now: not described by a section mutation.
        src.sections(listOf(Sec(10, listOf(100, 110), hidden = 1), s20), SectionMutation.Update(0))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload", "end"), SRec.log)
        assertSectionedHostSees(listOf(Sec(10, listOf(100, 110), hidden = 1), s20), null, "after the reload")
        c.release()
    }

    @Test
    fun headerKindsAndKeysReadAsDlInt() {
        val (_, c, keys) = started()
        assertEquals(listOf(1, 2, 3), List(3) { dl_sview_header_kind(c.view, it.toLong()) })
        assertEquals(-1, dl_sview_header_kind(c.view, 3))
        assertEquals(-1, dl_sview_header_kind(c.view, -1))
        val sectionKeys = List(3) { sectionKeyText(c.view, it.toLong()) }
        assertEquals(3, sectionKeys.toSet().size)
        assertTrue(sectionKeys.all { it.startsWith("int:") })
        keys.check(c.view, base, "keys")
        assertEquals("null", sectionKeyText(c.view, 9))
        assertEquals(0L, dl_sview_item_count(c.view, 9))
        c.release()
    }

    @Test
    fun releaseStopsCallbacksAndCancelsCollection() {
        val cancelled = AtomicInt(0)
        val started = AtomicInt(0)
        val source = flow {
            started.value = 1
            try {
                emit(SectionedDelta(base.map { it.toSection() }, SectionedChange.Reload))
                awaitCancellation()
            } finally {
                cancelled.value = 1
            }
        }
        val c = collectSectioned(source.forDesktop())
        TestHost.runUntilIdle()
        assertEquals(1, started.value)
        assertEquals(listOf("begin", "reload", "end"), SRec.log)
        SRec.log.clear()
        dl_sview_release(c.view)
        assertEquals(1, cancelled.value, "release cancelled the collection before returning")
        assertEquals(0L, dl_sview_section_count(c.view), "a released view reads as empty")
        assertEquals(-1, dl_sview_header_kind(c.view, 0))
        TestHost.runUntilIdle()
        assertEquals(emptyList(), SRec.log)
        dl_sview_release(c.view) // second release is a no-op
        dl_slist_release(c.list)
    }

    @Test
    fun releasingInsideACallbackStopsTheRestOfTheDelta() {
        val (src, c, _) = started()
        SRec.after = { if (it == "sections_inserted(0,1)") dl_sview_release(c.view) }
        src.sections(listOf(Sec(40, listOf(400)), s10, s20, s30), SectionMutation.Insert(0, 1), SectionMutation.Update(1))
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "sections_inserted(0,1)"), SRec.log)
        dl_slist_release(c.list)
    }

    @Test
    fun aThrowingSourceReachesFailed() {
        failureExpected = true
        val source = flow<SectionedDelta<Int, Int>> {
            emit(SectionedDelta(base.map { it.toSection() }, SectionedChange.Reload))
            throw IllegalStateException("source broke")
        }
        val c = collectSectioned(source.forDesktop())
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "reload", "end", "failed(1:source broke)"), SRec.log)
        c.release()
    }

    @Test
    fun aThrowingMapperReachesFailed() {
        failureExpected = true
        val src = SSrc()
        val c = collectSectioned(src.flow.forDesktop(kind = { 0 }, headerKind = { if (it == 20) error("header broke") else 0 }))
        src.reload(base)
        TestHost.runUntilIdle()
        assertEquals(0, dl_sview_header_kind(c.view, 0))
        assertEquals(-1, dl_sview_header_kind(c.view, 1), "the throwing read answers -1")
        assertEquals(listOf("begin", "reload", "end", "failed(1:header broke)"), SRec.log)
        c.release()
    }
}
