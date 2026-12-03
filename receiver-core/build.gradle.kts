import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins {
    alias(libs.plugins.android.library)
    alias(libs.plugins.kotlin.android)
}

// UI-free receiver: stream server, discovery, hardware decoding and audio playback.
// Used by the TV app in this repo and embeddable in other TV apps (e.g. a launcher).
android {
    namespace = "app.tvbeam.receiver.core"
    compileSdk = 36

    defaultConfig {
        minSdk = 26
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
    // No AndroidX: platform APIs only, so the TV app stays tiny.
    api(project(":protocol"))
    api(libs.zxing.core)
}
