set -x
adb shell wm size 1280x800; adb shell wm density 160; adb shell settings put system user_rotation 0
adb shell settings put secure immersive_mode_confirmations confirmed
sleep 3
A=android/app/build/outputs/apk
adb install -r -t $A/debug/app-debug.apk; adb install -r -t $A/androidTest/debug/app-debug-androidTest.apk
adb logcat -c
# a veces el emulador arranca sin wifi, y la prueba de conexión lo necesita
adb shell svc wifi enable; for i in $(seq 45); do adb shell cmd wifi status | grep -q "Wifi is connected" && break; sleep 2; done; adb shell cmd wifi status | head -4
adb logcat -v time > registro-android.txt 2>&1 &
timeout 1500 adb shell am instrument -w com.cueline.tablet.demo.test/androidx.test.runner.AndroidJUnitRunner | tee resultado.txt
mkdir -p fotos; timeout 120 adb pull /sdcard/Android/data/com.cueline.tablet.demo/files/fotos/. fotos/
timeout 60 adb logcat -d | grep -E "AndroidRuntime|RuntimeShader|FATAL|SkRuntimeEffect" | head -40
# la app que se entrega, reducida y firmada, también debe abrir
timeout 60 adb wait-for-device || { echo "El emulador se apagó. Lo último que dijo:"; tail -60 registro-android.txt | cut -c1-240; pgrep -a qemu; sudo dmesg | tail -15; exit 1; }
adb uninstall com.cueline.tablet.demo; adb install $A/release/app-release.apk && adb shell am start -W -n com.cueline.tablet.demo/cueline.tablet.MainActivity
sleep 14; adb exec-out screencap -p > entrega.png; adb shell pidof com.cueline.tablet.demo || exit 1
python3 -c "print('peso de la foto', __import__('os').path.getsize('entrega.png'))"
convert entrega.png -quality 80 fotos/99-entrega.jpg || cp entrega.png fotos/99-entrega.jpg
grep -q "^OK (" resultado.txt
