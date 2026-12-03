package com.latenighthack.deltalist.demo

import kotlin.uuid.ExperimentalUuidApi
import kotlin.uuid.Uuid

// Shared by the Linux and Windows native targets (added as a source directory of each, see build.gradle.kts).
@OptIn(ExperimentalUuidApi::class)
actual fun randomUUID(): String = Uuid.random().toString()
