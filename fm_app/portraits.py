"""Local portrait worker. All generated artifacts stay beside the explicit job file."""
import json, math, re
from pathlib import Path
import numpy as np
from PIL import Image, ImageOps

MODELS = Path(__file__).parent / 'data/models'
Image.MAX_IMAGE_PIXELS = 24_000_000


def load_image(path):
    p = Path(path)
    if not p.is_file() or p.stat().st_size > 30 * 1024 * 1024:
        raise ValueError('Elegí una imagen local de hasta 30 MiB.')
    with Image.open(p) as original:
        if original.width * original.height > 24_000_000:
            raise ValueError('La imagen supera 24 megapíxeles.')
        return ImageOps.exif_transpose(original).convert('RGBA')


def convert_to_png(job, directory):
    """Convert a WEBP photo to PNG beside the original (without overwriting) and delete the WEBP.

    Falls back to the job directory when the original folder is not writable, keeping the WEBP.
    """
    source = Path(job['photo'])
    if source.suffix.lower() != '.webp':
        raise ValueError('Solo se convierten fotos WEBP.')
    image = load_image(source)
    for folder in (source.parent, Path(directory)):
        for n in range(1, 100):
            target = folder / (f'{source.stem}.png' if n == 1 else f'{source.stem} ({n}).png')
            try:
                handle = open(target, 'xb')
            except FileExistsError:
                continue
            except OSError:
                break
            try:
                with handle:
                    image.save(handle, 'PNG')
            except Exception:
                target.unlink(missing_ok=True)
                raise
            if not target.is_file() or target.stat().st_size <= 0:
                target.unlink(missing_ok=True)
                raise ValueError('No se pudo verificar la imagen PNG generada.')
            if folder == source.parent:
                try:
                    source.unlink()
                    return {
                        'png': str(target),
                        'deleted_source': True,
                        'message': f'La foto WEBP se convirtió a PNG ({target.name}) y se eliminó el archivo WEBP.',
                    }
                except OSError:
                    return {
                        'png': str(target),
                        'deleted_source': False,
                        'message': f'La foto WEBP se convirtió a PNG ({target.name}), pero no se pudo eliminar el archivo WEBP original.',
                    }
            return {
                'png': str(target),
                'deleted_source': False,
                'message': f'La foto WEBP se convirtió a PNG en una carpeta temporal ({target.name}); el WEBP original se conservó porque su carpeta no permite escritura.',
            }
    raise ValueError('No se pudo guardar la copia PNG de la foto.')


def _create_matting_session():
    import onnxruntime as ort
    ort.disable_telemetry_events()
    opts = ort.SessionOptions()
    opts.intra_op_num_threads = 2
    opts.inter_op_num_threads = 1
    return ort.InferenceSession(str(MODELS / 'u2netp.onnx'), sess_options=opts, providers=['CPUExecutionProvider'])


def _apply_matting(image, session):
    rgb = np.array(image.convert('RGB').resize((320, 320), Image.Resampling.LANCZOS), dtype=np.float32) / 255
    inp = ((rgb - np.array([.485, .456, .406], dtype=np.float32)) / np.array([.229, .224, .225], dtype=np.float32)).transpose(2, 0, 1)[None]
    mask = session.run(None, {session.get_inputs()[0].name: inp})[0][0, 0]
    lo, hi = float(mask.min()), float(mask.max())
    if hi - lo < 1e-6:
        raise ValueError('No se pudo separar el fondo de la imagen. Probá otra foto o conservá el fondo.')
    alpha = Image.fromarray(np.clip((mask - lo) / (hi - lo) * 255, 0, 255).astype(np.uint8)).resize(image.size, Image.Resampling.LANCZOS)
    # Preserve transparency already present in the input.
    alpha = Image.fromarray(np.minimum(np.asarray(alpha), np.asarray(image.getchannel('A'))))
    image.putalpha(alpha)


def _validate_framing(job):
    scale = float(job.get('zoom', 1))
    x = float(job.get('x', .5))
    y = float(job.get('y', .5))
    if not all(math.isfinite(v) for v in (scale, x, y)) or not 1 <= scale <= 3 or not 0 <= x <= 1 or not 0 <= y <= 1:
        raise ValueError('Encuadre inválido.')
    return scale, x, y


