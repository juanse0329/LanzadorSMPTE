# CueLine para tablet
App Android que mostrará y controlará CueLine. Hoy solo existe el **modo demo**: sin servidor y sin tocar el programa de Windows.

- `nucleo/`: datos, pedidos, reglas del reloj y un computador de mentira (`ServidorDemo`). No depende de Android ni usa la red.
- `app/`: las pantallas, en Kotlin y Compose. Colores, letras y radios en `Tema.kt`; el vidrio en `Vidrio.kt` (con lente desde Android 13, más simple en los anteriores).
- La app demo solo usa internet para buscar y descargar sus versiones nuevas (`Actualizador.kt`). Se instala aparte de la definitiva.
- Al subir a `android-tablet` con otro `versionName`, y si pasan las pruebas, la app se publica en la versión previa `tablet` de GitHub. De ahí la toman las tablets. Todas deben llevar la misma firma: con otra, Android no actualiza, y la compilación no la publica.
- La animación de entrada se toma de `src/App/Recursos` al compilar.

Las pantallas solo conocerán la interfaz `Servidor`. Después de la 1.0 se agrega el que habla por la red, sin rehacerlas.

Pruebas: `gradle -p android :nucleo:test`. En cada subida a la rama, GitHub también recorre la app en un emulador y deja la app en los archivos de la compilación.
- La firma se guarda cifrada en la publicación `tablet` (`firma.cifrada`). La abre el secreto `CLAVE_FIRMA` del repositorio, que creó el Product Owner; cada compilación la recupera de ahí. Si se pierde ese secreto, la copia no se puede abrir.
