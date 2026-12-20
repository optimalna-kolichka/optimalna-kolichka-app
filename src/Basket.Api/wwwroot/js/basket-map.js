// Leaflet 1.9.4 (официалните SRI хешове от https://leafletjs.com/examples-v1/quick-start/).
import { originFrom, routePoints } from './basket-form.js';
import { messages as m } from './messages.bg.js';
import { el } from './ui.js';

let libraryPromise;
export function loadLeaflet() {
  if (libraryPromise) return libraryPromise;
  libraryPromise = new Promise((resolve, reject) => {
    const css = document.createElement('link'), script = document.createElement('script');
    css.rel = 'stylesheet'; css.href = 'https://unpkg.com/leaflet@1.9.4/dist/leaflet.css';
    css.integrity = 'sha256-p4NxAoJBhIIN+hmNHrzRCf9tD/miZyoHS5obTRR9BMY=';
    script.src = 'https://unpkg.com/leaflet@1.9.4/dist/leaflet.js';
    script.integrity = 'sha256-20nQCchB9co0qIjJZRGuk2/Z9VM+kNiyxNV1lvTlZBo=';
    css.crossOrigin = script.crossOrigin = 'anonymous';
    let remaining = 2, done = false;
    const finish = error => {
      if (done) return;
      done = true; clearTimeout(timer);
      if (error) { css.remove(); script.remove(); reject(error); }
      else resolve(window.L);
    };
    const loaded = () => { if (--remaining === 0) finish(window.L ? null : new Error('Leaflet')); };
    css.onload = script.onload = loaded;
    css.onerror = script.onerror = () => finish(new Error('Leaflet'));
    const timer = setTimeout(() => finish(new Error('Leaflet timeout')), 10000);
    document.head.append(css, script);
  }).catch(error => { libraryPromise = null; throw error; });
  return libraryPromise;
}

export function mountMap(container, status, { signal, onOrigin }) {
  const t = m.basket;
  let map, layers, disposed = false, tilesWarning = false;
  let state = { origin: null, candidates: [], stores: [] };
  const dispose = () => { disposed = true; map?.remove(); };
  signal?.addEventListener('abort', dispose, { once: true });
  function draw(fit = true) {
    if (!map || disposed) return;
    const L = window.L; layers.clearLayers();
    const points = [];
    function marker(point, label, subtitle, color, index = '') {
      const p = originFrom(point?.lat, point?.lon);
      if (!p) return;
      const coords = [p.lat, p.lon]; points.push(coords);
      const popup = el('div'); popup.append(el('strong', label), el('p', subtitle));
      // DivIcon: само локално създаден DOM, без HTML от сървъра.
      const icon = L.divIcon({ className: 'basket-map-icon', html: el('span', index, 'map-pin ' + color),
        iconSize: [30, 30], iconAnchor: [15, 15] });
      L.marker(coords, { icon, title: label, alt: label, keyboard: true }).bindPopup(popup).addTo(layers);
    }
    const selected = new Set(state.stores.map(s => s.id));
    if (state.origin) marker(state.origin, t.origin, t.startEnd, 'origin', '●');
    for (const s of state.candidates) if (!selected.has(s.id)) marker(s, s.chain, s.address, 'candidate', '·');
    for (const [i, s] of state.stores.entries()) marker(s, t.stop(i + 1, s.chain), s.address, 'selected', String(i + 1));
    const route = routePoints(state.origin, state.stores);
    if (route.length) L.polyline(route, { color: '#17613e', weight: 4, dashArray: '7 5' }).addTo(layers);
    if (fit && points.length === 1) map.setView(points[0], 14);
    else if (fit && points.length > 1) map.fitBounds(points, { padding: [25, 25], maxZoom: 15 });
  }
  status.textContent = t.loadingMap;
  const ready = loadLeaflet().then(L => {
    if (disposed || signal?.aborted) return;
    map = L.map(container).setView([42.6977, 23.3219], 12);
    const tiles = L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
    }).addTo(map);
    status.textContent = t.mapHelp;
    tiles.on('tileerror', () => {
      if (!tilesWarning && !disposed) { tilesWarning = true; status.textContent = t.tilesUnavailable; }
    });
    layers = L.layerGroup().addTo(map);
    map.on('click', event => onOrigin(event.latlng.lat, event.latlng.lng));
    draw();
  }).catch(() => { if (!disposed) { container.hidden = true; status.textContent = t.mapUnavailable; } });
  return {
    ready,
    update(next, fit = true) { state = { ...state, ...next }; draw(fit); },
  };
}
