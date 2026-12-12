# Componentes externos

La consulta opcional de colores utiliza los datos públicos de [ESPN](https://www.espn.com/) y [TheSportsDB](https://www.thesportsdb.com/documentation). La app indica la fuente del resultado y conserva una caché local; no descarga escudos ni camisetas. Estas consultas sólo usan el nombre del club y su cobertura puede ser incompleta.

FM Hub incorpora o utiliza los siguientes proyectos. Las versiones se fijan en `scripts/requirements-lock-windows.txt` y `package-lock.json`.

| Proyecto | Uso | Licencia |
| --- | --- | --- |
| [fmsave](https://github.com/rhiever/fmsave) | Lectura local de FM26 | MIT |
| [OR-Tools](https://github.com/google/or-tools) | Restricciones de rotación y presupuesto | Apache-2.0 |
| [Tabulator](https://github.com/olifolkerd/tabulator) | Tablas, filtros y columnas | MIT |
| [Apache ECharts](https://github.com/apache/echarts) | Gráficos interactivos | Apache-2.0 |
| [Fluent System Icons](https://github.com/microsoft/fluentui-system-icons) | 53 iconos vectoriales locales compartidos entre WPF y web | MIT |
| [Pyinstrument](https://github.com/joerick/pyinstrument) | Perfiles de CPU para desarrollo, excluido del instalador | BSD-3-Clause |
| [Playwright](https://github.com/microsoft/playwright) | Pruebas de navegador en desarrollo | Apache-2.0 |

Las licencias y NOTICE de las bibliotecas web distribuidas están en `web/vendor/`. `manifest.json` registra su versión y SHA-256; `npm run vendor` los reproduce desde las dependencias fijadas. PyInstaller recopila los recursos de las dependencias Python. El optimizador de alineaciones se implementó en Touchline; no se copiaron coeficientes de otros optimizadores ni se presentan como fórmulas oficiales de FM.


Fluent Icons usa `@fluentui/svg-icons` **1.1.347**, revisión upstream
`4e8620a7c6ba5fba3f3f3f6908dd06b3a9332be6`. `npm run vendor:icons` genera
el sprite web y las geometrías WPF desde la misma selección. La procedencia y
los SHA-256 están en `web/fluent/manifest.json`, los SVG originales en
`web/fluent/icons/` y la licencia en `web/fluent/LICENSE.txt` y
`desktop/docs/Legal/FLUENT-ICONS-LICENSE.txt`. Los textos accesibles siguen en los
controles; los iconos son decorativos. La versión npm queda fijada por el lockfile.

Pyinstrument **5.1.4** se instala sólo con `scripts/requirements-dev-windows.txt`.
El script de medición usa datos sintéticos y funciona sin ese paquete cuando
no se pide `--profile`. No se copia código del profiler dentro de FM Hub.

La versión 1.5.0 incorpora estas dos herramientas por su aplicación concreta.
No agrega WPF UI ni cambia el instalador a Velopack: la interfaz y las
actualizaciones conservan su arquitectura. Tampoco sustituye JSON por orjson:
la medición identifica mayor costo en la planificación de partidos y el solver,
y poco tiempo en JSON para el escenario ensayado. PerfView queda como opción
de diagnóstico futuro, sin dependencia ni requisito nuevo para ejecutar la app.


## Scouting y retratos en 1.7.0

Los [commits de referencia](upstream-1.7.0.json) fijan la procedencia revisada.

| Proyecto | Aporte a FMHub |
|---|---|
| [FMSuperScout](https://github.com/mavarobli/FMSuperScout) (MIT) | Seis archivos del núcleo lector adaptados en `scanner/core`, con lanzador propio de una captura y directorio aislado. |
| [fm-scoutreporter](https://github.com/SebastianFoder/fm-scoutreporter) (MIT) | Referencia de perfiles y pesos de empleados. Sus avisos atribuyen los pesos originales a [fm-scoring](https://github.com/jamiebolden/fm-scoring) (MIT). |
| [fm-open-scout](https://github.com/YanivGabay/fm-open-scout) (MIT) | Referencia funcional para buscar perfiles similares. FMHub implementa RMS sobre atributos visibles; no incorpora su parser, MCP ni CA/PA. |
| [FM-Face-Processor](https://github.com/kumajia/FM-Face-Processor) (MIT) | Referencia del flujo foto → encuadre/transparencia → ID confirmado → XML. Worker e interfaz propios, sin su servicio remove.bg. |
| [FM Graphics Manager](https://github.com/rightmateapp/FM-Graphics-Manager) | Referencia funcional para resolver conflictos entre packs. No se redistribuye su aplicación ni se copió código fuente. |
| [YuNet / OpenCV Zoo](https://github.com/opencv/opencv_zoo/tree/main/models/face_detection_yunet) | Detector de rostro local. |
| [U-2-Net](https://github.com/xuebinqin/U-2-Net) / [rembg](https://github.com/danielgatis/rembg) | Modelo U2NetP para transparencia local. Preprocesamiento e inferencia propios de FMHub. |

Las licencias están en `desktop/docs/Legal/` y en el directorio `Legal` del MSI.
El [manifiesto de modelos](../fm_app/data/models/manifest.json) incluye hashes,
tamaños y procedencia; las pruebas comprueban su integridad. No se distribuyen
partidas, fotografías personales ni bases de datos extraídas del juego.
