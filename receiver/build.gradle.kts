import org.jetbrains.kotlin.gradle.dsl.JvmTarget
import java.util.Properties

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
}

android {
    namespace = "app.tvbeam.receiver"
    compileSdk = 36

    defaultConfig {
        applicationId = "app.tvbeam.receiver"
        minSdk = 26
        targetSdk = 36
        versionCode = 12
        versionName = "1.6.0"
    }

    androidResources {
        // Only ship the app's own languages (drops unused library translations).
        localeFilters += listOf("en", "de", "fr", "es", "it", "nl")
        generateLocaleConfig = true // per-app language on Android 13+
    }

    signingConfigs {
        // Signing key, first match wins:
        //  1. TVBEAM_KEYSTORE_FILE & co. environment variables (GitHub Actions, from the repository secrets)
        //  2. ~/.tvbeam/signing.properties (the maintainer's machine, never committed)
        //  3. the public development key from signing/ (forks and development builds)
        // Official releases are signed with the private key, so builds with the public key can't replace them.
        create("tvb") {
            val ks = System.getenv("TVBEAM_KEYSTORE_FILE")
            val local = File(System.getProperty("user.home"), ".tvbeam/signing.properties")
            if (!ks.isNullOrBlank()) {
                storeFile = file(ks)
                storePassword = System.getenv("TVBEAM_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("TVBEAM_KEY_ALIAS")
                keyPassword = System.getenv("TVBEAM_KEY_PASSWORD")
            } else if (local.isFile) {
                val p = Properties().apply { local.inputStream().use { load(it) } }
                storeFile = File(local.parentFile, p.getProperty("storeFile"))
                storePassword = p.getProperty("storePassword")
                keyAlias = p.getProperty("keyAlias")
                keyPassword = p.getProperty("keyPassword")
            } else {
                storeFile = rootProject.file("signing/tvbeam-shared.keystore")
                storePassword = "android"
                keyAlias = "tvb"
                keyPassword = "android"
            }
        }
    }

    buildTypes {
        debug {
            signingConfig = signingConfigs.getByName("tvb")
        }
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"))
            signingConfig = signingConfigs.getByName("tvb")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

kotlin {
    compilerOptions { jvmTarget.set(JvmTarget.JVM_17) }
}

dependencies {
    // No AndroidX: the TV app only uses the platform APIs and stays tiny.
    implementation(project(":receiver-core"))
}