def _process_single(photo, target, *, detect, remove_background, scale, x, y, fallback_manual=False, session=None, detector=None):
    import cv2
    image = load_image(photo)
    image.thumbnail((2048, 2048))
    w, h = image.size
    centre = (w * x, h * y)
    side = min(w, h) / scale
    detected = False
    fallback = False
    if detect:
        if detector is None:
            detector = cv2.FaceDetectorYN.create(str(MODELS / 'face_detection_yunet_2023mar.onnx'), '', (w, h), score_threshold=.85)
        else:
            detector.setInputSize((w, h))
        _, faces = detector.detect(np.array(image.convert('RGB'))[:, :, ::-1])
        if faces is not None and len(faces) == 1:
            fx, fy, fw, fh = faces[0][:4]
            side = min(w, h, max(fw * 2.1, fh * 1.9) / scale)
            centre = (float(fx + fw / 2 + (x - .5) * w), float(fy + fh * .65 + (y - .5) * h))
            detected = True
        elif fallback_manual:
            fallback = True
        else:
            raise ValueError('Se necesita un único rostro reconocible. Desactivá detección automática para encuadrar manualmente.')
    if remove_background:
        if session is None:
            session = _create_matting_session()
        _apply_matting(image, session)
    left = max(0, min(w - side, centre[0] - side / 2))
    top = max(0, min(h - side, centre[1] - side / 2))
    image = image.crop((round(left), round(top), round(left + side), round(top + side))).resize((512, 512), Image.Resampling.LANCZOS)
    image.save(target)
    return detected, fallback


def _suggest_id_from_name(path):
    stem = Path(path).stem.strip()
    if re.fullmatch(r'[1-9]\d{0,11}', stem):
        return stem
    matches = re.findall(r'(?<!\d)[1-9]\d{3,11}(?!\d)', stem)
    return matches[0] if len(matches) == 1 else ''


def prepare(job, directory):
    scale, x, y = _validate_framing(job)
    target = Path(directory) / 'portrait.png'
    detected, _ = _process_single(
        job['photo'],
        target,
        detect=bool(job.get('detect', True)),
        remove_background=bool(job.get('remove_background', False)),
        scale=scale,
        x=x,
        y=y,
        fallback_manual=False,
    )
    return {
        'preview': str(target),
        'detected': detected,
        'size': 512,
        'message': 'Revisá el encuadre y confirmá el ID. La ampliación por interpolación no recupera detalle perdido.',
    }


def prepare_batch(job, directory):
    import os
    import threading
    from concurrent.futures import ThreadPoolExecutor
    import cv2
    photos = job.get('photos')
    if not isinstance(photos, list) or not 1 <= len(photos) <= 100 or any(not isinstance(p, str) or not p.strip() for p in photos):
        raise ValueError('Elegí entre 1 y 100 fotos locales para el lote.')
    scale, x, y = _validate_framing(job)
    detect = bool(job.get('detect', True))
    fallback_manual = bool(job.get('fallback_manual', True))
    remove_background = bool(job.get('remove_background', False))
    session = _create_matting_session() if remove_background else None
    thread_local = threading.local()
    model_path = str(MODELS / 'face_detection_yunet_2023mar.onnx')

    def get_detector():
        det = getattr(thread_local, 'detector', None)
        if det is None:
            det = cv2.FaceDetectorYN.create(model_path, '', (320, 320), score_threshold=.85)
            thread_local.detector = det
        return det

    def run_one(args):
        idx, photo = args
        target = Path(directory) / f'batch_{idx:04d}.png'
        suggested_id = _suggest_id_from_name(photo)
        try:
            detector = get_detector() if detect else None
            detected, fallback = _process_single(
                photo,
                target,
                detect=detect,
                remove_background=remove_background,
                scale=scale,
                x=x,
                y=y,
                fallback_manual=fallback_manual,
                session=session,
                detector=detector,
            )
            return True, {
                'source': photo,
                'preview': str(target),
                'detected': detected,
                'fallback': fallback,
                'suggested_id': suggested_id,
                'error': '',
            }
        except Exception as error:
            return False, {
                'source': photo,
                'preview': '',
                'detected': False,
                'fallback': False,
                'suggested_id': suggested_id,
                'error': str(error),
            }

    workers = min(4, max(1, os.cpu_count() or 2), len(photos))
    if workers > 1:
        with ThreadPoolExecutor(max_workers=workers) as pool:
            results = list(pool.map(run_one, enumerate(photos)))
    else:
        results = [run_one(item) for item in enumerate(photos)]
    items = [entry for _, entry in results]
    ok_count = sum(1 for ok, _ in results if ok)
    failed_count = len(results) - ok_count
    return {
        'items': items,
        'ok_count': ok_count,
        'failed_count': failed_count,
        'size': 512,
        'message': f'Lote procesado: {ok_count} listos, {failed_count} con error. Revisá las vistas previas y confirmá cada ID antes de exportar.',
    }


def main(path):
    path = Path(path).resolve()
    result = path.parent / 'result.json'
    try:
        job = json.loads(path.read_text(encoding='utf-8-sig'))
        action = job.get('action')
        if action == 'convert':
            value = convert_to_png(job, path.parent)
        elif action == 'batch':
            value = prepare_batch(job, path.parent)
        else:
            value = prepare(job, path.parent)
        result.write_text(json.dumps({'ok': True, **value}, ensure_ascii=False), encoding='utf-8')
        return 0
    except Exception as error:
        result.write_text(json.dumps({'ok': False, 'error': str(error)}, ensure_ascii=False), encoding='utf-8')
        return 1
