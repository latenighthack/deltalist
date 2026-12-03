@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi

import com.latenighthack.deltalist.nativeabi.c.*
import kotlinx.cinterop.*
import kotlin.experimental.ExperimentalNativeApi

/*
 * Owned dl_value construction. Strings and bytes are copied to nativeHeap; the receiver frees them with
 * dl_value_free. Handles are Kotlin objects wrapped by itemHandle().
 */

private fun copyToHeap(bytes: ByteArray): CPointer<UByteVar>? {
    if (bytes.isEmpty()) return null
    val buffer = nativeHeap.allocArray<UByteVar>(bytes.size)
    for (i in bytes.indices) buffer[i] = bytes[i].toUByte()
    return buffer
}

internal fun CPointer<dl_value>.setNull() = pointed.run { kind = dl_kind.DL_NULL }
internal fun CPointer<dl_value>.setBool(v: Boolean) = pointed.run { kind = dl_kind.DL_BOOL; b = v }
internal fun CPointer<dl_value>.setInt(v: Long) = pointed.run { kind = dl_kind.DL_INT; i = v }
internal fun CPointer<dl_value>.setDouble(v: Double) = pointed.run { kind = dl_kind.DL_DOUBLE; d = v }
internal fun CPointer<dl_value>.setString(v: String) = setBytesKind(dl_kind.DL_STRING, v.encodeToByteArray())
internal fun CPointer<dl_value>.setBytes(v: ByteArray) = setBytesKind(dl_kind.DL_BYTES, v)
internal fun CPointer<dl_value>.setHandle(item: Any) = pointed.run { kind = dl_kind.DL_HANDLE; h = itemHandle(item) }

private fun CPointer<dl_value>.setBytesKind(k: dl_kind, data: ByteArray) = pointed.run {
    kind = k
    bytes.ptr = copyToHeap(data)
    bytes.len = data.size.toLong()
}

/** Frees owned bytes, releases an owned handle, and leaves dl_kind.DL_NULL. NULL and dl_kind.DL_NULL are no-ops. */
@CName("dl_value_free")
public fun dl_value_free(value: CPointer<dl_value>?) {
    exported("dl_value_free", Unit) {
        if (value == null) return@exported
        val v = value.pointed
        when (v.kind) {
            dl_kind.DL_STRING, dl_kind.DL_BYTES -> {
                v.bytes.ptr?.let { nativeHeap.free(it) }
                v.bytes.ptr = null
                v.bytes.len = 0
            }
            dl_kind.DL_HANDLE -> {
                Handles.release(v.h, "dl_value_free")
                v.h = null
            }
            else -> {}
        }
        v.kind = dl_kind.DL_NULL
    }
}
