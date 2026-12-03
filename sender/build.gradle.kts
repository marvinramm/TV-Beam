import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.kotlin.compose)
}

android {
    namespace = "app.tvbeam.sender"
    compileSdk = 36

    defaultConfig {
        applicationId = "app.tvbeam.sender"
        minSdk = 29 // Android 10: needed for system audio capture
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

    buildFeatures { compose = true }
}

kotlin {
    compilerOptions { jvmTarget.set(JvmTarget.JVM_17) }
}

dependencies {
    implementation(project(":protocol"))
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.material3)
}
