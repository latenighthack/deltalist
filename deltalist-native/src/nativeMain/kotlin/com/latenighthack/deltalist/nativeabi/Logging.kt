@file:OptIn(ExperimentalForeignApi::class)

package com.latenighthack.deltalist.nativeabi

import kotlinx.cinterop.ExperimentalForeignApi
import platform.posix.fflush
import platform.posix.fputs
import platform.posix.stderr

internal fun logError(message: String) {
    fputs(message + "\n", stderr)
    fflush(stderr)
}
