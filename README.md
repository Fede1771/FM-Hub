<p align="center"><img src="web/fmhub.png" alt="Icono de FM Hub" width="96"></p>

# FM Hub

**Analizá tu club y prepará sus gráficos desde una sola app.**  
FM Hub reúne **Analizador FM** y **Config FM** en una ventana nativa para Windows x64, con procesamiento local y un único instalador.

[![Descargar para Windows x64](https://img.shields.io/badge/Windows_x64-Descargar_MSI-2ea44f?style=for-the-badge&logo=windows&logoColor=white)](https://github.com/Fede1771/FM-Hub/releases/latest)

[Descargar último release](https://github.com/Fede1771/FM-Hub/releases/latest)
· [Novedades de 1.7.1](docs/releases/1.7.1.md)
· [Novedades de 1.7.0](docs/releases/1.7.0.md)
· [Reportar un problema](https://github.com/Fede1771/FM-Hub/issues)

## Dos herramientas, una ventana

| Sección | Qué podés hacer |
| --- | --- |
| **Analizador FM** | Importar tu partida `.fm`, analizar plantel y táctica, preparar partidos, comparar jugadores/empleados y leer FM26/FM27 en vivo. |
| **Config FM** | Abrir packs de caras, escudos o camisetas, validar e editar IDs, generar `config.xml`, preparar retratos y combinar packs. |

Cambiá de sección desde la barra superior o con **Ctrl+1 / Ctrl+2**. Cada sección conserva su estado al cambiar. **Config FM funciona sin partida cargada**; el motor del Analizador se inicia recién al entrar a su sección.

## Instalar y empezar

1. Descargá **`FMHub-Setup.msi`** desde el [último release](https://github.com/Fede1771/FM-Hub/releases/latest).
2. Cerrá FM Hub si está abierto y ejecutá el instalador.
3. Abrí **FM Hub** desde el Escritorio o el Menú Inicio.
4. Elegí **Analizador FM** para cargar una partida `.fm`, o **Config FM** para abrir una carpeta de gráficos.

El instalador para **Windows x64** incluye Python, .NET, el lector en vivo y los modelos locales de imagen. También incluye el instalador oficial de Microsoft Edge WebView2 (solo usa Internet si falta en tu PC). La actualización conserva tus datos en `%LOCALAPPDATA%\Touchline\data`.

## Analizador FM

- **Club, táctica y partido:** agenda, disponibilidad, descansos, puestos, roles, instrucciones con/sin posesión, cobertura por zonas, comparación de diez formaciones y propuestas de once.
- **Plantel y rendimiento:** plantilla, inferiores, cedidos, vencimientos de contrato, resultados, xG, informes e historial de atributos entre guardados.
- **Ojeo y similares:** comparación contra un jugador del plantel en **Similar a** por **Nivel de atributos** o **Perfil relativo / estilo** (atributos visibles, separa arqueros y campo, mínimo 80 % comparable), con filtros y vistas guardadas.
- **Cuerpo técnico:** evaluación para **17 funciones** desde **CSV importado** (hasta 500 empleados) o **Captura del juego abierto**, pesos personalizables (0–10, mínimo 80 % del peso conocido) y propuesta de hasta 8 funciones sin repetir empleados y con presupuesto opcional.
- **Lectura en vivo (FM26 / FM27):** captura en memoria de solo lectura (sin modificar el juego ni instalar mods) para base masculina, femenina o ambas, con filtros guardados, cancelación y tope de 3 minutos. Se mantiene separada de la partida `.fm` importada (retiene hasta 50.000 jugadores y 50.000 empleados, mostrando hasta 100 jugadores o 500 empleados por consulta).
- **Planificación rápida:** caché en memoria (hasta 32 resultados / 4 MiB, descarte LRU) y opción de **reintentar con hasta 30 s** si se agota el tiempo inicial (6 s en partidos, 5 s en incorporaciones).

**Límites y alcance:** la lectura `.fm` se hace sobre copias sin modificar el guardado original. El encaje (0–100) y las similitudes son índices propios orientativos (no usan CA/PA, personalidad ni el motor oficial), la cobertura táctica es estática y no se exportan tácticas `.fmf`.

## Config FM

Flujo principal: **elegir carpeta → revisar imágenes e IDs → generar `config.xml`**.

- **Edición y validación:** reglas para caras, escudos y camisetas, búsqueda y validación global, paginación de 250 imágenes, caché de miniaturas limitada a **32 MiB**, guardado atómico y respaldo automático del `config.xml` previo sin tocar las imágenes originales.
- **Preparar retrato (individual):** procesa localmente fotos de hasta 30 MiB y 24 MP (PNG, JPG, WEBP) a PNG de 512 × 512, con detección de rostro (YuNet) o encuadre manual y eliminación de fondo local (U2NetP). Si elegís un `.webp`, lo convierte automáticamente a `.png` en la misma carpeta y elimina el `.webp` original; al guardar exporta únicamente `face_ID.png` en la ubicación elegida (sin crear subcarpeta ni `config.xml`).
- **Preparar retratos en lote:** procesa hasta 100 fotos juntas con detección opcional, encuadre centrado alternativo y quita de fondo local, exportando una carpeta nueva con cada `face_ID.png` y su `config.xml`.
- **Combinar dos packs:** compara packs A y B (incluidos XML anidados), permite resolver conflictos por fila con vista previa y exporta una carpeta nueva conservando ambos packs intactos.
- **Atajos:** **Ctrl+O** (elegir carpeta), **Ctrl+F** (buscar), **F2** (editar ID), **Ctrl+S** (generar `config.xml`).

**Compatibilidad:** los IDs numéricos no se contrastan contra la base de FM. Conserva las reglas históricas para FM26 (caras normales sin iconfaces; ver [documentación original de Config FM](desktop/README-CONFIG-ORIGINAL.md)).

## Datos, privacidad y respaldo

| Tema | Comportamiento |
| --- | --- |
| Partidas, planteles y packs | Se procesan localmente en tu PC; no se envían a servicios externos. |
| Colores del club | Consulta opcional del nombre público del club en ESPN y TheSportsDB (desactivable). |
| Datos instalados | `%LOCALAPPDATA%\Touchline\data` (conservado por compatibilidad entre versiones). |
| Datos en desarrollo | `data/` del proyecto (`TOUCHLINE_DATA_DIR` permite aislarlo). |
| XML e imágenes | Config FM respalda el `config.xml` anterior y conserva las imágenes originales. |

## Desarrollo y verificación

Requiere **Python 3.12+**, **Node.js** y **.NET 10 SDK** en Windows:

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r scripts/requirements-lock-windows.txt
npm ci --ignore-scripts
npm run vendor
npm run vendor:icons
dotnet run --project desktop/src/FmGraphicsStudio.csproj
```

Pruebas y empaquetado (MSI generado en `dist/FMHub-Setup.msi`):

```powershell
.\.venv\Scripts\python.exe -B -m unittest discover -s tests -p "test_*.py"
npm run test:frontend
npm run test:ui
npm run design:check
.\review-quality.ps1
node tests/browser.test.mjs
.\.venv\Scripts\python.exe -B tools/build_installer.py --version 1.7.1
.\.venv\Scripts\python.exe -B tools/smoke_packaged.py dist/FMHub/analyzer/TouchlineBackend.exe
.\.venv\Scripts\python.exe -B tools/smoke_graphics.py --backend dist/FMHub/analyzer/TouchlineBackend.exe --output build/graphics-packaged-test
.\tools\verify_suite.ps1
.\desktop\build.ps1 -RunTests -RunPerformanceTests -OutputDirectory build/portable-1.7.1
```

## Documentación y referencias

- **Releases:** [1.7.1](docs/releases/1.7.1.md) · [1.7.0](docs/releases/1.7.0.md) · [Analizador 1.3.0](docs/releases/1.3.0.md)
- **Arquitectura y juego:** [arquitectura](docs/arquitectura.md) · [suite integrada](docs/suite-integrada.md) · [táctica y zonas](docs/tactica-actual-y-zonas.md) · [FM27](docs/fm27.md)
- **Rendimiento y validación:** [validación 1.7.0](docs/validation-1.7.0.md) · [caché 1.6.0](docs/performance-1.6.0.md) · [caché 1.5.0](docs/performance-1.5.0.md) · [CI](.github/workflows/ci.yml)
- **Terceros y licencias:** [procedencia 1.7.0](docs/upstream-1.7.0.json) · [avisos de terceros](docs/third-party.md) · `desktop/docs/Legal/`
