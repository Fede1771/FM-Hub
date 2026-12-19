# Revisión y pruebas — actualizado el 19/12/2026

Este documento conserva el historial de revisiones. Las secciones de versiones anteriores describen el estado y los releases de aquel momento.

## Comparación de caras instaladas — 19/12/2026

Se agregó una herramienta de solo lectura que compara IDs de archivos `ID.png` o
`face_ID.png` de un pack con nombres `face_ID.png` en una carpeta instalada.
Muestra presentes y faltantes con páginas de 250 filas, permite guardar la lista
de faltantes y prepara un pack nuevo con las faltantes o con todas las imágenes.
La salida usa nombres `face_ID.png` y un `config.xml` nuevo. Los PNG se copian sin
cambios; JPG y WEBP se intentan codificar como PNG sin recorte ni cambio de tamaño.

Se restauraron las dependencias desde NuGet y se ejecutó
`./build.ps1 -RunTests -RunPerformanceTests -OutputDirectory build/portable-1.7.0`.
El portable completo pasó **41 pruebas del motor**, **17 pruebas WPF**,
**11 pruebas de caché** y la prueba de rendimiento con **600.000 registros
sintéticos**. La prueba WPF incluye una captura de la nueva ventana y su diseño
compacto. Los casos nuevos verifican conteos, duplicados, exportación parcial y
completa, preservación de PNG, conversión de JPG, mapeos XML y conservación de
originales. No se probaron packs personales.

Se compiló el motor Python con PyInstaller y se generó un MSI local **1.8.1**
con WiX 4.0.6. El verificador oficial del contenido empaquetado pasó **10 pruebas
de integración**. El MSI no está firmado digitalmente.

## Integración 0.4.0 — 07/11/2026

Se integró la skill oficial de Impeccable en el repositorio con revisión fija,
licencia, contexto de producto y guía de diseño WPF. Se incorporaron recursos de
tema compartidos, cambios pendientes incrementales, recuperación de estados
vacíos, foco de teclado, atajos y una vista previa adaptable con pie de guardado fijo.

La validación final pasó **33 pruebas del motor y 16 pruebas WPF**, además de la
regeneración sintética de 600.000 entradas en seis tandas. Se verificaron
contraste de recursos, cancelación, reversiones, conservación de ediciones al
reescanear, búsqueda global y renderizado a diferentes tamaños. La comprobación
nativa incluyó F2, edición de un ID y Ctrl+S con una copia de los ejemplos.

La carpeta del proyecto se trasladó de C: a E: durante el trabajo. Se repitieron
compilación y suites en la nueva ubicación para conservar evidencia reproducible.
No se accedió al pack personal ni se repitieron pruebas dentro de Football Manager.
Los renders a distintas escalas no sustituyen cambiar el DPI real de Windows.

Ver [el informe de integración](IMPECCABLE.md), [las pruebas del motor](validation-0.4.0/test-results.json),
[las pruebas WPF](validation-0.4.0/ui-test-results.json) y [el manifiesto](validation-0.4.0/build-manifest.json).

## Confirmación del usuario y prueba pendiente

El 28/10/2026, después de volver a abrir FM26, el usuario confirmó que las caras de los jugadores y técnicos que pudo identificar en una revisión rápida se mostraban correctamente. Esto amplía la comprobación visual inicial de Haaland a una muestra manual adicional. No se contabilizó esa muestra ni se revisaron todas las personas del pack.

Queda pendiente repetir la prueba en su otra PC, donde tiene la colección completa. Tampoco se validaron allí el rendimiento, las rutas de archivos o los otros tipos de gráficos. El README incluye los pasos para llevar el portable, probar con los ejemplos y pasar después al pack real.

## Actualización 0.3.0 — procesamiento por tandas (31/10/2026)

