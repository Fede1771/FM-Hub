# Auditoría de animaciones, tablas y WPF · 27 de diciembre de 2026

## Alcance

- `emilkowalski` (`performance` + `interrupt`): `web/modulos/tactical-board.js` y `web/estilos/base.css`.
- `no-slop-ui`: `web/modulos/football-view.js` (mercado y rendimiento).
- `ui-ux-pro-max` (`wpf.csv`): `desktop/src/app.manifest`, `desktop/src/FmGraphicsStudio.csproj` y `desktop/src/MainWindow.xaml.cs`.

## Hallazgos y cambios aplicados

1. **Pizarra táctica (`web/modulos/tactical-board.js`):**
   - Antes se animaban `left` y `top` en cada frame (reflow continuo) y no se cancelaba un `requestAnimationFrame` previo al cambiar de fase rápidamente.
   - Ahora `animatePitchPhaseTransition` mide cada `.pitch` una sola vez (fase de lectura), aplica FLIP en GPU con `translate3d(...) translate(-50%, -50%)` sin tocar `left`/`top`, gestiona `will-change: transform`, cancela animaciones activas vía `cancelActivePhaseAnimation()` y limpia estilos al finalizar.
   - `capturePitchCoords` lee las coordenadas vivas en vuelo (`el._pitchAnimCoords`) para que una interrupción a mitad de recorrido retome desde la posición real en pantalla.
   - Se agregaron pruebas unitarias en `tests/frontend.test.mjs` para transformaciones GPU, limpieza al completar e interrupción en vuelo.

2. **Transiciones CSS (`web/estilos/base.css`):**
   - `.sidebar-toggle-btn` y `.shutdown-btn` usaban `0.15s` sin curva explícita; se unificaron a `var(--motion-fast) var(--ease-out)` (y `background-color`).

3. **Vistas operativas (`web/modulos/football-view.js`):**
   - En `marketView`, la sección **Vistas guardadas** se movió debajo de la grilla de resultados (`#market-grid`) y el gráfico, manteniendo `#market-preset-form` siempre visible para conservar los flujos existentes y tests Playwright.
   - En `performanceView`, se agregó `<caption>` con el conteo de jugadores a la tabla y `class="empty"` a la celda de estado vacío.

4. **WPF (`desktop/`):**
   - Se creó `desktop/src/app.manifest` declarando DPI awareness `PerMonitorV2` y se vinculó en `desktop/src/FmGraphicsStudio.csproj` (`<ApplicationManifest>`).
   - En `desktop/src/MainWindow.xaml.cs` (vista previa de `config.xml`), se reemplazaron los `SolidColorBrush` sin congelar por recursos del tema (`TableBrush`/`RuleTextBrush`) con respaldo `.Freeze()`.
   - Se respetó `{DynamicResource}` en `<Window>` de `desktop/src/MainWindow.xaml` porque `Themes/StudioTheme.xaml` se carga dentro de `<Window.Resources>`.
   - Reglas verificadas sin cambios necesarios: `DataGrid` con `EnableRowVirtualization="True"`, `EnableColumnVirtualization="True"` y `VirtualizingPanel.VirtualizationMode="Recycling"`; `AutomationProperties` en controles interactivos; `DispatcherUnhandledException` en `Program.cs`.

## Verificación

- `npm run test:frontend`
- `npm run test:ui`
- `.\review-quality.ps1`
- `dotnet build desktop\src\FmGraphicsStudio.csproj`
