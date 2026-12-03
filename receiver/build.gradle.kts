import org.jetbrains.kotlin.gradle.dsl.JvmTarget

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
        versionCode = 1
        versionName = "1.0.0"
    }

    androidResources {
        // Only ship the app's own languages (drops unused library translations).
        localeFilters += listOf("en", "de")
        generateLocaleConfig = true // per-app language on Android 13+
    }

    signingConfigs {
        // Own release key if the environment variables are set (e.g. from GitHub secrets),
        // otherwise the shared project key from signing/, so every build can update every other build.
        create("tvb") {
            val ks = System.getenv("TVB_KEYSTORE_FILE")
            if (!ks.isNullOrBlank()) {
                storeFile = file(ks)
                storePassword = System.getenv("TVB_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("TVB_KEY_ALIAS")
                keyPassword = System.getenv("TVB_KEY_PASSWORD")
            } else {
                storeFile = rootProject.file("signing/tvb-shared.keystore")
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
    implementation(project(":protocol"))
}
