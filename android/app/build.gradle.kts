plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// Valores opcionais embutidos no APK no momento do build (via -PtelegramBot=... -PntfyTopic=...)
val telegramBot = (project.findProperty("telegramBot") as String?)?.trim() ?: ""
val ntfyTopic = (project.findProperty("ntfyTopic") as String?)?.trim() ?: ""

android {
    namespace = "br.com.sefazalerta"
    compileSdk = 35

    defaultConfig {
        applicationId = "br.com.sefazalerta"
        minSdk = 26
        targetSdk = 35
        versionCode = 1
        versionName = "1.0"

        buildConfigField("String", "TELEGRAM_BOT", "\"$telegramBot\"")
        buildConfigField("String", "NTFY_TOPIC", "\"$ntfyTopic\"")
    }

    buildFeatures {
        buildConfig = true
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro",
            )
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    kotlinOptions {
        jvmTarget = "17"
    }
}

dependencies {
    // Sem dependências externas: só o framework Android + Kotlin stdlib.
}
