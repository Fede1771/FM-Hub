# Compatibilidad de partidas · 24 de diciembre de 2026

**Hallazgo:** la dependencia fijada en fmsave 0.18.0 no podía localizar la tabla de estadios de varios guardados FM27 27.2.1; en consecuencia, la lectura de fixtures quedaba vacía aunque había informes individuales. Una solución específica para el club no habría cubierto otros builds.

**Cambio:** fmsave 0.24.0 quedó fijado en las dependencias de instalación. La aplicación conserva el flujo de actualización de lectura de la copia local; se aclaró su texto. Las correcciones publicadas entre ambas versiones incluyen el lector de estadios y calendarios de FM27 27.2.0 y 27.2.1. Los errores de formatos futuros siguen mostrándose sin atribuir informes a partidos no verificados.

## Matriz de guardados reales

Se leyeron las cuatro partidas disponibles en la carpeta facilitada por el usuario, sin alterar originales. Los resultados son conteos, sin datos personales:

| Índice | Build | Plantilla | Fixtures del club | Informes extraídos | Partidos jugados visibles | Informes vinculados | Extracción |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| 0 | 27.2.1+2536568 | 82 | 49 | 1002 | 10 | 171 | Sin errores |
| 1 | 27.0.1+2503222 | 44 | 117 | 4487 | 116 | 312 | Sin errores |
| 2 | 27.2.1+2536568 | 89 | 91 | 2945 | 61 | 281 | Sin errores |
| 3 | 27.2.1+2536568 | 67 | 44 | 408 | 6 | 108 | Sin errores |

La diferencia entre informes extraídos y vinculados es esperable: sólo se vinculan jugadores de la plantilla actual con partidos verificados del primer equipo. No se infieren informes de otras categorías ni de jugadores ya transferidos.

## Revisión

- Suite Python con fmsave 0.24.0: 195 pruebas, 7 omitidas, salida 0.
- `npm run test:ui`: 40 casos de escritorio y móvil, salida 0. `npm run test:frontend`: 17, salida 0.
- `./review-quality.ps1`: salida 0. Se revisaron las capturas y JSON de 1440 y 420 px con colores de club y teclado en el cierre anterior.

**Límite:** cuatro partidas de dos builds confirman compatibilidad para esas muestras, no para un formato futuro o un archivo dañado. El lector informa fallos específicos y FM Hub conserva la importación anterior.
