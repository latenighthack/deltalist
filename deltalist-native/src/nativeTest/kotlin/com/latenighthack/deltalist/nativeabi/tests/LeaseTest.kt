@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import com.latenighthack.deltalist.AbstractSoftList
import com.latenighthack.deltalist.Change
import com.latenighthack.deltalist.Delta
import com.latenighthack.deltalist.ItemLease
import com.latenighthack.deltalist.LeasedLazyList
import com.latenighthack.deltalist.Mutation.*
import com.latenighthack.deltalist.SoftList
import com.latenighthack.deltalist.SoftValue
import com.latenighthack.deltalist.nativeabi.c.*
import com.latenighthack.deltalist.nativeabi.forDesktop
import com.latenighthack.deltalist.nativeabi.itemOf
import com.latenighthack.deltalist.nativeabi.itemOrNull
import com.latenighthack.deltalist.operators.concat
import com.latenighthack.deltalist.operators.ifEmpty
import com.latenighthack.deltalist.operators.lazyMap
import cnames.structs.dl_handle_s
import cnames.structs.dl_lease_s
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.reinterpret
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.receiveAsFlow
import kotlin.concurrent.AtomicInt
import kotlin.experimental.ExperimentalNativeApi
import kotlin.test.*

/** Pin counts and requests shared by every snapshot of a [Pinned] source. */
class PinLog {
    val pins = mutableMapOf<Int, Int>()
    val requests = mutableListOf<Int>()
    var onRequest: (Int) -> Unit = {}
}

/** A paged snapshot: positions below [loaded] are present (value index*10), the rest are not loaded. */
class Pinned(override val size: Int, private val loaded: Int, private val log: PinLog) :
    AbstractSoftList<Int>(), LeasedLazyList<Int> {
    override fun softGet(index: Int): SoftValue<Int>? = when {
        index !in 0 until size -> null
        index < loaded -> SoftValue.Present(index * 10)
        else -> SoftValue.NotLoaded { log.requests.add(index); log.onRequest(index) }
    }
    override fun acquire(index: Int): SoftValue<Int> {
        val value = softGet(index) ?: SoftValue.NotLoaded()
        if (value is SoftValue.Present) log.pins[index] = (log.pins[index] ?: 0) + 1
        return value
    }
    override fun acquireItem(index: Int): ItemLease<Int>? =
        (acquire(index) as? SoftValue.Present)?.let { ItemLease(it.value) { release(index) } }
    override fun release(index: Int) {
        log.pins[index]?.let { if (it == 1) log.pins.remove(index) else log.pins[index] = it - 1 }
    }
    override fun releaseAll() { log.pins.clear() }
    override fun isAcquired(index: Int) = index in log.pins
}

class SoftSrc {
    private val channel = Channel<Delta<Int>>(Channel.UNLIMITED)
    val flow = channel.receiveAsFlow()
    fun push(items: SoftList<Int>, change: Change) { channel.trySend(Delta(items, change)) }
}

class Obj(val id: Int)

class LeaseTest {
    private val baseline = AtomicInt(0)

    @BeforeTest fun setUp() {
        TestHost.start()
        Rec.reset()
        baseline.value = liveHandles()
    }

    @AfterTest fun tearDown() {
        assertEquals(baseline.value, liveHandles(), "no handle leaked")
        assertTrue(TestHost.unhandled.isEmpty(), "no exception escaped: ${TestHost.unhandled}")
    }

    private fun intOf(lease: CPointer<dl_lease_s>?): Int? = itemOf<Int>(dl_lease_item(lease))
    private fun objOf(lease: CPointer<dl_lease_s>?): Obj? = itemOf<Obj>(dl_lease_item(lease))

    private val a = listOf(10, 20, 30, 40)

    @Test
    fun acquireGivesAnOwnedLeaseWithABorrowedItemHandle() {
        val src = Src()
        val c = collect(src.flow.forDesktop())
        src.reload(a)
        TestHost.runUntilIdle()
        val lease = dl_view_acquire(c.view, 1)
        assertNotNull(lease)
        val handle = dl_lease_item(lease)
        assertNotNull(handle)
        assertEquals(handle, dl_lease_item(lease), "the same handle on every call")
        assertEquals(20, itemOf<Int>(handle))
        assertNull(dl_view_acquire(c.view, 4), "out of range")
        assertNull(dl_view_acquire(c.view, -1), "negative")
        assertNull(dl_view_acquire(null, 0))
        dl_lease_release(lease)
        assertNull(dl_lease_item(lease), "the item handle is gone with the lease")
        c.release()
    }

