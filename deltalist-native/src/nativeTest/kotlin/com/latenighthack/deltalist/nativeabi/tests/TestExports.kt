@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import cnames.structs.dl_error_s
import cnames.structs.dl_handle_s
import com.latenighthack.deltalist.nativeabi.*
import com.latenighthack.deltalist.nativeabi.c.dl_value
import kotlinx.cinterop.*
import kotlin.experimental.ExperimentalNativeApi

/*
 * Helpers that stand in for the Kotlin side producing values, handles and errors for the host. They use the
 * production setters; the tests then read and free the results through the exported C functions.
 */

class TestPayload(val n: Int)

fun valueString(out: CPointer<dl_value>, text: String) = out.setString(text)
fun valueInt(out: CPointer<dl_value>, v: Long) = out.setInt(v)
fun valueBytes(out: CPointer<dl_value>, bytes: ByteArray) = out.setBytes(bytes)
fun valueHandle(out: CPointer<dl_value>, payload: Int) = out.setHandle(TestPayload(payload))
fun payloadOf(handle: CPointer<dl_handle_s>?): Int = itemOf<TestPayload>(handle)?.n ?: -1
fun liveHandles(): Int = Handles.liveCount
fun makeError(message: String): CPointer<dl_error_s> = errorHandle(IllegalStateException(message))

/** An exported-style function that throws, run through the shared guard. */
fun guardedThrow(): Int = exported("dl_test_throws", -1) { throw IllegalStateException("boom") }
fun guardedNoop(): Int = exported("dl_test_noop", -1) { 0 }