Se eliminó la reconstrucción de costo cuadrático causada por borrar, uno por uno, los nodos de sangría del XML. `Build` reconstruye las colecciones una sola vez; el guardado de producción utiliza `XmlReader`/`XmlWriter`, sin un árbol XML completo ni un string completo del resultado. Conserva opciones, comentarios, instrucciones de procesamiento, atributos, contenido significativo y metadatos con namespaces.

El escaneo obtiene atributos desde las entradas del directorio, procesa bloques de hasta **100.000 imágenes** y recupera los IDs antes de validar cada tanda. Un índice global detecta colisiones entre tandas; al editar una fila se actualizan los grupos afectados. Buscar y cambiar filtros no repite la validación. La primera tanda publica una muestra de hasta 250 filas mientras continúa el trabajo; la edición se habilita al completar la carga.

Se conserva un solo modelo editable e índice global del pack; la memoria de esos datos sigue creciendo con la colección. Se liberan los buffers transitorios de cada tanda y el guardado usa una instantánea compacta e inmutable de referencias a cadenas. Las miniaturas y los datos técnicos se cargan fuera del dispatcher, con dos decodificaciones simultáneas y caché LRU de 2.048 entradas.

Cancelar sigue accesible aunque la superficie de edición esté deshabilitada. Se comprueba cancelación durante la preparación, la escritura y antes de publicar. El archivo temporal se verifica completo y se reemplaza atómicamente al terminar, con respaldo exacto. Las pruebas también comprueban que un config cambiado durante la preparación no se sobrescriba y que los temporales se retiren ante cancelación o error.

**Portable 0.3.0: 32 pruebas del motor y 11 de interfaz aprobadas.** Incluyen equivalencia entre validación incremental y completa después de 200 ediciones, tanda parcial de 100.000 + 3 entradas, atributos offline, duplicados entre tandas, namespaces, metadatos, instantáneas inmutables, vista previa acotada, cancelación y selección rápida de imágenes. Las imágenes PNG de prueba conservan su hash después del guardado. Una comprobación visual adicional cargó un pack sintético mediante la ventana WPF fuera de pantalla; sus miniaturas, tabla, vista previa y paginación se comprobaron en la captura.

La prueba de rendimiento crea un XML **existente, con sangría**, de 600.000 retratos y un mapeo ajeno. Simula 600.000 entradas de directorio y ejecuta seis tandas de 100.000; introduce una colisión entre la primera y segunda tanda y comprueba su corrección incremental. Regenera dos veces el archivo existente y verifica independientemente todos los pares origen/destino, unicidad, metadatos, una asociación por línea, UTF-8 sin BOM, ausencia de publicación parcial y respaldos exactos.

| Medición | Resultado |
| --- | --- |
| Importación del XML sintético existente | 0,93 s |
| Seis tandas simuladas con validación | 2,77 s |
| Primera regeneración del XML existente | 1,10 s; 172,51 MiB asignados |
| Segunda regeneración del XML existente | 0,94 s; 172,51 MiB asignados |
| Resultado de cada pasada | 600.001 asociaciones en 48.378.138 bytes |
| Escenario WPF con 600.000 filas | 5,59 s; pausa máxima medida del dispatcher de 67,67 ms |

Las asignaciones son acumuladas por operación, no RAM retenida. El pico de aproximadamente 1,20 GiB (1.227 MiB) del proceso de rendimiento incluye el generador, el modelo, los índices y el verificador independiente; no es una medición de la aplicación en reposo. Los tiempos son de esta PC, con pruebas ejecutadas secuencialmente a prioridad baja fuera del entorno restringido. La enumeración grande usa entradas simuladas; no se afirma el mismo tiempo para 600.000 imágenes físicas.

A pedido del usuario se agregó una prueba **de carga del pack real, solo lectura**, con el portable 0.3.0: 583.338 imágenes y 583.338 IDs recuperados en **4,4169951 s**. La ventana recibió 130 pulsos del dispatcher y la pausa máxima medida fue de 79,7022 ms. Se utilizó la ventana WPF fuera de pantalla, a prioridad baja y fuera del entorno restringido; el tiempo incluye renderizado y el hash final. La caché y otras actividades del equipo pueden afectar el resultado.

