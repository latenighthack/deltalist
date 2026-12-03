plugins {
    alias(libs.plugins.kotlin.multiplatform)
    alias(libs.plugins.maven.publish)
}

kotlin {
    // Desktop targets only. The app builds the single Kotlin/Native shared library; this module publishes klibs
    // plus deltalist.h. macosArm64 is the development and test host.
    macosArm64()
    linuxX64()
    linuxArm64()
    mingwX64()

    targets.withType<org.jetbrains.kotlin.gradle.plugin.mpp.KotlinNativeTarget>().configureEach {
        // Not published (apps build their own library); it exists to check that every @CName export is a real
        // C symbol of a shared library and to read the generated C signatures (the *_api.h next to it).
        binaries.sharedLib("deltalist_native")

        compilations.getByName("main").cinterops.create("deltalist") {
            definitionFile.set(project.file("src/nativeInterop/cinterop/deltalist.def"))
            includeDirs(project.file("src/nativeInterop/cinterop"))
        }
        compilations.getByName("test").cinterops.create("deltalistTest") {
            definitionFile.set(project.file("src/nativeInterop/cinterop/deltalistTest.def"))
            includeDirs(project.file("src/nativeInterop/cinterop"))
        }
    }

    sourceSets {
        nativeMain.dependencies {
            api(project(":deltalist-core"))
            api(libs.kotlinx.coroutines.core)
        }
        nativeTest.dependencies {
            implementation(libs.kotlin.test)
            implementation(libs.kotlinx.coroutines.test)
        }
        // fork() and friends: macOS and Linux only, so mingwX64 does not get the real-abort test. Added as a source
        // directory of each posix test source set (an intermediate source set would lose the association with main).
        listOf("macosArm64Test", "linuxX64Test", "linuxArm64Test").forEach { name ->
            getByName(name).kotlin.srcDir("src/posixTest/kotlin")
        }
    }
}

// Adapters (Qt, WinUI) and basekit take the C header from the published artifacts: a `headers` zip beside the
// root (metadata) publication, laid out as include/deltalist.h.
val headersZip = tasks.register<Zip>("deltalistHeadersZip") {
    archiveBaseName.set("deltalist-native")
    archiveClassifier.set("headers")
    from(layout.projectDirectory.dir("src/nativeInterop/cinterop")) {
        include("deltalist.h")
        into("include")
    }
}

publishing.publications.withType<MavenPublication>().matching { it.name == "kotlinMultiplatform" }.configureEach {
    artifact(headersZip) { classifier = "headers" }
}

// ---- Real exports and C host smoke test -------------------------------------------------------------------------
// Kotlin/Native test executables do not export @CName symbols, so the nativeTest suites call the ABI through a shim.
// These tasks check the real shared library instead: every function declared in deltalist.h is an exported symbol, and
// a plain C program can run against it. They run on the host target (macOS arm64, Linux x64) only.

val hostOs = System.getProperty("os.name")
val hostArch = System.getProperty("os.arch")
val hostTarget: String? = when {
    hostOs == "Mac OS X" && (hostArch == "aarch64" || hostArch == "arm64") -> "MacosArm64"
    hostOs == "Linux" && (hostArch == "amd64" || hostArch == "x86_64") -> "LinuxX64"
    else -> null
}
val deltalistHeader = layout.projectDirectory.file("src/nativeInterop/cinterop/deltalist.h")

if (hostTarget != null) {
    val targetDir = hostTarget.replaceFirstChar { it.lowercase() }
    val libName = if (hostTarget.startsWith("Macos")) "libdeltalist_native.dylib" else "libdeltalist_native.so"
    val sharedLib = layout.buildDirectory.file("bin/$targetDir/deltalist_nativeDebugShared/$libName")
    val linkShared = "linkDeltalist_nativeDebugShared$hostTarget"

    val checkExports = tasks.register("checkDeltalistExports") {
        group = "verification"
        description = "Fails when a function declared in deltalist.h is not an exported symbol of the debug shared library."
        dependsOn(linkShared)
        inputs.file(deltalistHeader)
        inputs.file(sharedLib)
        val macos = hostTarget.startsWith("Macos")
        doLast {
            // Exported functions: top-level prototypes outside comments, skipping `static inline` wrappers.
            val prototype = Regex("^[A-Za-z_][A-Za-z0-9_ ]*[ *]\\s*\\*?\\s*(dl_\\w+)\\s*\\(")
            val declared = deltalistHeader.asFile.readLines()
                .filter { !it.startsWith("static") && !it.startsWith(" ") }
                .mapNotNull { prototype.find(it)?.groupValues?.get(1) }
                .toSortedSet()
            check(declared.size > 25) { "parsed only ${declared.size} functions from deltalist.h: ${declared}" }
            val nm = ProcessBuilder(if (macos) listOf("nm", "-gU", sharedLib.get().asFile.path) else listOf("nm", "-D", "--defined-only", sharedLib.get().asFile.path))
                .redirectErrorStream(true).start()
            val out = nm.inputStream.bufferedReader().readText()
            check(nm.waitFor() == 0) { "nm failed: $out" }
            val symbols = out.lineSequence().mapNotNull { it.trim().split(Regex("\\s+")).lastOrNull() }
                .map { it.removePrefix("_") }.toSet()
            val missing = declared.filter { it !in symbols }
            check(missing.isEmpty()) { "deltalist.h declares functions that the shared library does not export: $missing" }
            logger.lifecycle("checkDeltalistExports: all ${declared.size} functions of deltalist.h are exported")
        }
    }
    tasks.named("check") { dependsOn(checkExports) }

    if (hostTarget == "MacosArm64") {
        val smokeDir = layout.buildDirectory.dir("hostSmokeTest")
        val compileSmoke = tasks.register<Exec>("compileDeltalistHostSmokeTest") {
            dependsOn(linkShared)
            val source = layout.projectDirectory.file("src/hostSmokeTest/smoke.c")
            val libDir = sharedLib.get().asFile.parentFile
            inputs.file(source)
            inputs.file(deltalistHeader)
            inputs.file(sharedLib)
            outputs.dir(smokeDir)
            doFirst { smokeDir.get().asFile.mkdirs() }
            commandLine(
                "clang", "-std=c11", "-Wall", "-Werror", "-I", deltalistHeader.asFile.parent,
                source.asFile.path, "-L", libDir.path, "-ldeltalist_native", "-Wl,-rpath,${libDir.path}",
                "-o", smokeDir.get().file("smoke").asFile.path,
            )
        }
        val runSmoke = tasks.register<Exec>("runDeltalistHostSmokeTest") {
            group = "verification"
            description = "Compiles smoke.c with clang against deltalist.h and the macOS debug dylib, then runs it."
            dependsOn(compileSmoke)
            commandLine(smokeDir.get().file("smoke").asFile.path)
        }
        tasks.named("check") { dependsOn(runSmoke) }
    }
}