    @Test
    fun itemOrNullReadsOnlyLiveItemHandlesOfTheRightType() {
        val none: CPointer<dl_handle_s>? = null
        assertNull(none.itemOrNull<Any>(), "NULL")
        val src = Src()
        val c = collect(src.flow.forDesktop())
        src.reload(a)
        TestHost.runUntilIdle()
        val lease = dl_view_acquire(c.view, 1)!!
        val handle = dl_lease_item(lease)!!
        assertEquals(20, handle.itemOrNull<Int>())
        assertEquals(20, handle.itemOrNull<Any>(), "a supertype")
        assertNull(handle.itemOrNull<String>(), "wrong type")
        assertNull(lease.reinterpret<dl_handle_s>().itemOrNull<Any>(), "a dl_lease*")
        assertNull(c.view.reinterpret<dl_handle_s>().itemOrNull<Any>(), "a dl_view*")
        assertNull(c.list.reinterpret<dl_handle_s>().itemOrNull<Any>(), "a dl_list*")
        dl_lease_release(lease)
        assertNull(handle.itemOrNull<Int>(), "released with its lease")
        c.release()
    }

    @Test
    fun aLeaseFollowsItsItemThroughAMove() {
        val src = Src()
        var mapped = 0
        val c = collect(src.flow.lazyMap { Obj(it).also { mapped++ } }.forDesktop())
        src.reload(a)
        TestHost.runUntilIdle()
        val lease = dl_view_acquire(c.view, 0)
        val obj = objOf(lease)!!
        assertEquals(1, mapped)
        src.mutate(listOf(20, 30, 10, 40), Move(0, 2))
        TestHost.runUntilIdle()
        assertSame(obj, objOf(lease), "the lease keeps its item")
        val again = dl_view_acquire(c.view, 2)
        assertSame(obj, objOf(again), "the moved row is the same pinned object")
        assertEquals(1, mapped, "no remap")
        dl_lease_release(again)
        dl_lease_release(lease)
        c.release()
    }

    @Test
    fun releaseAfterRemovalNeverEvictsAReplacement() {
        val src = Src()
        var mapped = 0
        val c = collect(src.flow.lazyMap { Obj(it).also { mapped++ } }.forDesktop())
        src.reload(a)
        TestHost.runUntilIdle()
        val old = dl_view_acquire(c.view, 1)
        val oldObj = objOf(old)!!
        src.mutate(listOf(10, 25, 30, 40), Remove(1, 1), Insert(1, 1))
        TestHost.runUntilIdle()
        val replacement = dl_view_acquire(c.view, 1)
        val replacementObj = objOf(replacement)!!
        assertNotSame(oldObj, replacementObj)
        val before = mapped
        dl_lease_release(old)
        val check = dl_view_acquire(c.view, 1)
        assertSame(replacementObj, objOf(check), "the replacement stays pinned")
        assertEquals(before, mapped)
        dl_lease_release(check)
        dl_lease_release(replacement)
        c.release()
    }

    @Test
    fun releaseAfterReload() {
        val src = Src()
        val c = collect(src.flow.forDesktop())
        src.reload(a)
        TestHost.runUntilIdle()
        val lease = dl_view_acquire(c.view, 3)
        src.reload(listOf(70, 80))
        TestHost.runUntilIdle()
        assertEquals(40, intOf(lease), "the lease still holds its item")
        dl_lease_release(lease)
        assertNull(dl_view_acquire(c.view, 3))
        assertNotNull(dl_view_acquire(c.view, 1)?.also { dl_lease_release(it) })
        c.release()
    }

    @Test
    fun aSuccessorAcquiredBeforeTheReleaseKeepsTheItemPinned() {
        val src = Src()
        var mapped = 0
        val c = collect(src.flow.lazyMap { Obj(it).also { mapped++ } }.forDesktop())
        src.reload(a)
        TestHost.runUntilIdle()
        val first = dl_view_acquire(c.view, 2)
        val obj = objOf(first)!!
        val successor = dl_view_acquire(c.view, 2)
        dl_lease_release(first)
        val third = dl_view_acquire(c.view, 2)
        assertSame(obj, objOf(third), "still the cached object")
        assertEquals(1, mapped)
        dl_lease_release(third)
        dl_lease_release(successor)
        val fresh = dl_view_acquire(c.view, 2)
        assertNotSame(obj, objOf(fresh), "unpinned after the last release: remapped")
        assertEquals(2, mapped)
        dl_lease_release(fresh)
        c.release()
    }

