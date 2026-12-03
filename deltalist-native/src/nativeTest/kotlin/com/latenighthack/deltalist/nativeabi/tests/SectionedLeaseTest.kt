@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import cnames.structs.dl_lease_s
import com.latenighthack.deltalist.Change
import com.latenighthack.deltalist.Mutation
import com.latenighthack.deltalist.Section
import com.latenighthack.deltalist.SectionMutation
import com.latenighthack.deltalist.SectionedChange
import com.latenighthack.deltalist.SectionedDelta
import com.latenighthack.deltalist.nativeabi.c.*
import com.latenighthack.deltalist.nativeabi.forDesktop
import com.latenighthack.deltalist.nativeabi.itemOf
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.receiveAsFlow
import kotlin.concurrent.AtomicInt
import kotlin.experimental.ExperimentalNativeApi
import kotlin.test.*

class SectionedLeaseTest {
    private val baseline = AtomicInt(0)

    @BeforeTest fun setUp() {
        TestHost.start()
        SRec.reset()
        baseline.value = liveHandles()
    }

    @AfterTest fun tearDown() {
        assertEquals(baseline.value, liveHandles(), "no handle leaked")
        assertTrue(TestHost.unhandled.isEmpty(), "no exception escaped: ${TestHost.unhandled}")
    }

    private fun intOf(lease: CPointer<dl_lease_s>?): Int? = itemOf<Int>(dl_lease_item(lease))

    private val s10 = Sec(10, listOf(100, 110, 120))
    private val s20 = Sec(20, listOf(200, 210))
    private val s30 = Sec(30, listOf(300))
    private val base = listOf(s10, s20, s30)

    private fun started(initial: List<Sec> = base): Pair<SSrc, SCollected> {
        val src = SSrc()
        val c = collectSectioned(sectionedList(src))
        src.reload(initial)
        TestHost.runUntilIdle()
        return src to c
    }

    @Test
    fun aHeaderLeaseHasTheHeaderAsItsItemHandle() {
        val (_, c) = started()
        val lease = dl_sview_acquire_header(c.view, 1)
        assertNotNull(lease)
        val handle = dl_lease_item(lease)
        assertEquals(handle, dl_lease_item(lease), "the same handle on every call")
        assertEquals(20, itemOf<Int>(handle))
        assertNull(dl_sview_acquire_header(c.view, 3), "out of range")
        assertNull(dl_sview_acquire_header(c.view, -1))
        dl_lease_release(lease)
        assertNull(dl_lease_item(lease), "the item handle is gone with the lease")
        c.release()
    }

    @Test
    fun anItemLeaseFollowsItsRowThroughAnItemMoveAndASectionMove() {
        val (src, c) = started()
        val lease = dl_sview_acquire_item(c.view, 0, 0)
        assertEquals(100, intOf(lease))
        src.items(listOf(Sec(10, listOf(110, 120, 100)), s20, s30), 0, Mutation.Move(0, 2))
        TestHost.runUntilIdle()
        assertEquals(100, intOf(lease), "the lease keeps its item")
        val moved = dl_sview_acquire_item(c.view, 0, 2)
        assertEquals(100, intOf(moved), "the moved row is at its new index")
        dl_lease_release(moved)
        src.sections(listOf(s20, Sec(10, listOf(110, 120, 100)), s30), SectionMutation.Move(0, 1))
        TestHost.runUntilIdle()
        assertEquals(100, intOf(lease))
        val again = dl_sview_acquire_item(c.view, 1, 2)
        assertEquals(100, intOf(again), "the row followed its section")
        dl_lease_release(again)
        dl_lease_release(lease)
        c.release()
    }

    @Test
    fun releasingALeaseAfterItsSectionWasRemoved() {
        val (src, c) = started()
        val item = dl_sview_acquire_item(c.view, 1, 1)
        val header = dl_sview_acquire_header(c.view, 1)
        assertEquals(210, intOf(item))
        src.sections(listOf(s10, s30), SectionMutation.Remove(1, 1))
        TestHost.runUntilIdle()
        assertEquals(210, intOf(item), "still readable until released")
        assertNull(dl_sview_acquire_item(c.view, 1, 1), "the removed row is not at that position any more")
        dl_lease_release(item)
        dl_lease_release(header)
        c.release()
    }

