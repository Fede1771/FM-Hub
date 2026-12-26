# Inicio del Analizador · 26 de diciembre de 2026

## Hallazgo reproducible

`SuiteHost.cs` ocultaba el mensaje de carga en `NavigationCompleted`, aunque `web/index.html` todavía mostrara la plantilla `.skeleton`. La llamada inicial a `/api/status`, `/api/data` y `/api/preferences` espera la restauración del backend. En ese intervalo la ventana podía parecer detenida.

## Cambio y comprobación

El host espera a que desaparezca la plantilla; la página explica la restauración y muestra un error con reintento si falla. La prueba de arranque demora tres respuestas del estado inicial y comprueba la transición en 1440 y 420 px. Se aprobaron las 42 pruebas Playwright y la suite WPF con datos sintéticos. Los colores y la navegación existentes se conservaron.
