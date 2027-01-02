# CueLine para tablet
App Android que muestra y controla CueLine por la red local. El **modo demo** funciona sin computador.

- `nucleo/`: datos, pedidos y reglas del reloj. No depende de Android. `Red.kt` encuentra los computadores y entra; `ServidorRed.kt` habla con uno; `ServidorDemo.kt` lo inventa dentro de la tablet.
- Por USB: se enciende el anclaje USB en la tablet y el computador aparece en la lista. `Conexion.kt` dice qué redes hay y `Red.kt` elige; el paso entre cable y wifi se prueba con dos direcciones de la misma máquina, no con un cable real.
- `pc-de-prueba/`: el servidor de verdad del programa de Windows, con Arena, tarjetas y show inventados. Se abre con `dotnet run --project android/pc-de-prueba -p:Pc=<carpeta de la rama servidor>` y las pruebas de red corren con `CUELINE_PC=47810`.
- `app/`: las pantallas, en Kotlin y Compose. Colores, letras y radios en `Tema.kt`; el vidrio en `Vidrio.kt` (con lente desde Android 13, más simple en los anteriores).
- La app usa la red local para hablar con el computador, e internet solo para sus versiones nuevas (`Actualizador.kt`). Se instala aparte de la definitiva.
- Al subir a `android-tablet` con otro `versionName`, y si pasan las pruebas, la app se publica en la versión previa `tablet` de GitHub. De ahí la toman las tablets. Todas deben llevar la misma firma: con otra, Android no actualiza, y la compilación no la publica.
- La animación de entrada se toma de `src/App/Recursos` al compilar.

Las pantallas solo conocen la interfaz `Servidor`. Lo que se dicen tablet y computador está en `docs/PROTOCOLO.md`, en la rama `servidor`.

Pruebas: `gradle -p android :nucleo:test`. En cada subida a la rama, GitHub también recorre la app en un emulador y deja la app en los archivos de la compilación.
- La firma se guarda cifrada en la publicación `tablet` (`firma.cifrada`). La abre el secreto `CLAVE_FIRMA` del repositorio, que creó el Product Owner; cada compilación la recupera de ahí. Si se pierde ese secreto, la copia no se puede abrir.
