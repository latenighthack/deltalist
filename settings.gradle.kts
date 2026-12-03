pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.PREFER_SETTINGS)
    repositories {
        google()
        mavenCentral()
        exclusiveContent {
            forRepository {
                ivy("https://nodejs.org/dist/") {
                    name = "Node Distributions at $url"
                    patternLayout { artifact("v[revision]/[artifact](-v[revision]-[classifier]).[ext]") }
                    metadataSources { artifact() }
                    content { includeModule("org.nodejs", "node") }
                }
            }
            filter { includeGroup("org.nodejs") }
        }
    }
}

rootProject.name = "deltalist"

include(":deltalist-core")
include(":deltalist-native")
include(":deltalist-qt")
include(":deltalist-android-recyclerview")
include(":deltalist-android-compose")
include(":deltalist-android-notifications")
include(":deltalist-react")
include(":demo-core")
include(":demo-android")
include(":demo-react")
include(":demo-native")
