<h1 align="center">FM Hub</h1>

<p align="center">
  Suite nativa para Windows x64 que reúne <strong>Analizador FM</strong> y <strong>Config FM</strong> con procesamiento local y un único instalador MSI.
</p>

<p align="center">
  <img src="web/recursos/fmhub.png" alt="Icono de FM Hub" width="96"/>
</p>

<p align="center">
  <img src="docs/capturas-finales/01-inicio-centro-del-club.png" alt="Pantalla principal de FM Hub" width="840"/>
</p>

<p align="center">
  <a href="https://github.com/Fede1771/FM-Hub/actions/workflows/ci.yml"><img src="https://github.com/Fede1771/FM-Hub/actions/workflows/ci.yml/badge.svg" alt="Verify and package FM Hub"></a>
  <a href="https://github.com/Fede1771/FM-Hub/releases/latest"><img src="https://img.shields.io/badge/versi%C3%B3n-1.8.9-blue" alt="Versión 1.8.9"></a>
  <img src="https://img.shields.io/badge/plataforma-Windows%20x64-0078D6" alt="Windows x64">
  <img src="https://img.shields.io/badge/stack-Python%20%2B%20.NET%2010%20%2B%20WebView2-2ea44f" alt="Python, .NET 10 y WebView2">
</p>

## Tabla de contenidos
---

