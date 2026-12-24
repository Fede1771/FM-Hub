# Cierre de Rendimiento · 24 de diciembre de 2026

**Alcance:** Rendimiento y planificación a 1440×1000 y 420×860 px, con el tema claro de club y navegación por teclado. Se inspeccionaron `test-results/` en JSON y PNG tras `./review-quality.ps1`.

## Hallazgos y cambios

- La leyenda de evolución se superponía al control de zoom en móvil. Se colocó sobre el área del gráfico. La captura móvil muestra ambos separados.
- El checkbox «Incluir juveniles sub-21» medía 13×22 px en escritorio y 13×44 px en móvil. Ahora mide 24×24 y 44×44 px respectivamente. Se activó con Espacio en Playwright.
- La vista sólo indicaba que la muestra era parcial. Ahora informa informes vinculados, informes con minutos y con nota, y el mínimo faltante para 11 jugadores por partido. El tamaño de los puntos de nota representa la cantidad de notas; la tabla conserva la cifra exacta.
- La partida real de prueba contenía 67 jugadores y 408 informes individuales, pero el lector de calendario de `fmsave` no pudo interpretar su formato (`game_db`: no se encontró la tabla de estadios). La vista informa que no puede vincular esos informes de forma segura; no publica estadísticas atribuidas sin partidos verificables. La extracción pasó los controles de consistencia. Se usó una copia local temporal; no se modificó el guardado original.
- Una plantilla sintética de 26 jugadores con apariciones en tres partidos pasó la prueba de gráficos, cobertura y ancho de pantalla. No sustituye una validación visual con la partida real, que depende de que el lector de calendario soporte su formato.
- El servidor de pruebas ahora se apaga por el endpoint local al finalizar Playwright. El bloqueo de cierre dejó de ocurrir en la revisión de calidad y en las ejecuciones de pruebas comprobadas.

## Comprobaciones

- `./review-quality.ps1`: salida 0; revisión visual 2/2 y detector Impeccable ejecutado.
- JSON de las cuatro vistas a ambos anchos: 0 desbordes, 0 recortes, 0 objetivos pequeños y 0 fallos de contraste. En resumen quedan dos textos sobre un degradado por ancho que la sonda no mide; se inspeccionaron visualmente en los PNG con el tema claro. El resto registra 0 contrastes sin medir.
- `npm run test:ui`: 40 casos en escritorio y móvil; `npm run test:frontend`: 17; suite Python: 195, con 7 omitidos. `git diff --check`: sin errores.
- `npm run unslop:detect`: 39 avisos estáticos ya presentes en otras zonas (1 notable, 38 menores), ninguno sobre el bloque nuevo. La salida 2 representa hallazgos estéticos, no fallo de ejecución.

**Rendimiento de ejecución:** no perfilado. La prueba de plantilla numerosa fue sintética por la incompatibilidad del calendario con el lector 0.18.0. Esta incompatibilidad se resolvió después con la actualización documentada en [Compatibilidad de partidas](2026-12-24-0200-compatibilidad-partidas.md).
