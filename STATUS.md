# Estado: 2026-12-26
- Fase: validación.
- Publicada y probada por el Product Owner: 0.6.1.
- Para la 1.0 faltan: SoundGrid real, 2 horas seguidas y ensayo completo, que incluye las fallas de la hoja de contingencia.
- Próxima acción: entrega 4, cuando haya fecha con la tarjeta.
- En paralelo, rama `android-tablet`: app de tablet en modo demo. La 0.3 fue probada y aceptada por el Product Owner en su tablet (2026-12-25). La 0.4.1 trae los ajustes de línea gráfica (D052) y las actualizaciones desde la app (D053); pendiente su prueba en la tablet.
- En paralelo, rama `renovacion-pc`: CueLine Beta 0.7.5, la renovación completa del PC con los ajustes de D052 y las actualizaciones de D053. La 0.7.0 corrió de fondo en un show real: ver [validación](docs/VALIDATION.md).
- Bloqueo para la 1.0: saltos del SMPTE y errores de red con SoundGrid. La 0.7.5 los corrige en simulación; falta confirmarlo con la LV1.
- Si algo toca el motor en `main`, hay que llevarlo también a `renovacion-pc`.
- Después de la 1.0: servidor en el computador y unión con la tablet (1.1).
