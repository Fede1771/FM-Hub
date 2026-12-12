# FMHub 1.7.0 — procedencia

Los commits exactos de referencia están en docs/upstream-1.7.0.json del código fuente.
scanner/core adapta seis archivos del núcleo de FMSuperScout (MIT). FMHub agrega un
lanzador de una sola captura, directorio aislado y ciclo de vida propio; no incluye
el daemon de teclas ni instala plugins en Football Manager.

Los perfiles de empleados toman como referencia los pesos publicados por
SebastianFoder/fm-scoutreporter, que atribuye la tabla de origen a
jamiebolden/fm-scoring. Se adaptaron claves, etiquetas y controles de cobertura.
La selección conjunta usa el optimizador de FMHub y es una heurística orientativa.

fm-open-scout inspiró la búsqueda por perfil; FMHub implementa distancia RMS sobre
atributos visibles, sin reutilizar su parser ni sus puntuaciones CA/PA.
FM-Face-Processor inspiró el flujo de retratos; FMHub implementa su propio worker
sin servicios de imágenes externos. Usa YuNet (OpenCV Zoo) y U2NetP (U-2-Net/rembg).
Los hashes están en
fm_app/data/models/manifest.json. Se incluyen las licencias de esos proyectos.

FM Graphics Manager se usó como referencia funcional para combinar packs.
No se copió código ni se redistribuyó su aplicación.