- [Descripción y contexto](#descripción-y-contexto)
- [Guía de usuario](#guía-de-usuario)
- [Guía de instalación](#guía-de-instalación)
- [Cómo contribuir](#cómo-contribuir)
- [Autor/es](#autores)
- [Información adicional](#información-adicional)
- [Licencia](#licencia)

## Descripción y contexto
---

**FM Hub** integra en una sola ventana dos herramientas complementarias para Football Manager (FM26 / FM27) con ejecución 100 % local:

| Módulo | Qué permite hacer |
| --- | --- |
| **Analizador FM** | Importar partidas `.fm` o capturar en vivo (solo lectura en memoria), analizar plantilla, táctica, cobertura por zonas, partidos, ojeo por similitud, cuerpo técnico y escenarios. |
| **Config FM** | Gestionar packs de caras, escudos y camisetas, validar y editar IDs, generar `config.xml`, recortar retratos individuales o en lote (YuNet + U2NetP), combinar dos packs y comparar caras con una carpeta instalada. |

**Límites y alcance:** las partidas `.fm` se procesan sobre copias sin modificar el archivo original ni el juego en memoria. Los índices de encaje y similitud (0–100) son métricas propias orientativas y no exportan tácticas `.fmf`.

## Guía de usuario
---

1. Descargá **`FMHub-Setup.msi`** desde el [último release en GitHub](https://github.com/Fede1771/FM-Hub/releases/latest), cerrá FM Hub si estaba abierto y ejecutá el instalador.
2. Abrí **FM Hub** desde el Escritorio o el Menú Inicio y alterná entre **Analizador FM** y **Config FM** con **Ctrl+1 / Ctrl+2** (Config FM funciona sin partida cargada).
3. En **Analizador FM**, cargá un archivo `.fm` o iniciá una lectura en vivo (`scanner/`). Tus datos persisten entre actualizaciones en `%LOCALAPPDATA%\Touchline\data`.

Al abrir el Analizador, FM Hub indica si está restaurando la última partida. La vista se actualiza sola al terminar; si la carga falla o supera 90 segundos, muestra **Reintentar**.

### Funcionalidades y atajos clave

- **Ojeo y similares:** comparación por *Nivel de atributos* o *Perfil relativo / estilo* (mínimo 80 % comparable, separando arqueros y campo), vistas guardadas y exportación CSV.
- **Interfaz web (WebView2):** diálogos con `overscroll-behavior: contain` y sin blur a pantalla completa sobre gráficos/canchas, tokens de movimiento unificados (`--motion-fast/base` y `--ease-out`), `content-visibility: auto` en tarjetas de sobrepoblación y pausa automática de animaciones de la pizarra táctica cuando la pestaña pasa a segundo plano.
- **Cuerpo técnico:** evaluación para 17 funciones desde CSV (hasta 500 empleados) o captura en vivo con pesos personalizables (0–10).
- **Config FM:** caché de miniaturas limitada a `32 MiB`, respaldo automático de `config.xml`, conversión automática `.webp → .png` y atajos **Ctrl+O** (carpeta), **Ctrl+F** (buscar), **F2** (editar ID), **Ctrl+S** (guardar `config.xml`).
- **Comparar caras instaladas:** en Config FM → Herramientas → **Comparar caras instaladas…**, elegí el pack y la carpeta `faces` del juego. La comparación usa los IDs de nombres `ID.png` o `face_ID.png`, sin comparar las fotos visualmente. Podés guardar la lista de faltantes o preparar, en una carpeta nueva, solo las faltantes o todo el pack con nombres `face_ID.png` y su `config.xml`. Los PNG se copian sin cambios; los JPG/WEBP se intentan codificar como PNG sin cambiar el tamaño ni recortar. Los originales y la carpeta instalada no se modifican.

## Guía de instalación
---

### Requisitos previos (desarrollo y empaquetado)

- **Sistema operativo:** Windows 10/11 x64.
- **Herramientas:** Python `3.12+`, Node.js `22+`, `.NET 10 SDK` (y `.NET 8` si se valida el suite completo) y WiX Toolset `4.0.6` para generar el MSI.

### Arquitectura del proyecto

```text
FM Hub/
├── fm_app/               Backend Python (análisis, táctica, mercado, retratos, servidor local)
├── web/                  Interfaz web embebida en WebView2 (HTML, CSS, JS, Fluent icons, Tabulator, ECharts)
├── desktop/              Aplicación WPF .NET 10 y módulo Config FM (FmGraphicsStudio)
├── scanner/              Lector en vivo de solo lectura en C#
├── scripts/              Dependencias bloqueadas (requirements-lock-windows.txt) y lanzadores
├── tests/                Pruebas Python (unittest), frontend (node --test) y UI (Playwright)
├── tools/                Empaquetado PyInstaller + WiX MSI, smoke tests y verify_suite.ps1
├── .agents/skills/       Skills web locales (fixing-motion-performance, emil-design-eng, web-design-guidelines)
├── .impeccable/          Configuración del detector determinista UI
├── .unslop-anything/     Contexto de revisión visual y bitácora de visitas
├── AGENTS.md             Instrucciones para web/ y referencias a skills locales
└── review-quality.ps1    Revisión visual (desktop/mobile) + Impeccable sobre web/
```

### Instalación, pruebas y empaquetado

```powershell
# 1. Preparar entorno Python, Node y assets vendorizados
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r scripts/requirements-lock-windows.txt
npm ci --ignore-scripts
npm run vendor
npm run vendor:icons

# 2. Ejecutar Config FM en desarrollo
dotnet run --project desktop/src/FmGraphicsStudio.csproj
```

```powershell
# 3. Verificación completa
.\.venv\Scripts\python.exe -B -m unittest discover -s tests -p "test_*.py"
npm run test:frontend
npm run test:ui
npm run design:check
.\review-quality.ps1
node tests/browser.test.mjs

# 4. Compilar instalador MSI en dist/FMHub-Setup.msi
wix extension add WixToolset.UI.wixext/4.0.6
.\.venv\Scripts\python.exe -B tools/build_installer.py --version 1.8.9
.\tools\verify_suite.ps1
```

### Dependencias

| Recurso | Uso en el proyecto | Licencia / Referencia |
| --- | --- | --- |
| **Python 3.12 + PyInstaller** | Motor analítico, servidor HTTP local y empaquetado | PSF / GPL-2.0 |
| **.NET 10 + WebView2** | Host de escritorio WPF y módulo Config FM | MIT / Microsoft WebView2 |
| **Tabulator & ECharts** | Grillas filtrables y gráficos de rendimiento/mercado | MIT / Apache-2.0 |
| **Konva, Ola & gifenc** | Pizarra táctica interactiva, interpolación fluida y exportación GIF | MIT |
| **Fluent UI System Icons** | Iconografía SVG unificada en web y XAML | MIT |
| **YuNet / U2NetP (ONNX)** | Detección facial y recorte de fondo local en retratos | MIT / Apache-2.0 |
| **Playwright, Impeccable, unslop-anything** | Pruebas E2E, sonda DOM y auditoría determinista | Apache-2.0 / MIT |

## Cómo contribuir
---

1. Respetá las guías de [DESIGN.md](DESIGN.md), [PRODUCT.md](PRODUCT.md) y [AGENTS.md](AGENTS.md) (manteniendo independientes las instrucciones de `desktop/`).
2. Reportá errores en [GitHub Issues](https://github.com/Fede1771/FM-Hub/issues) usando datos sintéticos o anonimizados.
3. Antes de hacer pull request, asegurate de que pasen `unittest`, `npm run test:frontend`, `npm run test:ui` y `.\review-quality.ps1`.

## Autor/es
---

- **Federico Burgos** — [@Fede1771](https://github.com/Fede1771)

## Información adicional
---

- [Notas de 1.8.9](docs/releases/1.8.9.md) · [Notas de 1.8.8](docs/releases/1.8.8.md) · [Notas de 1.8.7](docs/releases/1.8.7.md) · [Arquitectura](docs/arquitectura.md) · [Documentación original Config FM](desktop/README-CONFIG-ORIGINAL.md)
- [Sistema de diseño (`DESIGN.md`)](DESIGN.md) · [Producto (`PRODUCT.md`)](PRODUCT.md)

## Licencia
---

Las dependencias externas, modelos ONNX e iconos incluidos conservan sus licencias originales documentadas en [docs/third-party.md](docs/third-party.md) y `desktop/docs/Legal/`.