    @Test
    fun aDoubleReleaseIsANoOp() {
        val log = PinLog()
        val source = SoftSrc()
        val c = collect(source.flow.forDesktop())
        source.push(Pinned(4, 4, log), Change.Reload)
        TestHost.runUntilIdle()
        val one = dl_view_acquire(c.view, 1)
        val two = dl_view_acquire(c.view, 1)
        assertEquals(mapOf(1 to 2), log.pins)
        dl_lease_release(one)
        assertEquals(mapOf(1 to 1), log.pins)
        dl_lease_release(one)
        assertEquals(mapOf(1 to 1), log.pins, "the second release did not take the other owner's pin")
        dl_lease_release(two)
        assertTrue(log.pins.isEmpty())
        c.release()
    }

    @Test
    fun releaseAfterTheViewWasReleasedIsANoOp() {
        val log = PinLog()
        val source = SoftSrc()
        val c = collect(source.flow.forDesktop())
        source.push(Pinned(4, 4, log), Change.Reload)
        TestHost.runUntilIdle()
        val one = dl_view_acquire(c.view, 0)
        val two = dl_view_acquire(c.view, 0)
        assertEquals(mapOf(0 to 2), log.pins)
        dl_view_release(c.view)
        assertTrue(log.pins.isEmpty(), "dl_view_release released the tracked leases")
        assertNull(dl_lease_item(one), "no item once the lease is released")
        dl_lease_release(one)
        dl_lease_release(two)
        assertTrue(log.pins.isEmpty())
        dl_list_release(c.list)
    }

    @Test
    fun releasingTheViewReleasesLeasesTheHostNeverReleased() {
        val log = PinLog()
        val source = SoftSrc()
        val c = collect(source.flow.forDesktop())
        source.push(Pinned(4, 4, log), Change.Reload)
        TestHost.runUntilIdle()
        val leases = (0..3).map { dl_view_acquire(c.view, it.toLong()) }
        assertEquals(4, log.pins.size)
        // Only the view is released; each lease handle is still owned by the host (and freed here), its pin is not.
        dl_view_release(c.view)
        assertTrue(log.pins.isEmpty())
        leases.forEach { dl_lease_release(it) }
        dl_list_release(c.list)
    }

    @Test
    fun anAcquireAfterTheViewWasReleasedFindsNothing() {
        val src = Src()
        val c = collect(src.flow.forDesktop())
        src.reload(a)
        TestHost.runUntilIdle()
        dl_view_release(c.view)
        assertNull(dl_view_acquire(c.view, 0))
        dl_list_release(c.list)
    }

    @Test
    fun unloadedSlotsHaveNoLeaseAndAcquireNeverRequests() {
        val log = PinLog()
        val source = SoftSrc()
        val c = collect(source.flow.forDesktop(kind = { 5 }))
        source.push(Pinned(4, 2, log), Change.Reload)
        TestHost.runUntilIdle()
        assertEquals(dl_slot.DL_SLOT_LOADED, dl_view_slot(c.view, 1))
        assertEquals(dl_slot.DL_SLOT_NOT_LOADED, dl_view_slot(c.view, 2))
        assertEquals(-1, dl_view_kind(c.view, 2))
        assertNull(dl_view_acquire(c.view, 2))
        assertNull(dl_view_acquire(c.view, 3))
        assertEquals(emptyList(), log.requests, "acquire never requests")
        c.release()
    }

    @Test
    fun requestLoadsAPageAndALaterDeltaMakesTheSlotAvailable() {
        val log = PinLog()
        val source = SoftSrc()
        log.onRequest = { source.push(Pinned(4, 4, log), Change.Mutations(listOf(Update(2, 2)))) }
        val c = collect(source.flow.forDesktop())
        source.push(Pinned(4, 2, log), Change.Reload)
        TestHost.runUntilIdle()
        dl_view_request(c.view, 0) // loaded: nothing to request
        dl_view_request(c.view, 9) // out of range
        assertEquals(emptyList(), log.requests)
        dl_view_request(c.view, 2)
        assertEquals(listOf(2), log.requests)
        assertEquals(dl_slot.DL_SLOT_NOT_LOADED, dl_view_slot(c.view, 2), "the page arrives with a delta, not inline")
        assertEquals(emptyList(), log.pins.keys.toList(), "request never acquires")
        Rec.log.clear()
        TestHost.runUntilIdle()
        assertEquals(listOf("begin", "update(2,2)", "end"), Rec.log)
        assertEquals(dl_slot.DL_SLOT_LOADED, dl_view_slot(c.view, 2))
        val lease = dl_view_acquire(c.view, 2)
        assertEquals(20, intOf(lease))
        dl_lease_release(lease)
        c.release()
    }

