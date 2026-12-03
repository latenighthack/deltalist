@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi

import cnames.structs.dl_error_s
import kotlinx.cinterop.ByteVar
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.allocArray
import kotlinx.cinterop.free
import kotlinx.cinterop.get
import kotlinx.cinterop.nativeHeap
import kotlinx.cinterop.set
import kotlin.experimental.ExperimentalNativeApi

/** Values of `dl_error_code` in deltalist.h (a test pins them against the generated enum). */
internal object ErrorKind {
    const val NONE = 0
    const val EXCEPTION = 1
    const val INVALID_ARGUMENT = 2
    const val CANCELLED = 3
    const val UNSUPPORTED = 4
}

/** The payload of a `dl_error`. The C message lives until the error is released. */
internal class DlError(val kind: Int, message: String, val cause: Throwable? = null) : HandleOwner {
    private var cMessage: CPointer<ByteVar>? = allocCString(message)

    val messagePointer: CPointer<ByteVar>? get() = cMessage

    override fun onRelease() {
        cMessage?.let { nativeHeap.free(it) }
        cMessage = null
    }
}

private fun allocCString(text: String): CPointer<ByteVar> {
    val bytes = text.encodeToByteArray()
    val buffer = nativeHeap.allocArray<ByteVar>(bytes.size + 1)
    for (i in bytes.indices) buffer[i] = bytes[i]
    buffer[bytes.size] = 0
    return buffer
}

/** An owned `dl_error*` for [throwable] (kind DL_ERROR_EXCEPTION). The callee releases it with dl_error_release. */
internal fun errorHandle(throwable: Throwable): CPointer<dl_error_s> =
    errorHandle(ErrorKind.EXCEPTION, throwable.message ?: throwable.toString(), throwable)

internal fun errorHandle(kind: Int, message: String, cause: Throwable? = null): CPointer<dl_error_s> =
    Handles.create(HandleKind.Error, DlError(kind, message, cause))

@CName("dl_error_message")
public fun dl_error_message(error: CPointer<dl_error_s>?): CPointer<ByteVar>? =
    exported("dl_error_message", null) { Handles.get<DlError>(error, HandleKind.Error)?.messagePointer }

@CName("dl_error_kind")
public fun dl_error_kind(error: CPointer<dl_error_s>?): Int =
    exported("dl_error_kind", 0) { Handles.get<DlError>(error, HandleKind.Error)?.kind ?: 0 }

@CName("dl_error_release")
public fun dl_error_release(error: CPointer<dl_error_s>?) {
    exported("dl_error_release", Unit) { Handles.release(error, "dl_error_release") }
}
