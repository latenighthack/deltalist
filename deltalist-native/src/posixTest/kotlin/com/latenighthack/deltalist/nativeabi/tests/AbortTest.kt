@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import com.latenighthack.deltalist.nativeabi.c.dl_view_count
import com.latenighthack.deltalist.nativeabi.isOnUiThread
import kotlinx.cinterop.*
import kotlinx.coroutines.*
import platform.posix.*
import kotlin.experimental.ExperimentalNativeApi
import kotlin.native.Platform
import kotlin.test.*

/**
 * The real abort, on posix hosts only (mingw has no fork). A forked child makes the call from a thread that is not
 * the UI thread, with the default violation handler, and must die with SIGABRT after naming the function on stderr.
 *
 * The fork happens on a worker thread, so the child's only thread is a non-UI thread: no thread has to be created in
 * the child (a forked child of a multi-threaded process has no GC or other runtime threads).
 */
class AbortTest {
    @BeforeTest fun setUp() = TestHost.start()

    @Test
    fun aCallOffTheUiThreadAbortsWithTheFunctionName() {
        assertTrue(Platform.isDebugBinary, "tests link debug binaries")
        val (status, stderrText) = runBlocking { withContext(Dispatchers.Default) { forkAndCallOffUiThread() } }
        assertTrue(WIFSIGNALED(status), "child must die from a signal, status=$status")
        assertEquals(SIGABRT, WTERMSIG(status), "child must die with SIGABRT, status=$status")
        assertTrue(
            stderrText.contains("dl_view_count"),
            "stderr must name the function, was: <$stderrText>",
        )
    }

    private fun forkAndCallOffUiThread(): Pair<Int, String> = memScoped {
        check(!isOnUiThread())
        val fds = allocArray<IntVar>(2)
        check(pipe(fds) == 0) { "pipe failed" }
        val pid = fork()
        check(pid >= 0) { "fork failed" }
        if (pid == 0) {
            // Child: only this (non-UI) thread exists. Send stderr to the pipe, then violate the contract.
            close(fds[0])
            dup2(fds[1], 2)
            dl_view_count(null)
            _exit(0) // not reached when the abort works; a clean exit fails the test
        }
        close(fds[1])
        val text = StringBuilder()
        val buf = allocArray<ByteVar>(512)
        while (true) {
            val n = read(fds[0], buf, 512.convert())
            if (n <= 0L) break
            text.append(buf.readBytes(n.toInt()).decodeToString())
        }
        close(fds[0])
        val status = alloc<IntVar>()
        check(waitpid(pid, status.ptr, 0) == pid) { "waitpid failed" }
        status.value to text.toString()
    }

    // The wait macros are not exposed as functions by cinterop on every libc, so decode the status here.
    private fun WIFSIGNALED(s: Int) = (s and 0x7f) != 0 && (s and 0x7f) != 0x7f
    private fun WTERMSIG(s: Int) = s and 0x7f
}
