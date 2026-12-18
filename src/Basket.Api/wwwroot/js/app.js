import { api, mockMode } from './api.js';
import { messages as m } from './messages.bg.js';
import { el, date, errorView } from './ui.js';

const views = new Map([
  ['basket', () => import('./views/basket.js')],
  ['product', () => import('./views/product.js')],
  ['lists', () => import('./views/lists.js')],
  ['admin', () => import('./views/admin.js')],
]);
const root = document.getElementById('view');
const nav = document.getElementById('navigation');
document.getElementById('site-title').textContent = m.title;
document.getElementById('site-footer').textContent = m.footer;
nav.setAttribute('aria-label', m.navigation);
for (const link of nav.querySelectorAll('[data-view]')) link.textContent = m.views[link.dataset.view];

const demo = document.getElementById('mock-banner');
demo.textContent = m.mockMode;
demo.hidden = !mockMode;

let allowedAdmin = false;
let active;
let generation = 0;

async function show() {
  const id = ++generation;
  active?.abort();
  active = new AbortController();
  const signal = active.signal;
  const name = location.hash.slice(1) || 'basket';
  if (!views.has(name) || (name === 'admin' && !allowedAdmin)) {
    history.replaceState(null, '', '#basket');
    return show();
  }
  for (const link of nav.querySelectorAll('[data-view]')) {
    if (link.dataset.view === name) link.setAttribute('aria-current', 'page');
    else link.removeAttribute('aria-current');
  }
  // Нова DOM секция за всеки изглед – старите асинхронни заявки
  // не могат да презаписват новия изглед.
  const current = el('div', null, 'stack');
  root.replaceChildren(el('h2', m.views[name]), current);
  current.append(el('p', m.loading));
  try {
    const module = await views.get(name)();
    if (id !== generation) return;
    await module.render(current, { signal });
  } catch (error) {
    if (id === generation) errorView(current, error);
  }
}

async function refreshHeader() {
  const banner = document.getElementById('stale-banner');
  try {
    const status = await api('/api/status');
    const parts = [];
    if (!status.pricesDate) parts.push(m.noPrices);
    else if (status.isStale) parts.push(m.stalePrices(date(status.pricesDate)));
    if (status.staleChains > 0) parts.push(m.staleChains(status.staleChains));
    banner.textContent = parts.join(' ');
    banner.hidden = parts.length === 0;
  } catch (error) {
    banner.textContent = error.message;
    banner.hidden = false;
  }
}

async function start() {
  // Няма /api/auth/me в договора. За основата проверяваме защитения
  // Admin endpoint; клиентският изглед не замества сървърната авторизация.
  try {
    await api('/api/admin/imports');
    allowedAdmin = true;
  } catch { allowedAdmin = false; }
  nav.querySelector('[data-view="admin"]').hidden = !allowedAdmin;
  window.addEventListener('hashchange', show);
  void show();
}
void refreshHeader();
void start();

// Съществуващият service worker се запазва; при mock не го регистрираме.
if (!mockMode && 'serviceWorker' in navigator) {
  navigator.serviceWorker.register('service-worker.js').catch(() => {});
}