El SHA-256 del config antes y después fue idéntico: `0c1ce2072a61bf4ce00ceb6a3edcdb368e300404829790aab0fec675f27418ac`. **No se generó ni modificó el config, no se escribieron imágenes, y no se cerró, reinició ni modificó FM26.** Todas las escrituras de las pruebas están dentro de `build/test-output/`. El portable se publicó en `build/portable-0.3.0/`; las carpetas de versiones anteriores no se reemplazaron.

Resultados: `docs/test-results.json`, `docs/ui-test-results.json`, `docs/large-pack-performance.json`, `docs/batch-performance-results.json` y `docs/real-load-performance.json`. Se pueden repetir con `./build.ps1 -RunTests -RunPerformanceTests -OutputDirectory build/portable-0.3.0`.

## Corrección 0.2.3 — packs de cientos de miles de imágenes (29/10/2026)

La lectura y el análisis del config, la importación de IDs, la validación y la construcción del XML se ejecutan fuera del hilo de la ventana. Las copias de filas y las actualizaciones masivas se dividen en bloques de 1.000 elementos que ceden tiempo al dispatcher. Se eliminó la construcción completa y redundante del XML en el hilo de interfaz antes de guardar.

La tabla solo recibe una página de 250 filas. La búsqueda y los filtros abarcan el pack completo, cancelan cálculos obsoletos y esperan 200 ms para agrupar cambios seguidos. La generación y Aplicar al pack conservan el alcance completo; la selección y el pegado actúan sobre la página actual. Se mantiene la selección al actualizar una página sin cambios. La vista previa del XML se limita a 200 mapeos para evitar cargar cientos de miles de líneas en un TextBox; el archivo generado incluye todos.

**Portable 0.2.3: 23 pruebas del motor y 9 de interfaz aprobadas.** La prueba con 600.000 registros sintéticos verifica navegación entre páginas, búsqueda global con consultas sucesivas, duplicados fuera de la página, exclusión y corrección, aplicación de regla a todo el pack y exportación de exactamente 600.000 mapeos. Durante ese escenario completo se midieron 335 pulsos del dispatcher, con una pausa máxima de 56,9 ms y 10,98 s de tiempo total. Son mediciones de esta máquina y este conjunto de prueba; no equivalen al tiempo de lectura de 600.000 archivos reales.

La comprobación de lectura del pack real encontró **583.338 imágenes**, recuperó **558.430 IDs** del config y dejó habilitada la generación. La pasada final, con la ventana WPF creada fuera de pantalla, miniaturas y captura comprobada visualmente, tardó 68,93 s, con una pausa máxima medida del dispatcher de 75,1 ms. El SHA-256 del config antes y después fue idéntico: `ca92cc318629ad0398b655f5ca3ccc7a95a06df198a3ab8d09fc9c0539c4960f`. No se generó un nuevo XML ni se modificaron las imágenes del pack real. Esta prueba comprueba carga y respuesta de la aplicación; no certifica todos los retratos dentro del juego. La medición se hizo en el entorno restringido: el análisis posterior midió 57,75 s en consultas individuales de atributos dentro de ese entorno y 8,25 s fuera. El total de 68,93 s no debe interpretarse como una comparación directa con el portable ejecutado normalmente.

Resultados públicos: `docs/test-results.json`, `docs/ui-test-results.json` y `docs/large-pack-performance.json`. Los informes con la ruta del pack real permanecen en `build/test-output/`. El portable 0.2.3 está en `build/portable-0.2.3/`; `build/portable/` conservó la versión anterior porque sus archivos estaban en uso.

Para repetir una comprobación de carga de un pack real se agregó `--ui-load-test CARPETA INFORME`. Abre la ventana de prueba fuera de pantalla, carga el pack, mide el dispatcher, guarda una captura y verifica el SHA-256 del config. Rechaza guardar el informe dentro de la carpeta del pack.

## Corrección 0.2.2 — menús oscuros

