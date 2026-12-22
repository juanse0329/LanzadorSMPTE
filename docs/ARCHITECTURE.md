# Arquitectura
Estado: aprobada en lo general; detalle por definir en la entrega 1.

- **Audio:** hilo propio que solo lee o genera SMPTE. Nada más puede frenarlo.
- **Motor de cues:** decide qué toca según la hora. Se prueba sin audio ni Arena.
- **Conexión con Arena:** WebSocket para recibir cambios y REST para órdenes. Trabaja aparte del audio.
- **Interfaz:** ventana principal y vista compacta, ambas sobre el mismo motor.
- **Datos:** un archivo por show, con guardado seguro y copia anterior.
