@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import com.latenighthack.deltalist.nativeabi.dl_error_kind
import com.latenighthack.deltalist.nativeabi.dl_error_message
import com.latenighthack.deltalist.nativeabi.dl_error_release
import com.latenighthack.deltalist.nativeabi.dl_handle_release
import com.latenighthack.deltalist.nativeabi.dl_runtime_init
import com.latenighthack.deltalist.nativeabi.dl_value_free
import com.latenighthack.deltalist.nativeabi.shim.dl_test_bind
import com.latenighthack.deltalist.nativeabi.dl_list_collect
import com.latenighthack.deltalist.nativeabi.dl_list_release
import com.latenighthack.deltalist.nativeabi.dl_lease_item
import com.latenighthack.deltalist.nativeabi.dl_lease_release
import com.latenighthack.deltalist.nativeabi.dl_view_acquire
import com.latenighthack.deltalist.nativeabi.dl_view_request
import com.latenighthack.deltalist.nativeabi.dl_view_visible_range
import com.latenighthack.deltalist.nativeabi.dl_view_count
import com.latenighthack.deltalist.nativeabi.dl_view_key_into
import com.latenighthack.deltalist.nativeabi.dl_view_kind
import com.latenighthack.deltalist.nativeabi.dl_view_release
import com.latenighthack.deltalist.nativeabi.dl_view_slot
import com.latenighthack.deltalist.nativeabi.dl_sectioned_collect
import com.latenighthack.deltalist.nativeabi.dl_sview_release
import com.latenighthack.deltalist.nativeabi.dl_slist_release
import com.latenighthack.deltalist.nativeabi.dl_sview_section_count
import com.latenighthack.deltalist.nativeabi.dl_sview_section_key_into
import com.latenighthack.deltalist.nativeabi.dl_sview_header_kind
import com.latenighthack.deltalist.nativeabi.dl_sview_item_count
import com.latenighthack.deltalist.nativeabi.dl_sview_item_slot
import com.latenighthack.deltalist.nativeabi.dl_sview_item_kind
import com.latenighthack.deltalist.nativeabi.dl_sview_item_key_into
import com.latenighthack.deltalist.nativeabi.dl_sview_acquire_header
import com.latenighthack.deltalist.nativeabi.dl_sview_acquire_item
import com.latenighthack.deltalist.nativeabi.dl_sview_request_item
import kotlinx.cinterop.COpaquePointer
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.reinterpret
import kotlinx.cinterop.staticCFunction
import kotlin.experimental.ExperimentalNativeApi

/**
 * Binds the C forwarders in deltalistTest.def to the Kotlin implementations, once per process. Add one line here
 * for every exported function a test needs to call through the C declarations.
 */
internal object DesktopAbiTestBinding {
    private var bound = false

    private fun bind(name: String, fn: CPointer<*>) {
        check(dl_test_bind(name, fn.reinterpret<kotlinx.cinterop.COpaque>()) == 1) { "unknown export $name" }
    }

    fun ensure() {
        if (bound) return
        bound = true
        bind("dl_runtime_init", staticCFunction(::dl_runtime_init))
        bind("dl_value_free", staticCFunction(::dl_value_free))
        bind("dl_handle_release", staticCFunction(::dl_handle_release))
        bind("dl_error_message", staticCFunction(::dl_error_message))
        bind("dl_error_kind", staticCFunction(::dl_error_kind))
        bind("dl_error_release", staticCFunction(::dl_error_release))
        bind("dl_view_key_into", staticCFunction(::dl_view_key_into))
        bind("dl_list_collect", staticCFunction(::dl_list_collect))
        bind("dl_view_release", staticCFunction(::dl_view_release))
        bind("dl_list_release", staticCFunction(::dl_list_release))
        bind("dl_view_count", staticCFunction(::dl_view_count))
        bind("dl_view_slot", staticCFunction(::dl_view_slot))
        bind("dl_view_kind", staticCFunction(::dl_view_kind))
        bind("dl_view_acquire", staticCFunction(::dl_view_acquire))
        bind("dl_lease_item", staticCFunction(::dl_lease_item))
        bind("dl_lease_release", staticCFunction(::dl_lease_release))
        bind("dl_view_request", staticCFunction(::dl_view_request))
        bind("dl_view_visible_range", staticCFunction(::dl_view_visible_range))
        bind("dl_sectioned_collect", staticCFunction(::dl_sectioned_collect))
        bind("dl_sview_release", staticCFunction(::dl_sview_release))
        bind("dl_slist_release", staticCFunction(::dl_slist_release))
        bind("dl_sview_section_count", staticCFunction(::dl_sview_section_count))
        bind("dl_sview_section_key_into", staticCFunction(::dl_sview_section_key_into))
        bind("dl_sview_header_kind", staticCFunction(::dl_sview_header_kind))
        bind("dl_sview_item_count", staticCFunction(::dl_sview_item_count))
        bind("dl_sview_item_slot", staticCFunction(::dl_sview_item_slot))
        bind("dl_sview_item_kind", staticCFunction(::dl_sview_item_kind))
        bind("dl_sview_item_key_into", staticCFunction(::dl_sview_item_key_into))
        bind("dl_sview_acquire_header", staticCFunction(::dl_sview_acquire_header))
        bind("dl_sview_acquire_item", staticCFunction(::dl_sview_acquire_item))
        bind("dl_sview_request_item", staticCFunction(::dl_sview_request_item))
    }
}