Se reemplazó la plantilla del menú contextual para retirar la columna clara de iconos del estilo del sistema, que se superponía al texto. El menú ahora tiene un fondo oscuro uniforme, margen propio y separadores oscuros con estilo explícito. La misma corrección se aplica a Herramientas y al clic derecho de la tabla.

Se comprobaron visualmente ambos menús abiertos en la aplicación; las opciones se leen completas. La compilación portable 0.2.2 y sus 8 pruebas de controles WPF pasan. El motor de XML no cambió: sus 23 pruebas aprobadas corresponden a la revisión 0.2.1. No se regeneró el config del juego para este ajuste visual.

Captura del menú: `docs/images/menu-herramientas-022.jpg`.

## Corrección 0.2.1 — XML aparentemente vacío

El usuario informó que el config se veía vacío en Notepad++. La lectura del archivo encontró las 35.170 asociaciones, pero el formato tenía 35.170 líneas en blanco y una sola línea de 2.869.119 caracteres con los registros juntos al final.

La causa era la conservación de nodos de texto con la sangría del XML anterior. Al retirar y reinsertar los registros, esos espacios quedaban en la lista y el escritor trataba el contenido como mixto. La corrección elimina solo los espacios de formato de la raíz y de `list id="maps"`; conserva comentarios, opciones y contenido de otros elementos.

Se reprodujo el fallo con una prueba nueva antes del cambio. Tras corregirlo, la prueba regenera el mismo config tres veces, comprueba un registro por línea, ausencia de líneas vacías, conservación de metadatos y respaldos exactos. **23 pruebas del motor y 8 de controles WPF aprobadas** en el portable 0.2.1.

Se reparó el formato del config real con reemplazo atómico y un respaldo exacto `config.xml.bak-formato-20261028-104743-7137329`. Se comprobó igualdad del contenido XML antes y después de normalizar: 35.170 asociaciones, 35.170 líneas de registros y cero líneas vacías. El SHA-256 del archivo reparado es `35ad676b2ea1cb13a5f6da7bf3d8d82243d88dda8c1abc48f486fed20d4737a5`, coincidente con el config original correctamente formateado. Los informes detallados están en `build/xml-format-repair/`.

## Actualización 0.2 — interfaz e iconfaces

- Se reemplazó el panel de botones por tres categorías: Caras, Escudos y Camisetas. Cada una muestra solo sus selectores. Las variantes de escudos de versiones anteriores se habilitan desde opciones avanzadas.
- Se retiraron el retrato pequeño y la regla de generación `person/ID/icon`. Las carpetas `iconfaces` se omiten, incluso en el escaneo recursivo o si se abren directamente. Al combinar un XML se retiran sus entradas antiguas de iconos de caras; el archivo previo conserva respaldo al guardarse.
- El usuario confirmó que ya había borrado las imágenes de `iconfaces`. Se comprobó que no había ninguna carpeta con ese nombre dentro de `graphics` ni en la ubicación anterior de OneDrive. No se movieron ni respaldaron imágenes ausentes.
- Herramientas agrupa apertura de carpetas/XML, vista previa del XML, pegado de IDs, caché e integración con Windows. Las opciones avanzadas y el destino técnico empiezan plegados.
- Se eliminaron la repetición del nombre de archivo, la columna de destino interno, los ejemplos de XML permanentes y el banner duplicado de éxito. La vista previa del retrato es mayor y la selección de la tabla conserva el tema oscuro.
- Compilación portable 0.2 correcta: **22 pruebas del motor y 8 de controles WPF aprobadas**. Incluyen exclusión de iconfaces, retirada de mapeos antiguos y selectores por categoría.
- Prueba visual de carga con el pack real: 35.170 imágenes y 35.170 listas; se recuperaron los IDs del XML existente. No se volvió a guardar el XML del juego: su SHA-256 sigue siendo `35ad676b2ea1cb13a5f6da7bf3d8d82243d88dda8c1abc48f486fed20d4737a5`.
- La prueba de Haaland dentro de FM26, descrita al final, pertenece a la versión anterior. No se reinició el juego para esta actualización de interfaz.

