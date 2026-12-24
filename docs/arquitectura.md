# Arquitectura de Touchline

## Componentes

| Componente | Responsabilidad |
|---|---|
| `app_desktop.py` | Ventana/navegador, logs, instancia local y cierre coordinado |
| `fm_app/server.py` | HTTP local, autorización de origen y transporte JSON/archivos |
| `fm_app/contracts.py` | Validación de jugadores, estadísticas, solicitudes y preferencias; claves canónicas de caché |
| `fm_app/data_quality.py` | Cobertura contractual y procedencia de ojeo por carrera |
| `fm_app/planning.py` | Escenarios, observaciones y comparación de jugadores con criterios compartidos |
| `fm_app/dataset.py` | Dataset visible validado y metadatos de metodología |
| `fm_app/jobs.py` | Reserva de trabajos, copia, extracción, análisis, publicación y cancelación |
| `fm_app/storage.py` | JSON atómico, puntero de importación y retención acotada |
| `fm_app/watcher.py` | Detección estable, seguimiento por trabajo, confirmación de éxito y reintentos |
| `fm_app/tactics.py` | Catálogo único de puestos/fases/coordenadas, estilos e interpretación de pedidos |
| `fm_app/recommendations.py` | Puntuación, asignación global, constructor compartido, cobertura y desarrollo |
| `fm_app/fm26.py` | Catálogo de roles, localización e instrucciones |
| `fm_app/instruction_rules.py` | Compatibilidad de desdobles y correspondencia entre contexto actual y evidencia de instrucciones |
| `web/modulos/api.js` | HTTP con timeout/cancelación y control de respuestas anteriores |
| `web/modulos/session.js` | Preferencias, reconciliación de jugadores/grupos y filtros |
| `web/modulos/instruction-context.js` | Correspondencia de puesto, costado y ámbito en el editor individual |
| `web/modulos/views.js`, `web/modulos/tactics-view.js` | Presentación del club y de las propuestas tácticas |
| `web/modulos/planning.js`, `web/modulos/planning-view.js` | Flujos y presentación de escenarios, comparación y evolución |
| `web/estilos/style.css` | Importaciones ordenadas de estilos por componente; refinamientos en `planning.css` |
| `web/modulos/app.js` | Eventos, navegación y coordinación de actualizaciones |

## Invariantes

- Un puesto tiene identidad estable, posición y coordenadas propias en ambas fases. El orden del array conserva la identidad del jugador; nunca representa un ordenamiento independiente de la línea defensiva.
- La calidad individual es 80 % atributos del rol y 20 % atributos del estilo, llevados a 0–100 y multiplicados por `0,25 + 0,75 × familiaridad/20`.
- El puesto combina 80 % fase con posesión y 20 % fase defensiva. Titulares, suplentes y cedidos usan la misma evaluación del puesto. El once maximiza la suma global sin repetir jugadores.
- El banco reserva una alternativa de arquero cuando existe y luego prioriza cobertura de puestos y encaje. Esa cobertura es una heurística de planificación, no una predicción de rendimiento.
- Los avisos de calidad se calculan respecto de la media del once menos ocho puntos; las faltas de recambio y de familiaridad se informan por separado.
- Los candidatos cedidos se cuentan por identificador único. Una misma persona puede ser alternativa para varios puestos, pero no resolverlos a la vez. Las condiciones de regreso no se verifican.
- Las estadísticas desconocidas conservan `null`, mientras que cero representa un dato conocido. La extracción filtra por jugador y club de destino.
- La caché usa dataset, estilo, grupo, exclusiones ordenadas, pedido, ajustes ordenados y formación. La versión del motor invalida los bundles anteriores.
- La compatibilidad de los desdobles se valida sobre la combinación efectiva de estilo, pedido y ajustes. Un ajuste parcial no puede producir una pareja incompatible con el valor base del otro eje.
- Las restricciones observadas solo se aplican cuando coincide el puesto, costado y ámbito documentados, incluida la cantidad de jugadores del mismo puesto si la evidencia la especifica. Los contextos desconocidos conservan su estado no verificado.

## Ciclo de importación

`uploading/copying → reading → analyzing → done/error/cancelled`

La reserva es exclusiva. Cualquier fallo, incluso durante creación de carpetas o copia, finaliza el trabajo. La extracción se ejecuta en un proceso controlado con tiempo máximo. La publicación escribe primero el bundle y después cambia atómicamente el puntero; el informe anterior permanece activo ante errores.

El monitor identifica un archivo por ruta resuelta, tiempo de modificación en nanosegundos y tamaño. Confirma la firma únicamente cuando el trabajo termina en `done`. La firma restaurada procede de la copia importada, no del estado actual del archivo original.

