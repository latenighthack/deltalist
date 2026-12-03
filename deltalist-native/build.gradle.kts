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
