plugins { id("com.android.application"); kotlin("android"); id("org.jetbrains.kotlin.plugin.compose") }

android {
    namespace = "cueline.tablet"
    compileSdk = 35
    defaultConfig {
        // se queda con el nombre de la primera demo para poder actualizarla. La definitiva será otra app
        applicationId = "com.cueline.tablet.demo"
        minSdk = 26
        targetSdk = 35
        versionCode = (System.getenv("GITHUB_RUN_NUMBER") ?: "1").toInt()
        versionName = "beta 0.6.1"
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }
    buildFeatures { compose = true; buildConfig = true }
    // la animación de entrada es el mismo archivo del programa de Windows
    sourceSets["main"].assets.srcDir("../../src/App/Recursos")
    sourceSets["androidTest"].assets.srcDir("../../tests")
    androidResources { noCompress += "cuadros" }
    // La misma firma en cada compilación: con otra, Android no deja instalar una versión encima de la anterior.
    // Se nombra el archivo porque Android busca el suyo en otra carpeta y, si no está, crea una firma nueva.
    val firma = file(System.getProperty("user.home") + "/.android/debug.keystore")
    if (firma.exists()) signingConfigs.create("fija") { storeFile = firma; storePassword = "android"; keyAlias = "androiddebugkey"; keyPassword = "android" }
    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"))
            // firma de pruebas: sirve para instalar a mano, no para publicar
            signingConfig = signingConfigs.findByName("fija") ?: signingConfigs.getByName("debug")
        }
    }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    lint { checkReleaseBuilds = false }
}
kotlin { jvmToolchain(17) }

dependencies {
    implementation(project(":nucleo"))
    implementation(platform("androidx.compose:compose-bom:2024.12.01"))
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    androidTestImplementation("androidx.test:runner:1.6.2")
    androidTestImplementation("androidx.test.ext:junit:1.2.1")
    androidTestImplementation("androidx.test.uiautomator:uiautomator:2.3.0")
}
