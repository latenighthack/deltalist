@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi

import cnames.structs.dl_handle_s
import cnames.structs.dl_lease_s
import com.latenighthack.deltalist.ItemLease
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlin.experimental.ExperimentalNativeApi

/** A lease the owning view releases when the view is released. */
internal interface TrackedLease {
    fun releaseTracked()
}

/** Something that holds leases for the host: the flat [DesktopView] now, the sectioned view for headers and items. */
internal interface LeaseOwner {
    val tracked: MutableSet<TrackedLease>
    val released: Boolean
}

/**
 * One acquired item, owned by the host as a `dl_lease*`.
 *
 * - The [ItemLease] is released exactly once, by whichever comes first: `dl_lease_release` or the owner's release
 *   (through [releaseTracked]). The other becomes a no-op ([done]).
 * - The `dl_handle*` given out by `dl_lease_item` is created on first use, is the same on every call, and is released
 *   together with the lease; the host must not release it.
 * - The lease handle itself stays valid until the host calls `dl_lease_release`, even after the owner was released,
 *   so a late `dl_lease_release` never touches a disposed object.
 */
internal class DesktopLease private constructor(
    private val owner: LeaseOwner,
    private val lease: ItemLease<Any?>,
) : HandleOwner, TrackedLease {
    private var done = false
    private var itemRef: CPointer<dl_handle_s>? = null

    /** The borrowed item handle, or null once the lease is released (or the item is null). */
    fun item(): CPointer<dl_handle_s>? {
        if (done) return null
        itemRef?.let { return it }
        val value = lease.item ?: return null
        return itemHandle(value).also { itemRef = it }
    }

    private fun releaseOnce() {
        if (done) return
        done = true
        owner.tracked.remove(this)
        val ref = itemRef
        itemRef = null
        try {
            lease.release()
        } finally {
            if (ref != null) Handles.release(ref, "dl_lease_item")
        }
    }

    override fun releaseTracked() = releaseOnce()

    /** The host released the `dl_lease*`. */
    override fun onRelease() = releaseOnce()

    internal companion object {
        /**
         * Gives [lease] to the host as a `dl_lease*` tracked by [owner]. If the owner is already released the lease is
         * released at once and null is returned.
         */
        fun create(owner: LeaseOwner, lease: ItemLease<Any?>): CPointer<dl_lease_s>? {
            if (owner.released) {
                lease.release()
                return null
            }
            val value = DesktopLease(owner, lease)
            val handle = Handles.create<dl_lease_s>(HandleKind.Lease, value)
            owner.tracked.add(value)
            return handle
        }
    }
}

@CName("dl_lease_item")
public fun dl_lease_item(lease: CPointer<dl_lease_s>?): CPointer<dl_handle_s>? =
    exported("dl_lease_item", null) { Handles.get<DesktopLease>(lease, HandleKind.Lease)?.item() }

@CName("dl_lease_release")
public fun dl_lease_release(lease: CPointer<dl_lease_s>?) {
    exported("dl_lease_release", Unit) { Handles.release(lease, "dl_lease_release") }
}
