# Validación
## Comprobaciones con equipo real
Viable. Puntos por comprobar con el equipo real:

- **E1:** tamaño y tiempo de respuesta de la composición real.
- **E2:** app y Arena leyendo SoundGrid al mismo tiempo.
- **E3:** qué pasa con el identificador de un clip al moverlo, cambiar de deck y reabrir Arena.
- **E4:** ventana compacta siguiendo a la ventana de Arena.

## Evidencia vigente
- VB-CABLE: Arena recibió el SMPTE generado por el prototipo (Product Owner, 2026-12-22).
- Prototipo: pruebas de lectura, motor y lanzamientos con audio y Arena simulados. No cubren equipo real.
- Entrega 1, compilación 51168039213 en Windows: 77 de 77 pruebas. Resistencia de 60 s con 1.482 espacios y 8 MB leídos 288 veces: 0 pérdidas y 0 saltos. Arena y audio simulados.

## Pendiente en la entrega 1, con equipo real
- [ ] ASIO SoundGrid: abrir, leer y no alterar la frecuencia de la red.
- [ ] App y Arena leyendo la misma entrada a la vez (E2).
- [ ] VB-CABLE: Arena sincroniza y el volumen y el silencio responden.
- [ ] Mover un clip antes de su cue y confirmar que se lanza (E3).
- [ ] Columnas y columnas de grupo.
- [ ] 2 horas con la composición real, 0 cortes y 0 saltos (R1).
