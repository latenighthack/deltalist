@file:OptIn(ExperimentalForeignApi::class, ExperimentalNativeApi::class)

package com.latenighthack.deltalist.nativeabi

import com.latenighthack.deltalist.nativeabi.c.dl_post_fn
import platform.posix.abort
import kotlinx.cinterop.COpaquePointer
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.StableRef
import kotlinx.cinterop.asStableRef
import kotlinx.cinterop.staticCFunction
import kotlinx.cinterop.invoke
import kotlin.experimental.ExperimentalNativeApi
import kotlin.native.Platform
import kotlin.native.concurrent.ThreadLocal
import kotlin.coroutines.CoroutineContext
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Runnable

/**
 * Process-wide runtime state set by `dl_runtime_init`. Every `dl_` function runs on the UI thread, so the fields
 * are only written there; `post` is read from any thread by [DesktopDispatchers.Main].
 */
internal object DesktopRuntime {
    var post: dl_post_fn? = null

    /** Bumped on every init so a re-init (tests) invalidates the previous UI thread marker. */
    var generation: Int = 0

    /** Called for every exception caught at the boundary; tests replace it to observe them. */
    var unhandledHandler: (String, Throwable) -> Unit = { name, t ->
        logError("$name: unhandled ${t::class.simpleName}: ${t.message}")
    }

    /**
     * While positive, [DesktopDispatchers.Main] posts instead of running inline, so a source that reacts to a request
     * synchronously delivers its delta on the next turn of the host's loop and never inside the host's call.
     */
    var deferDepth: Int = 0

    fun init(post: dl_post_fn?) {
        this.post = post
        generation += 1
        UiThreadMarker.generation = generation
    }
}

/** Portable "is this the UI thread" marker: each thread sees its own copy, only the init thread holds the current generation. */
@ThreadLocal
internal object UiThreadMarker {
    var generation: Int = 0
}

internal fun isOnUiThread(): Boolean =
    DesktopRuntime.generation != 0 && UiThreadMarker.generation == DesktopRuntime.generation

/**
 * Debug binaries abort when a `dl_` function runs off the UI thread (or before `dl_runtime_init`). Release
 * binaries do not check. [violationHandler] exists so tests can observe a violation without dying.
 */
internal var violationHandler: (String) -> Unit = { name ->
    logError("deltalist: $name called off the UI thread (or before dl_runtime_init)")
    abort()
}

internal fun checkUiThread(name: String) {
    if (Platform.isDebugBinary && !isOnUiThread()) violationHandler(name)
}

/**
 * The UI-thread dispatcher built on the host's `post`. Behaves like `Dispatchers.Main.immediate`: no dispatch is
 * needed on the UI thread.
 */
public object DesktopDispatchers {
    public val Main: CoroutineDispatcher = object : CoroutineDispatcher() {
        override fun isDispatchNeeded(context: CoroutineContext): Boolean = !isOnUiThread() || DesktopRuntime.deferDepth > 0

        override fun dispatch(context: CoroutineContext, block: Runnable) {
            val post = DesktopRuntime.post ?: error("dl_runtime_init has not been called")
            post(staticCFunction(::runPosted), StableRef.create(block).asCPointer())
        }

        override fun toString(): String = "DesktopDispatchers.Main"
    }
}

/** The trampoline handed to the host's `post`: disposes the ref, then runs the block. */
private fun runPosted(arg: COpaquePointer?) {
    if (arg == null) return
    val ref = arg.asStableRef<Runnable>()
    val block = ref.get()
    ref.dispose()
    try {
        block.run()
    } catch (t: Throwable) {
        DesktopRuntime.unhandledHandler("posted block", t)
    }
}

@CName("dl_runtime_init")
public fun dl_runtime_init(post: dl_post_fn?, reserved: COpaquePointer?) {
    DesktopRuntime.init(post)
}

/**
 * Wraps the body of every exported function: checks the thread (debug), and never lets a Throwable cross the
 * boundary. Functions that report through a `dl_error` or `failed` use [exportedCatching] instead.
 */
internal inline fun <R> exported(name: String, default: R, block: () -> R): R {
    checkUiThread(name)
    return try {
        block()
    } catch (t: Throwable) {
        DesktopRuntime.unhandledHandler(name, t)
        default
    }
}

/** Like [exported], but hands the caught exception to [onError] (e.g. to route it to a `failed` callback). */
internal inline fun <R> exportedCatching(name: String, onError: (Throwable) -> R, block: () -> R): R {
    checkUiThread(name)
    return try {
        block()
    } catch (t: Throwable) {
        DesktopRuntime.unhandledHandler(name, t)
        onError(t)
    }
}

/** Runs [block] with delta delivery deferred to the host's next turn (see [DesktopRuntime.deferDepth]). */
internal inline fun <R> deferringDelivery(block: () -> R): R {
    DesktopRuntime.deferDepth++
    try {
        return block()
    } finally {
        DesktopRuntime.deferDepth--
    }
}
