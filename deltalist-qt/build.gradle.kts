plugins {
    base
    alias(libs.plugins.maven.publish)
}

// The adapter is C++ and QML source, not a binary (Qt's C++ ABI depends on the compiler and the Qt build). The app
// compiles it; this module only packages and publishes the source tree as deltalist-qt-<version>-sources.zip.
val qtSourcesZip = tasks.register<Zip>("deltalistQtSourcesZip") {
    group = "distribution"
    description = "Packages the deltalist-qt CMake project (CMakeLists.txt, include, src, qml) as deltalist-qt-<version>-sources.zip."
    archiveBaseName.set("deltalist-qt")
    archiveVersion.set(project.version.toString())
    archiveClassifier.set("sources")
    destinationDirectory.set(layout.buildDirectory.dir("distributions"))
    from(layout.projectDirectory) {
        include("CMakeLists.txt", "include/**", "src/**", "qml/**")
        exclude("**/.DS_Store", "**/.gitkeep")
        into("deltalist-qt")
    }
    includeEmptyDirs = false
}
tasks.named("assemble") { dependsOn(qtSourcesZip) }

// No Kotlin/Java component here, so the plugin has no platform to configure: a single plain Maven publication carries
// only the sources zip. Like the other modules, the plugin takes signing (RELEASE_SIGNING_ENABLED), the Central
// Portal target (SONATYPE_HOST) and the POM metadata from the POM_* Gradle properties.
publishing {
    publications {
        create<MavenPublication>("deltalistQt") {
            artifactId = project.property("POM_ARTIFACT_ID").toString()
            artifact(qtSourcesZip) {
                classifier = "sources"
                extension = "zip"
            }
        }
    }
}
