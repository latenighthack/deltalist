@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi

import cnames.structs.dl_handle_s
import kotlinx.cinterop.COpaquePointer
import kotlinx.cinterop.CPointed
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.StableRef
import kotlinx.cinterop.asStableRef
import kotlinx.cinterop.toCPointer
import kotlinx.cinterop.toLong
import kotlin.experimental.ExperimentalNativeApi
import kotlin.native.Platform

/** What a handle points at. Used to reject a pointer of the wrong struct type instead of misreading it. */
internal enum class HandleKind { Item, Error, List, View, Lease, SectionedList, SectionedView }

/** Implemented by handle payloads that must stop work or free memory when the host releases them. */
internal interface HandleOwner {
    fun onRelease()
}

/** The object a StableRef keeps alive for one handle. */
internal class Holder(val kind: HandleKind, val value: Any)

/**
 * Registry of live handles. A handle is `StableRef(Holder)` exposed as an opaque pointer of the struct type the
 * header declares for it. The live set makes release-once exact: the StableRef is disposed on the first release
 * and a later release of the same address is a no-op that logs in debug builds, instead of touching a disposed
 * ref. (If the host releases a stale pointer after the address was reused for a new handle, that is a host bug no
 * registry can distinguish; the ABI requires exactly one release.)
 */
internal object Handles {
    private val live = HashSet<Long>()

    val liveCount: Int get() = live.size

    fun <P : CPointed> create(kind: HandleKind, value: Any): CPointer<P> {
        val ref = StableRef.create(Holder(kind, value))
        val pointer = ref.asCPointer()
        live.add(pointer.toLong())
        @Suppress("UNCHECKED_CAST")
        return pointer as CPointer<P>
    }

    /** The payload of a live handle of [kind], or null for NULL, a released handle or a handle of another kind. */
    fun <T : Any> get(pointer: CPointer<*>?, kind: HandleKind): T? {
        if (pointer == null || pointer.toLong() !in live) return null
        val holder = pointer.asStableRef<Holder>().get()
        if (holder.kind != kind) return null
        @Suppress("UNCHECKED_CAST")
        return holder.value as T
    }

    /**
     * Releases a handle exactly once: runs the payload's [HandleOwner.onRelease], disposes the StableRef.
     * Returns false (and logs in debug builds) for NULL-safe no-ops: NULL is silent, a repeated release logs.
     */
    fun release(pointer: CPointer<*>?, name: String): Boolean {
        if (pointer == null) return false
        if (!live.remove(pointer.toLong())) {
            if (Platform.isDebugBinary) logError("deltalist: $name on a handle that was already released")
            return false
        }
        val ref = pointer.asStableRef<Holder>()
        val holder = ref.get()
        try {
            (holder.value as? HandleOwner)?.onRelease()
        } finally {
            ref.dispose()
        }
        return true
    }
}

/** A `dl_handle*` for any Kotlin object (a list item). Owned by the caller. */
internal fun itemHandle(item: Any): CPointer<dl_handle_s> = Handles.create(HandleKind.Item, item)

internal fun <T : Any> itemOf(handle: CPointer<dl_handle_s>?): T? = Handles.get(handle, HandleKind.Item)

@CName("dl_handle_release")
public fun dl_handle_release(handle: CPointer<dl_handle_s>?) {
    exported("dl_handle_release", Unit) { Handles.release(handle, "dl_handle_release") }
}
