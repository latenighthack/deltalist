plugins {
    alias(libs.plugins.kotlin.multiplatform)
}

// The one Kotlin/Native shared library the desktop adapters (Qt, WinUI) load for their tests and demo apps:
// deltalist-core + deltalist-native + demo-core, exporting every `dl_` function of deltalist.h plus the `demo_` and
// `dltest_` functions of include/deltalist_demo.h. Platform-neutral: a C ABI only, no Qt. Not published.
kotlin {
    macosArm64()
    linuxX64()
    linuxArm64()
    mingwX64()

    targets.withType<org.jetbrains.kotlin.gradle.plugin.mpp.KotlinNativeTarget>().configureEach {
        binaries.sharedLib("deltalist_demo") {
            // Without export(), @CName functions of a dependency klib are not part of the library's exported surface.
            export(project(":deltalist-native"))
        }
    }

    sourceSets {
        nativeMain.dependencies {
            api(project(":deltalist-native"))
            api(project(":demo-core"))
            api(project(":deltalist-core"))
            api(libs.kotlinx.coroutines.core)
        }
    }
}

// ---- Real exports and C host smoke test -------------------------------------------------------------------------
// Like deltalist-native's checkDeltalistExports, on the one shared library the adapters load: every function declared in
// deltalist.h (the Kotlin/Native ABI, re-exported from the dependency) and in deltalist_demo.h is an exported symbol.
// Host target only (macOS arm64, Linux x64).

val hostOs = System.getProperty("os.name")
val hostArch = System.getProperty("os.arch")
val hostTarget: String? = when {
    hostOs == "Mac OS X" && (hostArch == "aarch64" || hostArch == "arm64") -> "MacosArm64"
    hostOs == "Linux" && (hostArch == "amd64" || hostArch == "x86_64") -> "LinuxX64"
    else -> null
}
val deltalistHeader = rootProject.layout.projectDirectory.file("deltalist-native/src/nativeInterop/cinterop/deltalist.h")
val demoHeader = layout.projectDirectory.file("include/deltalist_demo.h")

if (hostTarget != null) {
    val targetDir = hostTarget.replaceFirstChar { it.lowercase() }
    val macos = hostTarget.startsWith("Macos")
    val libName = if (macos) "libdeltalist_demo.dylib" else "libdeltalist_demo.so"
    val sharedLib = layout.buildDirectory.file("bin/$targetDir/deltalist_demoDebugShared/$libName")
    val linkShared = "linkDeltalist_demoDebugShared$hostTarget"

    val checkExports = tasks.register("checkDemoExports") {
        group = "verification"
        description = "Fails when a function declared in deltalist.h or deltalist_demo.h is not an exported symbol of the debug shared library."
        dependsOn(linkShared)
        inputs.file(deltalistHeader)
        inputs.file(demoHeader)
        inputs.file(sharedLib)
        doLast {
            // Top-level prototypes outside comments (a line starting in column 0), skipping `static inline` wrappers.
            val prototype = Regex("^[A-Za-z_][A-Za-z0-9_ ]*[ *]\\s*\\*?\\s*((?:dl|dltest|demo)_\\w+)\\s*\\(")
            fun declared(file: File) = file.readLines()
                .filter { !it.startsWith("static") && !it.startsWith(" ") }
                .mapNotNull { prototype.find(it)?.groupValues?.get(1) }
                .toSortedSet()
            val core = declared(deltalistHeader.asFile)
            val demo = declared(demoHeader.asFile)
            check(core.size > 25) { "parsed only ${core.size} functions from deltalist.h: $core" }
            check(demo.size > 30) { "parsed only ${demo.size} functions from deltalist_demo.h: $demo" }
            val nm = ProcessBuilder(if (macos) listOf("nm", "-gU", sharedLib.get().asFile.path) else listOf("nm", "-D", "--defined-only", sharedLib.get().asFile.path))
                .redirectErrorStream(true).start()
            val out = nm.inputStream.bufferedReader().readText()
            check(nm.waitFor() == 0) { "nm failed: $out" }
            val symbols = out.lineSequence().mapNotNull { it.trim().split(Regex("\\s+")).lastOrNull() }
                .map { it.removePrefix("_") }.toSet()
            val missing = (core + demo).filter { it !in symbols }
            check(missing.isEmpty()) { "the headers declare functions that the shared library does not export: $missing" }
            logger.lifecycle("checkDemoExports: all ${core.size} functions of deltalist.h and ${demo.size} of deltalist_demo.h are exported")
        }
    }
    tasks.named("check") { dependsOn(checkExports) }

    if (macos) {
        val smokeDir = layout.buildDirectory.dir("hostSmokeTest")
        val compileSmoke = tasks.register<Exec>("compileDemoHostSmokeTest") {
            dependsOn(linkShared)
            val source = layout.projectDirectory.file("src/hostSmokeTest/smoke.c")
            val libDir = sharedLib.get().asFile.parentFile
            inputs.file(source)
            inputs.file(deltalistHeader)
            inputs.file(demoHeader)
            inputs.file(sharedLib)
            outputs.dir(smokeDir)
            doFirst { smokeDir.get().asFile.mkdirs() }
            commandLine(
                "clang", "-std=c11", "-Wall", "-Werror",
                "-I", demoHeader.asFile.parent, "-I", deltalistHeader.asFile.parent,
                source.asFile.path, "-L", libDir.path, "-ldeltalist_demo", "-Wl,-rpath,${libDir.path}",
                "-o", smokeDir.get().file("smoke").asFile.path,
            )
        }
        val runSmoke = tasks.register<Exec>("runDemoHostSmokeTest") {
            group = "verification"
            description = "Compiles smoke.c with clang against the headers and the macOS debug dylib, then runs it."
            dependsOn(compileSmoke)
            commandLine(smokeDir.get().file("smoke").asFile.path)
        }
        tasks.named("check") { dependsOn(runSmoke) }
    }
}