## Resultado de la aplicación

- Compilación Release portable Windows x64 correcta.
- **23 pruebas del motor y 8 pruebas de controles WPF correctas en 0.2.1.** Los resultados vigentes se copian a `docs/test-results.json` y `docs/ui-test-results.json`.
- Prueba visual con la carpeta real: 35.170 imágenes, 35.170 listas, miniaturas y retrato seleccionado visibles.
- Generación desde el botón de la interfaz en `C:\Users\feder\Documents\Sports Interactive\Football Manager 26\graphics\faces\config.xml`.
- Validación independiente del XML con Python: 35.170 entradas, 35.170 fuentes únicas, 35.170 destinos únicos, archivos existentes y ruta `graphics/pictures/person/ID/portrait` correcta según el ID del nombre. UTF-8 sin BOM. Cero entradas inválidas.
- Esta comprobación no consulta la base de datos del juego: no demuestra que cada número exista en la partida ni que cada foto corresponda a esa persona.

## Comprobación de las imágenes reales

Se leyeron las 35.170 imágenes locales y se forzó la decodificación completa de sus píxeles con WPF. La pasada general verificó 35.162; los otros ocho archivos se comprobaron después con el auditor corregido, WPF y Pillow.

Los ocho contienen datos adicionales después de IEND. Los bloques PNG de esos archivos tienen CRC correcto y las imágenes se decodifican completas a 250 × 250. Se registran como aviso, no como archivos dañados. No se modificaron las imágenes originales.

Informes detallados, con nombres e IDs del pack personal, permanecen en `build/` y están excluidos de Git:

- `build/fm26-audit/validated-pack.json`: resultado consolidado, dimensiones y SHA-256 de las imágenes.
- `build/fm26-audit/xml-validation.json`: comprobación independiente del XML real.
- `build/audit-trailing-png-result/pack-audit.json`: segunda comprobación de los ocho PNG con datos al final.

## Fallos corregidos

1. **Reglas aplicadas involuntariamente a todo el pack.** Elegir una regla ahora solo la selecciona. Los botones de aplicación deciden el alcance.
2. **Guardado compartiendo filas con la interfaz.** El trabajo en segundo plano recibe copias independientes. Durante el guardado se bloquea la edición y no se aceptan guardados simultáneos.
3. **Cambios perdidos al activar subcarpetas.** El reescaneo de la misma carpeta conserva IDs editados, inclusiones y reglas.
4. **Carga fallida conservando filas de otra carpeta.** Se invalida el destino y se vacían las filas si falla la carga vigente; un escaneo cancelado no sustituye al nuevo.
5. **Actualización masiva lenta.** Aplicación a selección, exclusión múltiple y pegado se validan una vez por lote.
6. **Filtros desactualizados.** Los problemas corregidos desaparecen del filtro; las filas excluidas no se cuentan como problemas activos.
7. **Pegado ambiguo de IDs.** Solo se aceptan números ASCII positivos; el orden corresponde a las filas visibles. Un texto inválido no cambia filas. El pegado normal de una celda sigue funcionando.
8. **Bucles mediante enlaces en directorios antecesores.** La detección de carpetas visitadas resuelve todos los componentes del camino. Pruebas con uniones NTFS reales, alias y ciclos; ya no se da por aprobada una prueba que no consiguió crear la unión.
9. **Importación y combinación del XML.** Se normalizan separadores. Las entradas importadas correspondientes a IDs editados o filas excluidas se retiran al combinar, conservando otras entradas. Se analiza la misma instantánea de bytes que se verifica al guardar.
10. **Detección incorrecta de FM26.** Se comparan nombres exactos de procesos, para no detectar FM Graphics Studio como si fuera el juego.
11. **Limpieza de caché.** La carpeta real observada es `Caches`. Se exige cerrar el juego, se pide confirmación, no se siguen enlaces y se informan elementos omitidos. Solo se probó la eliminación con archivos temporales del proyecto.
12. **Miniaturas vacías en PNG reales.** Se eliminó la carga diferida y se materializan píxeles Pbgra32 antes de cerrar el archivo. Se verificaron colores y transparencia con un PNG indexado independiente y se comprobaron las caras reales en la ventana.
13. **Memoria de miniaturas.** Se limita la caché a 2.048 entradas. No se midieron FPS ni se afirma rendimiento constante a 60 FPS.
14. **Auditor PNG.** Se distingue un PNG truncado de uno con datos extra después de IEND. Prueba de regresión incluida.

