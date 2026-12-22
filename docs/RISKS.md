# Riesgos
**Medio, perfil Standard.** Integra otro programa y guarda datos, pero el operador siempre puede lanzar a mano en Arena. Como se usa en vivo, se agrega una condición: ninguna versión se usa en un show sin pasar la prueba de resistencia y un ensayo real.

## Hallazgos de base
| ID | Hallazgo | Evidencia | Certeza |
|---|---|---|---|
| H1 | Las caídas ocurren cada 5 s. El prototipo consulta la composición completa de Arena cada 4 s más el tiempo de respuesta. | Registro del usuario y código | Alta |
| H2 | En cada ciclo el timecode avanza unos 4,5 s en vez de 5: el generador se detiene cerca de medio segundo. No es solo un error de lectura. | Registro: 26:09, 30:22, 35:06, 39:21 | Alta |
| H3 | Leer una composición grande congela el audio del prototipo en Python. | Prueba con datos ficticios: 1.800 clips, 0,13 s; 5.000 clips, 0,32 s | Media: la composición real tiene 19 capas, 5 grupos y 78 columnas (hasta 1.482 espacios); falta medirla |
| H4 | La API de Arena permite controlar clips, columnas, capas, grupos, decks, efectos y composición. | Especificación pública de la API | Alta |
| H5 | Por WebSocket, Arena avisa los cambios. Evita consultar todo cada pocos segundos. | Documentación de Resolume | Alta; falta probar qué avisa al mover un clip |
| H6 | La especificación revisada no permite manejar el modo SMPTE de un clip ni el panel Notes. | Especificación pública | Media: puede no ser la última versión |
| H7 | No se encontró una forma oficial de agregar paneles propios dentro de Arena. Los plugins son fuentes o efectos de video. | Búsqueda pública | Media |
| H8 | El driver de Waves no conecta una salida local con una entrada local. | Guía de Waves | Alta |
| H9 | VB-CABLE permite probar app y Arena en el mismo PC. | Prueba del usuario | Alta |
