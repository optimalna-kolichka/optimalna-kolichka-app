import { api, mockMode } from './api.js';
import { messages as m } from './messages.bg.js';
import { el, date, errorView } from './ui.js';
import { mountAuth, viewAccess } from './auth.js';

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

let session = null;
let active;
let generation = 0;

async function show() {
  const id = ++generation;
  active?.abort();
  active = new AbortController();
  const signal = active.signal;
  const name = location.hash.slice(1) || (session?.isAuthenticated ? 'basket' : 'product');
  if (!views.has(name)) {
    history.replaceState(null, '', '#product');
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
  const access = viewAccess(name, session);
  if (access !== 'allowed') {
    current.append(el('p', access === 'unknown' ? m.auth.cannotCheck :
      access === 'forbidden' ? m.auth.adminOnly : m.auth.required, 'notice'));
    if (access === 'login') {
      const login = el('button', m.auth.login);
      login.type = 'button';
      login.addEventListener('click', auth.openLogin);
      current.append(login);
    }
    return;
  }
  current.append(el('p', m.loading));
  try {
    const module = await views.get(name)();
    if (id !== generation) return;
    await module.render(current, { signal, session });
  } catch (error) {
    if (id === generation) errorView(current, error);
  }
}

let refreshingHeader = false;
async function refreshHeader() {
  if (refreshingHeader) return;
  refreshingHeader = true;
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
  } finally { refreshingHeader = false; }
}

const auth = mountAuth(document.getElementById('auth'), current => {
  session = current;
  nav.querySelector('[data-view="admin"]').hidden = !current?.isAuthenticated || !current.isAdmin;
  void show();
});
window.addEventListener('hashchange', show);
window.addEventListener('basket:auth-required', auth.invalidate);
window.addEventListener('pageshow', event => { if (event.persisted) auth.invalidate(); });

async function start() {
  // Гостът може да търси продукти дори при недостъпна сесия.
  void show();
  await auth.refresh();
  await refreshHeader();
}
void start();
// След внос или връщане към прозореца банерът се опреснява без презареждане.
if (!mockMode) {
  setInterval(() => { if (!document.hidden) void refreshHeader(); }, 60000);
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden) void refreshHeader();
  });
}

// Съществуващият service worker се запазва; при mock не го регистрираме.
if (!mockMode && 'serviceWorker' in navigator) {
  navigator.serviceWorker.register('service-worker.js').catch(() => {});
}
