# Publishing

DeltaList publishes to **Maven Central** under the group `com.latenighthack.deltalist`
using the [Gradle Maven Publish plugin](https://vanniktech.github.io/gradle-maven-publish-plugin/)
and the new [Central Portal](https://central.sonatype.com).

Published modules:

| Module | Artifact | Type |
|---|---|---|
| `deltalist-core` | `com.latenighthack.deltalist:deltalist-core` | KMP (android, jvm, js, iosX64/Arm64/SimulatorArm64, macosX64/Arm64, linuxX64, linuxArm64, mingwX64) |
| `deltalist-android-recyclerview` | `com.latenighthack.deltalist:deltalist-android-recyclerview` | Android (aar) |
| `deltalist-android-compose` | `com.latenighthack.deltalist:deltalist-android-compose` | Android (aar) |
| `deltalist-android-notifications` | `com.latenighthack.deltalist:deltalist-android-notifications` | Android (aar) |
| `deltalist-react` | `com.latenighthack.deltalist:deltalist-react` | Kotlin/JS (klib) |
| `deltalist-native` | `com.latenighthack.deltalist:deltalist-native` | KMP (macosArm64, linuxX64, linuxArm64, mingwX64) plus a `headers` zip with `deltalist.h` |

The `demo-*` modules are not published.

### Desktop artifacts

`deltalist-core` publishes `linuxX64`, `linuxArm64` and `mingwX64` klibs
(`deltalist-core-linuxx64`, `-linuxarm64`, `-mingwx64`). `deltalist-native` publishes klibs
for `macosArm64`, `linuxX64`, `linuxArm64` and `mingwX64`. Each target publication also carries
a `-cinterop-deltalist.klib`, which a consumer's Kotlin code needs for the C types
(`dl_list_s`, `dl_slist_s`) used by `toHandle()`, and `dl_handle_s` for `itemOrNull`. Windows
ARM64 is not published (Kotlin/Native has no `mingwArm64`). Apps build their own single Kotlin/Native shared library;
no shared library is published.

The root `deltalist-native` publication also carries `deltalist-native-<version>-headers.zip`
with `include/deltalist.h`, byte-identical to
`deltalist-native/src/nativeInterop/cinterop/deltalist.h`. The zip is a Maven artifact with the
`headers` classifier; it is not listed in the Gradle module metadata, so resolve it by
coordinates with the `zip` extension. A Gradle module with variant-aware resolution needs a
configuration that selects the root metadata variant, otherwise Gradle cannot choose between the
target variants:

```kotlin
val deltalistHeaders by configurations.creating {
    attributes {
        attribute(Usage.USAGE_ATTRIBUTE, objects.named(Usage::class.java, "kotlin-metadata"))
        attribute(Attribute.of("org.jetbrains.kotlin.platform.type", String::class.java), "common")
    }
}
dependencies {
    deltalistHeaders("com.latenighthack.deltalist:deltalist-native:<version>:headers@zip")
}
// deltalistHeaders.resolve() yields deltalist-native-<version>-headers.zip; unzip it to get include/deltalist.h.
```

Non-Gradle consumers can download
`https://repo1.maven.org/maven2/com/latenighthack/deltalist/deltalist-native/<version>/deltalist-native-<version>-headers.zip`.

## One-time setup

### 1. Verify the `com.latenighthack` namespace

On the [Central Portal](https://central.sonatype.com) → **Namespaces**, add and verify
`com.latenighthack`. Verification requires proving ownership of the `latenighthack.com`
domain (a TXT DNS record the portal dictates). Until the namespace is verified, uploads
under this group are rejected.

> If domain ownership isn't available, the alternative is the GitHub-backed namespace
> `io.github.mproberts` (verified by creating a public repo the portal names). That would
> require changing `GROUP` in `gradle.properties`.

### 2. Generate a Central Portal user token

Central Portal → **Account → Generate User Token**. This yields a username/password pair
(not your portal login) used for uploads.

### 3. Create a GPG signing key

Central Portal requires every artifact to be signed.

```bash
# Generate a key (RSA 4096, no expiry is fine for a CI key)
gpg --gen-key

# Find the key id
gpg --list-secret-keys --keyid-format short

# Publish the public key so Central can verify signatures
gpg --keyserver keyserver.ubuntu.com --send-keys <KEY_ID>

# Export the private key (ascii-armored) for CI
gpg --armor --export-secret-keys <KEY_ID>
```

## Releasing via GitHub Actions (recommended)

`.github/workflows/release.yml` publishes and releases automatically when a `v*` tag is
pushed. It runs on an Intel macOS 26 runner with Xcode 26.6 so the Apple SDK matches the
Kotlin/Native platform libraries and the iOS targets of `deltalist-core` are included.
Kotlin/Native cross-compiles the Linux and MinGW targets, and `macosArm64`, from that runner, so
the one `publishToMavenCentral` run publishes every desktop target. The runner needs the Android
SDK for the `deltalist-core` Android publication, as before.
CI uses the same pinned Xcode toolchain for hosted lifecycle qualification.

Add these repository secrets (Settings → Secrets and variables → Actions):

| Secret | Value |
|---|---|
| `MAVEN_CENTRAL_USERNAME` | Central Portal token username |
| `MAVEN_CENTRAL_PASSWORD` | Central Portal token password |
| `SIGNING_KEY` | Full ascii-armored private key (`gpg --armor --export-secret-keys`) |
| `SIGNING_KEY_ID` | Short key id (last 8 hex chars) |
| `SIGNING_PASSWORD` | Passphrase for the GPG key |

Cut a release:

```bash
# 1. Bump VERSION_NAME in gradle.properties (the workflow asserts the tag matches it)
# 2. Commit, then tag and push
git tag v0.1.0
git push origin v0.1.0
```

`SONATYPE_AUTOMATIC_RELEASE=true` (in `gradle.properties`) means the deployment is
released automatically once Central's validation passes — no manual "Publish" click.
To stage without releasing, set it to `false` and release from the portal UI.

## Releasing locally

Provide the same credentials as Gradle properties (e.g. in `~/.gradle/gradle.properties`,
**not** committed):

```properties
mavenCentralUsername=<token-username>
mavenCentralPassword=<token-password>
signingInMemoryKey=<ascii-armored-private-key>
signingInMemoryKeyId=<short-key-id>
signingInMemoryKeyPassword=<key-passphrase>
```

Then, from macOS (required for the iOS artifacts):

```bash
./gradlew publishToMavenCentral --no-configuration-cache
```

## Verifying the wiring without credentials

Publish to the local Maven repo (`~/.m2`) with signing disabled:

```bash
./gradlew publishToMavenLocal -PRELEASE_SIGNING_ENABLED=false
```

To check the desktop artifacts without touching `~/.m2`, publish to a scratch repository
(the Android publication needs `ANDROID_HOME` set; `-x javaDocReleaseGeneration` matches the
release workflow):

```bash
./gradlew :deltalist-core:publishToMavenLocal :deltalist-native:publishToMavenLocal \
  -Dmaven.repo.local=/tmp/dl-scratch-m2 -PRELEASE_SIGNING_ENABLED=false \
  --no-configuration-cache -x javaDocReleaseGeneration
```

## NuGet packages (WinUI)

`deltalist-winui/` produces two NuGet packages, `Latenighthack.DeltaList.Core` (net8.0) and
`Latenighthack.DeltaList.WinUI` (net8.0-windows10.0.19041.0, depends on Core and `Microsoft.WindowsAppSDK`). Both take
their version from `VERSION_NAME` in `gradle.properties`, read by `deltalist-winui/Directory.Build.props`; override it
with `-p:Version=`. As with the Maven artifacts, do not republish different bytes under the same version.

```bash
cd deltalist-winui
dotnet pack src/Latenighthack.DeltaList.Core -c Release -o /tmp/dl-nupkg          # any OS
dotnet pack src/Latenighthack.DeltaList.WinUI -c Release -o /tmp/dl-nupkg         # Windows only (PRI and XAML tasks)
```

The packages are packed by CI as workflow artifacts only. No NuGet feed is configured and nothing pushes them; choosing
a feed (nuget.org or another) and its API key is left to the owner and is a separate step from local validation.