    @Test
    fun aDeltaThatLeavesTheSlotUnloadedCanBeRequestedAgain() {
        val log = PinLog()
        val source = SoftSrc()
        val c = collect(source.flow.forDesktop())
        source.push(Pinned(4, 2, log), Change.Reload)
        TestHost.runUntilIdle()
        dl_view_request(c.view, 3)
        source.push(Pinned(4, 2, log), Change.Mutations(listOf(Update(0, 1))))
        TestHost.runUntilIdle()
        assertEquals(dl_slot.DL_SLOT_NOT_LOADED, dl_view_slot(c.view, 3))
        dl_view_request(c.view, 3)
        assertEquals(listOf(3, 3), log.requests)
        c.release()
    }

    @Test
    fun visibleRangeRequestsEveryUnloadedPositionWithoutAcquiring() {
        val log = PinLog()
        val source = SoftSrc()
        val c = collect(source.flow.forDesktop())
        source.push(Pinned(6, 2, log), Change.Reload)
        TestHost.runUntilIdle()
        dl_view_visible_range(c.view, 1, 3)
        assertEquals(listOf(2, 3), log.requests)
        dl_view_visible_range(c.view, -5, 99)
        assertEquals(listOf(2, 3, 2, 3, 4, 5), log.requests, "clamped to the list; stateless like React's visibleRange")
        dl_view_visible_range(c.view, 4, 2)
        dl_view_visible_range(c.view, 0, 1)
        assertEquals(6, log.requests.size, "an empty or fully loaded range requests nothing")
        assertTrue(log.pins.isEmpty(), "no acquires")
        c.release()
    }

    @Test
    fun visibleRangeOnAnEmptyOrReleasedViewDoesNothing() {
        val src = Src()
        val c = collect(src.flow.forDesktop())
        dl_view_visible_range(c.view, 0, 10)
        src.reload(emptyList())
        TestHost.runUntilIdle()
        dl_view_visible_range(c.view, 0, 10)
        dl_view_request(c.view, 0)
        c.release()
        dl_view_visible_range(c.view, 0, 10)
    }

    @Test
    fun lazyMapIfEmptyConcatKeepsAcquisitionAndReleaseCounts() {
        val head = Src()
        val tail = Src()
        var mapped = 0
        var placeholders = 0
        val flow = head.flow.lazyMap { Obj(it).also { mapped++ } }
            .ifEmpty { Obj(-1).also { placeholders++ } }
            .concat(tail.flow.lazyMap { Obj(it) })
        val c = collect(flow.forDesktop())
        head.reload(emptyList())
        tail.reload(listOf(7))
        TestHost.runUntilIdle()
        assertEquals(2L, dl_view_count(c.view))
        assertEquals(dl_slot.DL_SLOT_LOADED, dl_view_slot(c.view, 0))
        assertEquals(0, mapped, "reads of the slot state never map")
        val placeholder = dl_view_acquire(c.view, 0)
        assertEquals(-1, objOf(placeholder)!!.id)
        val tailLease = dl_view_acquire(c.view, 1)
        assertEquals(7, objOf(tailLease)!!.id)

        head.reload(listOf(1, 2, 3))
        TestHost.runUntilIdle()
        assertEquals(4L, dl_view_count(c.view))
        assertEquals(0, mapped, "no row was mapped until acquired")
        val one = dl_view_acquire(c.view, 1)
        val oneAgain = dl_view_acquire(c.view, 1)
        assertEquals(1, mapped, "one mapping per pinned item")
        assertSame(objOf(one), objOf(oneAgain))
        assertEquals(3, objOf(dl_view_acquire(c.view, 3)!!.also { dl_lease_release(it) })?.id ?: 3)
        dl_lease_release(one)
        val third = dl_view_acquire(c.view, 1)
        assertEquals(1, mapped, "a remaining owner keeps it pinned")
        dl_lease_release(third)
        dl_lease_release(oneAgain)
        val remapped = dl_view_acquire(c.view, 1)
        assertEquals(2, mapped, "after every owner released, the item maps again")
        dl_lease_release(remapped)
        dl_lease_release(placeholder)
        dl_lease_release(tailLease)
        c.release()
    }
}
