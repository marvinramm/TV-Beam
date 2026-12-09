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
        versionCode = 5
        versionName = "1.3.0"
    }

    androidResources {
        // Only ship the app's own languages (drops unused library translations).
        localeFilters += listOf("en", "de", "fr", "es", "it", "nl")
        generateLocaleConfig = true // per-app language on Android 13+
    }

    signingConfigs {
        // Own release key if the environment variables are set (e.g. from GitHub secrets),
        // otherwise the shared project key from signing/, so every build can update every other build.
        create("tvb") {
            val ks = System.getenv("TVBEAM_KEYSTORE_FILE")
            if (!ks.isNullOrBlank()) {
                storeFile = file(ks)
                storePassword = System.getenv("TVBEAM_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("TVBEAM_KEY_ALIAS")
                keyPassword = System.getenv("TVBEAM_KEY_PASSWORD")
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

    buildFeatures { compose = true }

    testOptions {
        unitTests {
            isIncludeAndroidResources = true
            all {
                // ./gradlew :sender:testDebugUnitTest -Pscreenshots renders the UI to docs/screenshots/compose/
                it.systemProperty("roborazzi.test.record", project.hasProperty("screenshots").toString())
                it.systemProperty("tvbeam.screenshotDir", rootProject.file("docs/screenshots/compose").absolutePath)
            }
        }
    }
}

kotlin {
    compilerOptions { jvmTarget.set(JvmTarget.JVM_17) }
}

// Robolectric's Android image, resolved by Gradle (cached, works behind proxies) instead of at test time.
val robolectricRuntime: Configuration by configurations.creating
val copyRobolectricRuntime by tasks.registering(Sync::class) {
    from(robolectricRuntime)
    into(layout.buildDirectory.dir("robolectric-runtime"))
}
tasks.withType<Test>().configureEach {
    dependsOn(copyRobolectricRuntime)
    systemProperty("robolectric.offline", "true")
    systemProperty("robolectric.dependency.dir", layout.buildDirectory.dir("robolectric-runtime").get().asFile.absolutePath)
}

dependencies {
    implementation(project(":protocol"))
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.material3)
    implementation(libs.play.services.code.scanner)
    implementation(libs.androidx.fragment)

    testImplementation(libs.junit)
    testImplementation(libs.robolectric)
    testImplementation(libs.roborazzi)
    testImplementation(libs.roborazzi.compose)
    testImplementation(libs.androidx.compose.ui.test.junit4)
    debugImplementation(libs.androidx.compose.ui.test.manifest)
    robolectricRuntime(libs.robolectric.android.all)
}
