# CueLine
App nativa de Windows que ejecuta acciones en Resolume Arena según el timecode SMPTE que recibe por audio.

## Producto
- **Problema:** los videos ya siguen el SMPTE en Resolume Arena, pero alguien debe lanzarlos a mano.
- **Usuario:** operador de video en shows en vivo, en Windows, con audio Waves SoundGrid.
- **Objetivo:** que cada canción ejecute sola sus acciones en Arena según la hora SMPTE, sin riesgo para el show.
- **Fuera de alcance por ahora:** Mac, luces, varios servidores Arena a la vez, reproducir audio de canciones.

## Usar CueLine
- [Descargar](https://github.com/juanse0329/LanzadorSMPTE/releases/latest)
- [Guía de uso](docs/GUIA.md)
- [Hoja de contingencia](docs/CONTINGENCIA.md)

## Documentación del proyecto
- [Requisitos](docs/REQUIREMENTS.md)
- [Arquitectura](docs/ARCHITECTURE.md)
- [Recursos y tecnología](docs/RESOURCES.md)
- [Riesgos](docs/RISKS.md)
- [Validación](docs/VALIDATION.md)
- [Decisiones](docs/DECISIONS.md)
- [Entregas y puertas](ROADMAP.md)
- [Estado](STATUS.md)

`src/Nucleo` es la lógica, `src/App` el programa de Windows y `tests/Pruebas` las pruebas (`dotnet run --project tests/Pruebas`).

`prototipo/` guarda la versión en Python como referencia. No usar en shows: pierde el SMPTE con composiciones grandes.
