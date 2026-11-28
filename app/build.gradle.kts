plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

android {
    namespace = "com.mango.chat"
    compileSdk = 36

    defaultConfig {
        applicationId = "com.mango.chat"
        minSdk = 21          // Android 5.0：Compose 和 AGP 能接受的最低值
        targetSdk = 36
        versionCode = 56
        versionName = "Beta 3.7"
    }

    // 签名密钥随项目一起分发（keystore/debug.keystore），
    // 这样解开源码包编出来的 APK 签名与已发布版本一致，可以直接覆盖升级。
    signingConfigs {
        create("bundled") {
            storeFile = file("../keystore/debug.keystore")
            storePassword = "android"
            keyAlias = "androiddebugkey"
            keyPassword = "android"
        }
    }

    buildTypes {
        release {
            // Beta builds are signed with the debug key so they can be sideloaded directly.
            signingConfig = signingConfigs.getByName("bundled")
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
        }
    }

    compileOptions {
        // API 21–25 没有 java.time，靠脱糖补上
        isCoreLibraryDesugaringEnabled = true
        sourceCompatibility = JavaVersion.VERSION_11
        targetCompatibility = JavaVersion.VERSION_11
    }

    kotlinOptions {
        jvmTarget = "11"
    }

    buildFeatures {
        compose = true
    }
}

dependencies {
    coreLibraryDesugaring("com.android.tools:desugar_jdk_libs:2.1.4")
    // The Windows Phone 8 design kit: tiles, panorama, pivot, long list, and the WP8 motion.
    // The published AAR is vendored in libs/ because the network here proxies Maven Central with a
    // mirror that serves the POM but not reliably the AAR; the bytes are the Central ones (sha256
    // 0d1016268b4c9d5a98ad193bc06dbb6776ec8cd1bd02a5a2e8ae43be9ec3a253).
    implementation(files("libs/metro-1.0.1.aar"))

    // What the kit exposes as api(), declared here because a local AAR carries no metadata.
    implementation(platform("androidx.compose:compose-bom:2024.12.01"))
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.animation:animation")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.ui:ui-graphics")
    implementation("androidx.compose.material3:material3")

    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.8.7")
    implementation("androidx.activity:activity-compose:1.9.3")
}
