const pending = new Map();
const pendingCss = new Map();

/** Load a local static stylesheet once and cache its readiness promise. */
export function loadStylesheet(href) {
  if (pendingCss.has(href)) return pendingCss.get(href);
  const existing = document.querySelector(`link[rel="stylesheet"][href="${href}"]`);
  if (existing) return Promise.resolve();
  const promise = new Promise((resolve, reject) => {
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = href;
    link.onload = () => resolve();
    link.onerror = () => { pendingCss.delete(href); link.remove(); reject(new Error(`No se pudo cargar ${href}.`)); };
    document.head.append(link);
  });
  pendingCss.set(href, promise);
  return promise;
}

/** Load a local static script once and cache its readiness promise. */
export function loadScript(src) {
  if (pending.has(src)) return pending.get(src);
  const promise = new Promise((resolve, reject) => {
    const existing = document.querySelector(`script[src="${src}"]`);
    if (existing?.dataset.loaded === '1') {
      resolve();
      return;
    }
    const script = existing || document.createElement('script');
    const onLoad = () => {
      script.dataset.loaded = '1';
      cleanup();
      resolve();
    };
    const onError = () => {
      cleanup();
      pending.delete(src);
      script.remove();
      reject(new Error(`No se pudo cargar ${src}.`));
    };
    const cleanup = () => {
      script.removeEventListener('load', onLoad);
      script.removeEventListener('error', onError);
    };
    script.addEventListener('load', onLoad);
    script.addEventListener('error', onError);
    if (!existing) {
      script.src = src;
      script.async = true;
      document.head.append(script);
    }
  });
  pending.set(src, promise);
  return promise;
}