## Compatibilidad con FM26 y límites

La [guía del foro de SI, publicada el 23/10/2025](https://community.sports-interactive.com/forums/topic/593885-fm26-updates-to-custom-graphics/) advierte sobre nombres repetidos, indica que los iconos de caras no son necesarios y enumera variantes antiguas que no se usan. No equivale a una garantía de compatibilidad con todas las versiones posteriores.

Para esta prueba se usa **solo `faces`, Retratos · Normal, sin recorrido de subcarpetas**. No se genera un config de `iconfaces`. El XML queda junto a las imágenes y no depende de rutas anidadas; existe además un [reporte de problemas con rutas anidadas en FM26 26.1.2](https://community.sports-interactive.com/bugtracker/1644_football-manager-26-bugs-tracker/1890_pre-game-in-game-editors/pre-game-editor/fm26-ignores-configxml-paths-containing-any-subfolder-or-subdirectory-r44300/).

No se validaron dentro del juego todos los retratos, escudos, camisetas, franjas, iconos, fondos, JPG/JPEG o WebP. La prueba de extensión WebP comprueba detección del nombre, no decodificación ni compatibilidad de FM26. Tampoco se instaló o quitó la integración del menú contextual durante esta revisión.

La copia de OneDrive puede seguir cambiando el contenido. El informe describe los archivos presentes durante la comprobación; las futuras imágenes requieren revisar y volver a generar el config.

## Repetir las pruebas

```powershell
.\build.ps1 -RunTests

# Auditoría de lectura: el informe debe estar fuera del pack.
& '.\build\portable\FM Graphics Studio.exe' --audit-folder 'C:\ruta\faces' 'C:\ruta\informe'
```

Los modos `--self-test` y `--ui-self-test` usan carpetas de prueba. El auditor no guarda configuraciones en el pack: escribe un informe y, si corresponde, una vista previa del XML en el directorio de salida indicado. La auditoría completa de 35.170 imágenes tardó aproximadamente 325 segundos en esta máquina, con la copia de archivos en curso.

## Prueba dentro del juego

Se abrió **FM26 26.3.2** después de generar el XML y se cargó la partida de Liverpool del 14/09/2028.

- Se abrió la ficha de **Erling Haaland** y se observó el mismo retrato presente en `face_29179241.png`.
- Se activó temporalmente Mostrar ID, sin confirmar preferencias: la ficha mostró **29179241**, coincidente con el archivo y con el destino `graphics/pictures/person/29179241/portrait` del XML. Después se desactivó y se cerraron preferencias; quedó en su estado inicial.
- La imagen también se mostró como miniatura en la búsqueda del juego. No fue necesario borrar la caché real para esta observación.
- La ficha de Bart Verbruggen mostró el ID 37076355. El pack no tiene `face_37076355.png`; su retrato visible no se usó como evidencia de funcionamiento de este pack.
- El juego quedó abierto en la ficha de Haaland. El agente no pulsó Continuar ni ordenó guardar la partida.

**Conclusión acotada:** se comprobó una coincidencia de ID, archivo y retrato visible en una ficha de FM26. No se hizo una prueba A/B retirando y reponiendo el pack, ni se revisaron visualmente las 35.170 personas. Los otros tipos de gráficos y las funciones del sistema indicadas como pendientes arriba siguen sin validación real.
