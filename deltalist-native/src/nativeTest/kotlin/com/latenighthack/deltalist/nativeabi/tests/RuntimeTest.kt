@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import com.latenighthack.deltalist.nativeabi.DesktopDispatchers
import com.latenighthack.deltalist.nativeabi.ErrorKind
import com.latenighthack.deltalist.nativeabi.c.*
import com.latenighthack.deltalist.nativeabi.checkUiThread
import com.latenighthack.deltalist.nativeabi.isOnUiThread
import com.latenighthack.deltalist.nativeabi.violationHandler
import kotlinx.cinterop.*
import kotlinx.coroutines.*
import kotlin.concurrent.AtomicInt
import kotlin.experimental.ExperimentalNativeApi
import kotlin.coroutines.EmptyCoroutineContext
import kotlin.native.Platform
import kotlin.test.*

class DispatcherTest {
    @BeforeTest fun setUp() = TestHost.start()

    @Test
    fun immediateOnTheUiThread() {
        val scope = CoroutineScope(Job() + DesktopDispatchers.Main)
        var ran = false
        scope.launch { ran = true }
        assertTrue(ran, "launch on the UI thread runs inline, like Dispatchers.Main.immediate")
        assertEquals(0, TestHost.postCount)
        scope.cancel()
    }

    @Test
    fun dispatchPostsEvenOnTheUiThread() {
        var ran = false
        DesktopDispatchers.Main.dispatch(EmptyCoroutineContext, Runnable { ran = true })
        assertFalse(ran)
        assertEquals(1, TestHost.postCount)
        assertEquals(1, TestHost.runUntilIdle())
        assertTrue(ran)
    }

    @Test
    fun resumesFromAnotherThreadViaPost() {
        val scope = CoroutineScope(Job() + DesktopDispatchers.Main)
        val ran = AtomicInt(0)
        runBlocking {
            withContext(Dispatchers.Default) {
                assertFalse(isOnUiThread())
                scope.launch { ran.value = 1 }
            }
        }
        assertEquals(0, ran.value, "off the UI thread the coroutine waits for the host to run the post")
        assertEquals(1, TestHost.postCount)
        TestHost.runUntilIdle()
        assertEquals(1, ran.value)
        scope.cancel()
    }

    @Test
    fun trampolineKeepsRunningAfterAThrowingBlock() {
        var after = false
        DesktopDispatchers.Main.dispatch(EmptyCoroutineContext, Runnable { throw IllegalStateException("posted boom") })
        DesktopDispatchers.Main.dispatch(EmptyCoroutineContext, Runnable { after = true })
        TestHost.runUntilIdle()
        assertTrue(after)
        assertEquals(listOf("posted block: posted boom"), TestHost.unhandled)
    }

    @Test
    fun threadCheckNamesTheFunctionOffTheUiThread() {
        assertTrue(Platform.isDebugBinary, "tests link debug binaries")
        val seen = mutableListOf<String>()
        val previous = violationHandler
        violationHandler = { seen.add(it) }
        try {
            checkUiThread("dl_on_ui")
            runBlocking { withContext(Dispatchers.Default) { checkUiThread("dl_off_ui") } }
        } finally {
            violationHandler = previous
        }
        assertEquals(listOf("dl_off_ui"), seen)
    }

    @Test
    fun aRealExportedFunctionCalledOffTheUiThreadReportsItsName() {
        val seen = mutableListOf<String>()
        val previous = violationHandler
        violationHandler = { seen.add(it) } // sequential: the main thread waits for the worker
        try {
            assertEquals(0L, dl_view_count(null)) // on the UI thread: no violation
            val offThread = runBlocking {
                withContext(Dispatchers.Default) {
                    check(!isOnUiThread())
                    dl_view_count(null) // the real export, through the shim, off the UI thread
                    dl_handle_release(null)
                    "done"
                }
            }
            assertEquals("done", offThread)
        } finally {
            violationHandler = previous
        }
        assertEquals(listOf("dl_view_count", "dl_handle_release"), seen)
    }
}

class ValueTest {
    private val baseline = AtomicInt(0)

    @BeforeTest fun setUp() {
        TestHost.start()
        baseline.value = liveHandles()
    }

