// Само при изрично ?mock=1; никога не изпраща заявки към реалния API.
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
  const route = routes.find(([m, pattern]) => m === method && pattern.test(url.pathname));
  return route ? [route[2], route[3] ?? 200] : null;
}

export async function mockFetch(method, url, signal) {
  const match = mockRoute(method, url);
  if (!match) return new Response(JSON.stringify({ errorCode: 'MOCK_UNAVAILABLE' }), { status: 501 });
  const [file, status] = match;
  const response = await fetch(new URL(`../mock/${file}`, import.meta.url), { signal, cache: 'no-store' });
  if (!response.ok) return new Response(JSON.stringify({ errorCode: 'MOCK_UNAVAILABLE' }), { status: 501 });
  if (status === 204) return new Response(null, { status });
  return new Response(await response.text(), { status, headers: { 'Content-Type': 'application/json' } });
}
