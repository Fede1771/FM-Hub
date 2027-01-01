# FM Hub · web

## Revisión de interfaz

Leé PRODUCT.md y DESIGN.md antes de proponer cambios. Usá Impeccable como guía de diseño y Unslop Anything para registrar hallazgos reproducibles en .unslop-anything/visits/ y actualizar chart.md. Evitá duplicar hooks de edición. Ejecutá `./review-quality.ps1` desde esta raíz con PowerShell. Resumen y planificación a 1440 y 420 px. Probá cambios de color del club y teclado. Para toda la interfaz ejecutá npm run test:ui. Conservá las instrucciones independientes de desktop/.

Desde la raíz, instalá las dependencias con `npm ci` y el navegador con `npx playwright install chromium`. El comando `npm run review:quality` combina escenas y detector. Un fallo de ejecución detiene la revisión. Las observaciones estéticas se informan para inspección. En CI usá `npm run design:check` si querés que los hallazgos también bloqueen (salida 2). La sonda se carga desde la dependencia local. UNSLOP_DOM_PROBE permite indicar otra ruta de confianza explícitamente. Revisá los JSON y PNG, incluidos contrastes no medidos y objetivos pequeños. 44 px en móvil y 24 px en escritorio son criterios internos.

Skills complementarias instaladas en `.agents/skills/` **solo para `web/` (no para `desktop/`)**: `fixing-motion-performance` (rendimiento de animaciones y transiciones en WebView2), `emil-design-eng` (microinteracciones) y `web-design-guidelines` (auditoría web). Mantené `DESIGN.md` como fuente de verdad.