    @AfterTest fun tearDown() = assertEquals(baseline.value, liveHandles(), "no handle leaked")

    @Test
    fun stringReturnedByValueRoundTrips() = memScoped {
        val v = alloc<dl_value>()
        valueString(v.ptr, "héllo")
        assertEquals(dl_kind.DL_STRING, v.kind)
        assertEquals(6L, v.bytes.len, "UTF-8 length, not terminated")
        assertEquals("héllo", v.bytes.ptr!!.readBytes(v.bytes.len.toInt()).decodeToString())
        dl_value_free(v.ptr)
        assertEquals(dl_kind.DL_NULL, v.kind)
        assertNull(v.bytes.ptr)
        dl_value_free(v.ptr) // freeing a DL_NULL value is a no-op
    }

    @Test
    fun scalarsAndBytes() = memScoped {
        val v = alloc<dl_value>()
        valueInt(v.ptr, -42)
        assertEquals(dl_kind.DL_INT, v.kind)
        assertEquals(-42L, v.i)
        dl_value_free(v.ptr)
        assertEquals(dl_kind.DL_NULL, v.kind)

        valueBytes(v.ptr, byteArrayOf(0, 1, -1))
        assertEquals(dl_kind.DL_BYTES, v.kind)
        assertEquals(listOf<Byte>(0, 1, -1), v.bytes.ptr!!.readBytes(3).toList())
        dl_value_free(v.ptr)
        assertEquals(dl_kind.DL_NULL, v.kind)
        dl_value_free(null)
    }

    @Test
    fun freeingAHandleValueReleasesIt() = memScoped {
        val v = alloc<dl_value>()
        valueHandle(v.ptr, 7)
        assertEquals(dl_kind.DL_HANDLE, v.kind)
        val handle = v.h
        assertEquals(baseline.value + 1, liveHandles())
        assertEquals(7, payloadOf(handle))
        dl_value_free(v.ptr)
        assertEquals(dl_kind.DL_NULL, v.kind)
        assertEquals(-1, payloadOf(handle), "the handle is gone")
    }

    @Test
    fun doubleReleaseOfAHandleIsANoOp() = memScoped {
        val v = alloc<dl_value>()
        valueHandle(v.ptr, 9)
        val handle = v.h
        dl_handle_release(handle)
        assertEquals(baseline.value, liveHandles())
        dl_handle_release(handle)
        dl_handle_release(null)
        assertEquals(baseline.value, liveHandles())
        assertTrue(TestHost.unhandled.isEmpty())
    }
}

class ErrorTest {
    @BeforeTest fun setUp() = TestHost.start()

    @Test
    fun messageKindAndRelease() {
        val before = liveHandles()
        val error = makeError("it broke")
        assertNotNull(error)
        assertEquals("it broke", dl_error_message(error)!!.toKString())
        assertEquals(DL_ERROR_EXCEPTION.toInt(), dl_error_kind(error))
        dl_error_release(error)
        assertEquals(before, liveHandles())
        assertNull(dl_error_message(error), "a released error has no message")
        assertEquals(0, dl_error_kind(error))
        dl_error_release(error) // second release is a no-op
        dl_error_release(null)
        assertEquals(before, liveHandles())
    }

    @Test
    fun errorKindsMatchTheHeader() {
        assertEquals(DL_ERROR_NONE.toInt(), ErrorKind.NONE)
        assertEquals(DL_ERROR_EXCEPTION.toInt(), ErrorKind.EXCEPTION)
        assertEquals(DL_ERROR_INVALID_ARGUMENT.toInt(), ErrorKind.INVALID_ARGUMENT)
        assertEquals(DL_ERROR_CANCELLED.toInt(), ErrorKind.CANCELLED)
        assertEquals(DL_ERROR_UNSUPPORTED.toInt(), ErrorKind.UNSUPPORTED)
    }

    @Test
    fun exceptionsNeverEscapeAnExportedFunction() {
        assertEquals(0, guardedNoop())
        assertEquals(-1, guardedThrow())
        assertEquals(listOf("dl_test_throws: boom"), TestHost.unhandled)
        assertEquals(0, guardedNoop(), "the runtime keeps working")
    }
}
