// Само при изрично ?mock=1; никога не изпраща заявки към реалния API.
import { mockLists } from './mock-lists.js';
const routes = [
  ['GET', /^\/api\/status$/, 'status.json'],
  ['GET', /^\/api\/settings\/defaults$/, 'defaults.json'],
  ['GET', /^\/api\/geocode$/, 'geocode.json'],
  ['GET', /^\/api\/stores$/, 'stores.json'],
  ['GET', /^\/api\/products$/, 'products.json'],
  ['GET', /^\/api\/chain-products\/\d+\/history$/, 'history.json'],
  ['POST', /^\/api\/basket\/optimize$/, 'basket-optimize.json'],
  ['GET', /^\/api\/lists$/, 'lists.json'],
  ['POST', /^\/api\/lists$/, 'list.json'],
  ['GET', /^\/api\/lists\/\d+$/, 'list.json'],
  ['PUT', /^\/api\/lists\/\d+$/, 'list.json'],
  ['DELETE', /^\/api\/lists\/\d+$/, 'no-content.json', 204],
  ['POST', /^\/api\/lists\/\d+\/members$/, 'members.json'],
  ['DELETE', /^\/api\/lists\/\d+\/members\/[^/]+$/, 'members.json'],
  ['GET', /^\/api\/auth\/me$/, 'auth-guest.json'],
  ['POST', /^\/api\/auth\/(register|login|logout)$/, 'no-content.json', 204],
  ['GET', /^\/api\/admin\/imports$/, 'admin-imports.json'],
  ['GET', /^\/api\/admin\/match-reviews$/, 'admin-match-reviews.json'],
  ['POST', /^\/api\/admin\/match-reviews\/\d+$/, 'admin-review-decision.json'],
  ['GET', /^\/api\/admin\/stores$/, 'admin-stores.json'],
  ['PUT', /^\/api\/admin\/settings\/fuel-price$/, 'admin-fuel-price.json'],
  ['POST', /^\/api\/admin\/imports\/\d{4}-\d{2}-\d{2}\/retry$/, 'admin-import-retry.json'],
];

export function mockRoute(method, url) {
  // Специални сценарии, достъпни само в mock режим.
  if (method === 'PUT' && /^\/api\/lists\/\d+$/.test(url.pathname)
      && url.searchParams.get('scenario') === 'conflict') return ['list-conflict.json', 409];
  if (method === 'POST' && url.pathname === '/api/basket/optimize'
      && url.searchParams.get('scenario') === 'unavailable') return ['basket-unavailable.json', 422];
  if (method === 'POST' && url.pathname === '/api/basket/optimize') {
    if (url.searchParams.get('scenario') === 'stores') return ['basket-store-limit.json', 422];
    if (url.searchParams.get('scenario') === 'tour') return ['basket-tour-limit.json', 422];
  }
  const route = routes.find(([m, pattern]) => m === method && pattern.test(url.pathname));
  return route ? [route[2], route[3] ?? 200] : null;
}

const guest = () => ({ isAuthenticated: false, userId: null, userName: null, isAdmin: false });
let session = guest();
const demoUsers = new Map(['demo', 'demo2', 'admin'].map(userName => [userName,
  { userId: `mock-${userName}`, userName, isAdmin: userName === 'admin' }]));
const json = (data, status = 200) => new Response(JSON.stringify(data), {
  status, headers: { 'Content-Type': 'application/json' },
});
const error = (status, errorCode) => json({ errorCode }, status);
const noContent = () => new Response(null, { status: 204 });

// Демо идентичност, само в паметта на текущата страница. Не пазим пароли.
function mockAuth(method, url, body) {
  if (method === 'GET' && url.pathname === '/api/auth/me') return json(session);
  if (method !== 'POST') return null;
  if (url.pathname === '/api/auth/logout') { session = guest(); return noContent(); }
  let input;
  try { input = typeof body === 'string' ? JSON.parse(body) : body; }
  catch { return error(400, 'INVALID_REGISTRATION'); }
  const name = typeof input?.userName === 'string' ? input.userName.trim() : '';
  const password = input?.password;
  if (url.pathname === '/api/auth/login') {
    const user = demoUsers.get(name.toLowerCase());
    if (!user || password !== 'Demo123!') return error(401, 'INVALID_CREDENTIALS');
    session = { ...user, isAuthenticated: true };
    return noContent();
  }
  if (url.pathname === '/api/auth/register') {
    if (!name || !input?.email || typeof password !== 'string' || !password) return error(400, 'INVALID_REGISTRATION');
    if (!/^\S+@\S+\.\S+$/.test(input.email)) return error(400, 'INVALID_EMAIL');
    if (demoUsers.has(name.toLowerCase())) return error(400, 'USER_ALREADY_EXISTS');
    if (password.length < 6 || !/[A-Z]/.test(password) || !/[a-z]/.test(password) ||
        !/[0-9]/.test(password) || !/[^a-zA-Z0-9]/.test(password)) return error(400, 'WEAK_PASSWORD');
    const user = { userId: `mock-${name.toLowerCase()}`, userName: name, isAdmin: false };
    demoUsers.set(name.toLowerCase(), user);
    session = { ...user, isAuthenticated: true };
    return noContent();
  }
  return null;
}

export async function mockFetch(method, url, signal, body) {
  if (signal?.aborted) throw new DOMException('Aborted', 'AbortError');
  if (url.pathname.startsWith('/api/auth/')) {
    const result = mockAuth(method, url, body);
    if (result) return result;
  }
  const admin = url.pathname.startsWith('/api/admin/');
  const protectedRoute = admin || /^\/api\/lists(?:\/|$)/.test(url.pathname) ||
    url.pathname === '/api/basket/optimize';
  if (protectedRoute && !session.isAuthenticated) return error(401, 'AUTH_REQUIRED');
  if (admin && !session.isAdmin) return error(403, 'FORBIDDEN');
  if (/^\/api\/lists(?:\/|$)/.test(url.pathname)) return mockLists(method, url, body, { ...session }, demoUsers, signal);
  const match = mockRoute(method, url);
  if (!match) return new Response(JSON.stringify({ errorCode: 'MOCK_UNAVAILABLE' }), { status: 501 });
  let [file, status] = match;
  if (method === 'POST' && url.pathname === '/api/basket/optimize' && status === 200) {
    try { if (JSON.parse(body)?.mode === 'Walk') file = 'basket-walk.json'; }
    catch { /* тестовата fixture остава стандартната */ }
  }
  const response = await fetch(new URL(`../mock/${file}`, import.meta.url), { signal, cache: 'no-store' });
  if (!response.ok) return new Response(JSON.stringify({ errorCode: 'MOCK_UNAVAILABLE' }), { status: 501 });
  if (status === 204) return new Response(null, { status });
  return new Response(await response.text(), { status, headers: { 'Content-Type': 'application/json' } });
}
