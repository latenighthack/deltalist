@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi.tests

import com.latenighthack.deltalist.nativeabi.dl_error_kind
import com.latenighthack.deltalist.nativeabi.dl_error_message
import com.latenighthack.deltalist.nativeabi.dl_error_release
import com.latenighthack.deltalist.nativeabi.dl_handle_release
import com.latenighthack.deltalist.nativeabi.dl_runtime_init
import com.latenighthack.deltalist.nativeabi.dl_value_free
import com.latenighthack.deltalist.nativeabi.shim.dl_test_bind
import com.latenighthack.deltalist.nativeabi.setInt
import com.latenighthack.deltalist.nativeabi.setString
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
        // T02 has no list source yet: a test implementation stands in for the real dl_view_key_into.
        bind("dl_view_key_into", staticCFunction(::testViewKeyInto))
    }
}

/** Stand-in for `dl_view_key_into` until lists exist: writes the index as a DL_INT key, or its text as a DL_STRING. */
private fun testViewKeyInto(view: CPointer<cnames.structs.dl_view_s>?, index: Long, out: CPointer<com.latenighthack.deltalist.nativeabi.c.dl_value>?) {
    if (index % 2L == 0L) out!!.setInt(index * 10) else out!!.setString("key-$index")
}