    @Test
    fun releasingALeaseAfterAReload() {
        val (src, c) = started()
        val lease = dl_sview_acquire_item(c.view, 0, 1)
        src.reload(listOf(Sec(60, listOf(600))))
        TestHost.runUntilIdle()
        assertEquals(110, intOf(lease))
        val fresh = dl_sview_acquire_item(c.view, 0, 0)
        assertEquals(600, intOf(fresh))
        dl_lease_release(lease)
        dl_lease_release(fresh)
        c.release()
    }

    @Test
    fun aDoubleReleaseIsANoOp() {
        val (_, c) = started()
        val lease = dl_sview_acquire_item(c.view, 0, 0)
        dl_lease_release(lease)
        dl_lease_release(lease)
        val header = dl_sview_acquire_header(c.view, 0)
        dl_lease_release(header)
        dl_lease_release(header)
        c.release()
    }

    @Test
    fun releasingTheViewReleasesTrackedLeases() {
        val log = PinLog()
        val channel = Channel<SectionedDelta<Int, Int>>(Channel.UNLIMITED)
        val c = collectSectioned(channel.receiveAsFlow().forDesktop())
        channel.trySend(SectionedDelta(listOf(Section(1, Pinned(3, 3, log)), Section(2, Pinned(2, 2, log))), SectionedChange.Reload))
        TestHost.runUntilIdle()
        val leases = listOf(dl_sview_acquire_item(c.view, 0, 0), dl_sview_acquire_item(c.view, 0, 2), dl_sview_acquire_item(c.view, 1, 1))
        val header = dl_sview_acquire_header(c.view, 0)
        assertEquals(3, log.pins.values.sum(), "each item lease pinned its row")
        dl_sview_release(c.view)
        assertTrue(log.pins.isEmpty(), "releasing the view released the pins")
        assertNull(dl_sview_acquire_item(c.view, 0, 0))
        assertNull(dl_sview_acquire_header(c.view, 0))
        leases.forEach { dl_lease_release(it) }
        dl_lease_release(header)
        dl_slist_release(c.list)
    }

    @Test
    fun requestAtTheEndOfASectionLoadsTheNextPageAndAcquireNeverRequests() {
        val log = PinLog()
        val channel = Channel<SectionedDelta<Int, Int>>(Channel.UNLIMITED)
        fun page(loaded: Int) = listOf(Section(1, Pinned(4, loaded, log)), Section(2, Pinned(1, 1, log)))
        log.onRequest = {
            channel.trySend(SectionedDelta(page(4), SectionedChange.Items(0, listOf(Mutation.Update(2, 2)))))
        }
        val c = collectSectioned(channel.receiveAsFlow().forDesktop())
        channel.trySend(SectionedDelta(page(2), SectionedChange.Reload))
        TestHost.runUntilIdle()
        assertEquals(2L, dl_sview_item_count(c.view, 0))

        assertNull(dl_sview_acquire_item(c.view, 0, 2), "the first unloaded position is outside the prefix")
        assertEquals(emptyList(), log.requests, "acquire never requests")
        dl_sview_request_item(c.view, 0, 0) // loaded
        dl_sview_request_item(c.view, 0, 9) // out of range
        dl_sview_request_item(c.view, 7, 0) // no such section
        dl_sview_request_item(c.view, 1, 1)
        assertEquals(emptyList(), log.requests)

        SRec.log.clear()
        dl_sview_request_item(c.view, 0, dl_sview_item_count(c.view, 0))
        assertEquals(listOf(2), log.requests)
        assertEquals(emptyList(), SRec.log, "the page does not arrive inside the call")
        assertEquals(2L, dl_sview_item_count(c.view, 0))
        assertEquals(emptyList(), log.pins.keys.toList(), "request never acquires")
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "section_updated(0)", "end"), SRec.log)
        assertEquals(4L, dl_sview_item_count(c.view, 0))
        val lease = dl_sview_acquire_item(c.view, 0, 3)
        assertEquals(30, intOf(lease))
        dl_lease_release(lease)
        c.release()
    }
}
