# Inicio del Analizador · 26 de diciembre de 2026

La ventana WPF ahora conserva el aviso de inicio hasta que el contenido web reemplaza la plantilla de carga. La interfaz web consulta el estado de restauración antes de pedir la partida y muestra un mensaje de espera; al fallar ofrece reintentar.

Verificación con datos sintéticos y una copia aislada de los datos locales, sin abrir ni modificar el archivo `.fm` original:

- Playwright: 42 pruebas de interfaz aprobadas a 1440 y 420 px, incluida la restauración demorada.
- Compilación .NET 10: sin advertencias ni errores.
- Suite WPF: `suite-test-results.json` informó `passed: true`; el Analizador y Config FM conservaron su estado al alternar.
- El backend instalado completó la carga en navegador y WebView2 con el directorio aislado. No se reprodujo un bloqueo permanente; la captura inicial coincide con la plantilla que se veía durante la restauración.
- Tras actualizar los archivos instalados, una apertura con el directorio de datos habitual también reemplazó la plantilla y mostró el contenido. La comprobación cerró la aplicación al terminar.

La prueba no mide el tiempo de restauración de una instalación futura ni certifica la conexión a un juego en marcha.