El transporte captura el estado y libera su bloqueo antes de consultar el monitor. El monitor también libera su bloqueo antes de leer los trabajos o enviar una importación. El cierre interrumpe la espera del monitor y termina el proceso de extracción antes de esperar al ejecutor.

## Persistencia

La identidad de preferencias deriva del UID del club y el UID del manager. Las copias y autoguardados de esa combinación comparten preferencias. El identificador del dataset deriva del contenido de un guardado y separa resultados entre versiones.

Las preferencias se guardan en el servicio local y también en almacenamiento del navegador como respaldo. Se reconcilian los grupos y los identificadores de jugadores antes de reutilizarlas. Todos los resultados se descartan al cambiar dataset o parámetros. Las solicitudes anteriores se cancelan y sus respuestas no se publican.

Una pareja antigua de desdobles incompatible se conserva para permitir su corrección selectiva desde Propuestas, incluso sin un análisis calculado. Solo se persisten las modificaciones después de validar el resultado; no se restablecen otras instrucciones para resolver el conflicto. Los mapas por UID de la caché se normalizan al restaurarlos desde JSON, incluidos los mapas anidados en propuestas.

La retención se ejecuta después de un éxito y protege siempre la copia activa. Solo procesa nombres UUID válidos contenidos en la raíz de importaciones; ignora carpetas ajenas y enlaces simbólicos. Sus límites se configuran sin ejecutar una eliminación inmediata.

## Verificación

Las pruebas Python usan fixtures sintéticos y directorios temporales. Cubren coherencia de fases, ranking completo, puntuación de reemplazos, negaciones, estadísticas, conservación de datos ante fallos, caché, retención, concurrencia HTTP y confirmación del monitor. Las pruebas Node cubren persistencia, filtros, formato y rechazo de respuestas anteriores.

## Planificación y calidad de datos

`PlanningStore` guarda hasta 20 escenarios y 120 observaciones en un documento por carrera. Los accesos concurrentes se serializan bajo `AppState.lock`. Un archivo ilegible se conserva y se informa al usuario; no se sustituye silenciosamente por uno vacío. Las escrituras HTTP requieren el dataset y la carrera actuales, además de los controles de origen existentes.

Las observaciones se deduplican por hash del guardado y conservan atributos originales, familiaridad, fecha del juego, archivo de origen y versiones del motor y de la fórmula. El historial se muestra por fecha y permite elegir explícitamente los guardados comparados. Guardados distintos con la misma fecha advierten sobre posibles ramas de una carrera.

Los escenarios conservan instrucciones y once como configuración independiente: su carga no sustituye el plan por la táctica del nuevo guardado. Se reconcilian jugadores, roles y preferencias; un once incompleto no recibe una puntuación. La comparación usa el motor actual y descarta respuestas anteriores si cambian los parámetros o el dataset.

La cobertura contractual distingue fechas válidas, ausentes e inválidas por jugador. El ojeo con procedencia se almacena por carrera; la caché global antigua solo puede reutilizarse mediante una vinculación explícita en la interfaz, conservando su origen manual y fecha desconocida.


## Scouting y herramientas nativas en 1.7.0

`similarity.py` ordena el mercado ya filtrado por distancia RMS visible, con un
modo que conserva nivel y otro centrado por jugador. La referencia y el modo
son parámetros del mismo endpoint y se guardan en los presets existentes.

`ScoutTools` posee un único proceso lector, con salida UUID aislada, límite de
tres minutos y cierre/cancelación propios. Rechaza builds no verificados antes de
publicar un snapshot. La publicación es atómica bajo su propio lock y no toca
`AppState.dataset`. Los endpoints de empleados ejecutan el cálculo fuera del
lock del dataset y rechazan respuestas cuando cambia la carrera.

Los CSV validados se guardan por hash de carrera mediante escritura atómica.
La captura en memoria es efímera y nunca se vincula por coincidencia de nombres.
`staff.py` calcula cobertura ponderada y no puntúa con menos de 80 %; el modelo
conjunto prioriza cubrir funciones y luego el índice, sin repetir personas.

`GraphicsTools.cs` extiende Herramientas con ventanas del tema nativo. Retratos
ejecuta `--graphics-job` en un proceso acotado; no inicia el servidor HTTP.
`portraits.py` carga modelos locales solamente cuando se solicita esa función.
El guardado individual requiere un ID confirmado y exporta únicamente `face_ID.png`
(sin carpeta ni `config.xml`), mientras que el modo por lote exporta una carpeta nueva con los `face_ID.png` y `config.xml`;
las fotos WEBP se convierten antes a PNG en su carpeta y se elimina el `.webp` original.
`PackMerge` produce un plan con conflictos y firmas de XML/archivos; copia en un
directorio nuevo y solo publica el nombre final después de completar imágenes
y XML. Los packs de origen y las ediciones de la ventana principal se conservan.
