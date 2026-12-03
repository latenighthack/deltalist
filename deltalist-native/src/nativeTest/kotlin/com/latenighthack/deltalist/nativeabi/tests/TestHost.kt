@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import com.latenighthack.deltalist.nativeabi.DesktopRuntime
import com.latenighthack.deltalist.nativeabi.c.dl_runtime_init
import kotlinx.cinterop.COpaquePointer
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.CFunction
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.invoke
import kotlinx.cinterop.staticCFunction
import kotlin.concurrent.AtomicReference
import kotlin.concurrent.AtomicInt
import kotlin.experimental.ExperimentalNativeApi

/**
 * The test harness `post`: the host's UI-thread queue, drained by the tests. `post` may be called from any thread
 * (it appends with a compare-and-set), the queue is drained on the test thread, which plays the UI thread.
 *
 * Later list tests reuse this: call [TestHost.start] in setup, then [TestHost.runUntilIdle] to deliver everything
 * the Kotlin side posted, as a host event loop would.
 */
object TestHost {
    private class Posted(val run: CPointer<CFunction<(COpaquePointer?) -> Unit>>?, val arg: COpaquePointer?)

    private val pending = AtomicReference<List<Posted>>(emptyList())

    /** Number of posts since [start]. */
    val postCount: Int get() = posts.value
    private val posts = AtomicInt(0)

    val pendingCount: Int get() = pending.value.size

    private fun enqueue(run: CPointer<CFunction<(COpaquePointer?) -> Unit>>?, arg: COpaquePointer?) {
        while (true) {
            val old = pending.value
            if (pending.compareAndSet(old, old + Posted(run, arg))) break
        }
        posts.incrementAndGet()
    }

    private val postFn = staticCFunction<CPointer<CFunction<(COpaquePointer?) -> Unit>>?, COpaquePointer?, Unit> { run, arg ->
        TestHost.enqueue(run, arg)
    }

    /** Makes the calling thread the UI thread through the exported `dl_runtime_init`, with an empty queue. */
    fun start() {
        DesktopAbiTestBinding.ensure()
        pending.value = emptyList()
        posts.value = 0
        DesktopRuntime.unhandledHandler = { name, t -> unhandled.add("$name: ${t.message}") }
        unhandled.clear()
        dl_runtime_init(postFn, null)
    }

    /** Exceptions caught at the boundary since [start]. */
    val unhandled = mutableListOf<String>()

    /** Runs posted work, including work posted while running, until the queue is empty. Returns how many ran. */
    fun runUntilIdle(limit: Int = 10_000): Int {
        var ran = 0
        while (ran < limit) {
            val batch = pending.value
            if (batch.isEmpty()) return ran
            if (!pending.compareAndSet(batch, batch.drop(1))) continue
            val item = batch.first()
            item.run!!.invoke(item.arg)
            ran++
        }
        error("post queue never became idle after $limit runs")
    }
}
