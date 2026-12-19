import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { mockRoute } from '../../src/Basket.Api/wwwroot/js/mock-api.js';

const base = 'http://localhost:8080';
globalThis.location = { origin: base, search: '?mock=1' };
globalThis.document = { cookie: '' };
const source = '../../src/Basket.Api/wwwroot/js/api.js';
const { api: demoApi } = await import(source);
const json = (body, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });

test('Всички маршрути от API.md имат JSON fixture', async () => {
  const cases = [
    ['GET','/api/status'], ['GET','/api/settings/defaults'],
    ['GET','/api/geocode?q=София'], ['GET','/api/stores?lat=42&lon=23&radiusKm=5'],
    ['GET','/api/products?q=мляко'], ['GET','/api/chain-products/501/history?storeId=101'],
    ['POST','/api/basket/optimize'], ['GET','/api/lists'], ['POST','/api/lists'],
    ['GET','/api/lists/1'], ['PUT','/api/lists/1'], ['DELETE','/api/lists/1'],
    ['POST','/api/lists/1/members'], ['DELETE','/api/lists/1/members/demo2'],
    ['GET','/api/auth/me'], ...['register','login','logout'].map(x => ['POST','/api/auth/'+x]),
    ['GET','/api/admin/imports'], ['GET','/api/admin/match-reviews?status=Pending'],
    ['POST','/api/admin/match-reviews/31'], ['GET','/api/admin/stores?geoStatus=2'],
    ['PUT','/api/admin/settings/fuel-price'], ['POST','/api/admin/imports/2026-12-16/retry'],
    ['PUT','/api/lists/1?scenario=conflict'], ['POST','/api/basket/optimize?scenario=unavailable'],
  ];
  for (const [method, path] of cases) {
    const route = mockRoute(method, new URL(path, base));
    assert.ok(route, path);
    const file = new URL('../../src/Basket.Api/wwwroot/mock/'+route[0], import.meta.url);
    JSON.parse(await readFile(file, 'utf8'));
  }
  assert.equal(mockRoute('GET', new URL('/api/nonexistent', base)), null);
});

test('Mock използва само локални JSON, връща 204 и запазва 409/422 ProblemDetails', async () => {
  globalThis.fetch = async path => {
    assert.equal(path.protocol, 'file:');
    assert.match(path.pathname, /\/wwwroot\/mock\//);
    return new Response(await readFile(path, 'utf8'));
  };
  assert.equal((await demoApi('/api/settings/defaults')).k, 2);
  assert.equal(await demoApi('/api/auth/login', { method: 'POST', body: { userName: 'demo', password: 'Demo123!' } }), null);
  await assert.rejects(demoApi('/api/lists/1?scenario=conflict', { method: 'PUT' }),
    error => error.status === 409 && error.body.current.version === 101);
  await assert.rejects(demoApi('/api/basket/optimize?scenario=unavailable', { method: 'POST' }),
    error => error.status === 422 && error.errorCode === 'PRODUCT_UNAVAILABLE');
  await assert.rejects(demoApi('/api/nonexistent'), error => error.status === 501);
  await demoApi('/api/auth/logout', { method: 'POST' });
});

globalThis.location = { origin: base, search: '' };
const { api: liveApi } = await import(source + '?live');

test('Реален GET ползва API URL, без фиктивен отговор при HTTP грешка', async () => {
  globalThis.fetch = async (url, options) => {
    assert.equal(String(url), base + '/api/lists');
    assert.equal(options.credentials, 'same-origin');
    assert.equal(options.headers.get('X-CSRF-TOKEN'), null);
    return json({ title: 'Forbidden' }, 403);
  };
  await assert.rejects(liveApi('/api/lists'), error =>
    error.status === 403 && error.message === 'Нямате право за тази операция.');
});

test('Промяната получава нов CSRF токен, изпраща JSON и обработва 204', async () => {
  let calls = 0;
  globalThis.document.cookie = '';
  globalThis.fetch = async (url, options) => {
    if (++calls === 1) {
      assert.equal(String(url), '/api/auth/me');
      globalThis.document.cookie = 'XSRF-TOKEN=abc%2Fdef';
      return json({ pricesDate: null });
    }
    assert.equal(String(url), base + '/api/lists/1');
    assert.equal(options.method, 'PUT');
    assert.equal(options.headers.get('X-CSRF-TOKEN'), 'abc/def');
    assert.deepEqual(JSON.parse(options.body), { name: 'Нов списък' });
    return new Response(null, { status: 204 });
  };
  assert.equal(await liveApi('/api/lists/1', { method: 'PUT', body: { name: 'Нов списък' } }), null);
  assert.equal(calls, 2);
});

test('Липсващ CSRF токен блокира опасната заявка и външни URL не се допускат', async () => {
  let calls = 0;
  globalThis.document.cookie = '';
  globalThis.fetch = async () => { calls++; return json({}); };
  await assert.rejects(liveApi('/api/lists', { method: 'POST', body: {} }),
    error => error.status === 400 && error.message.includes('токен'));
  await assert.rejects(liveApi('https://other.invalid/api/lists'), error => error.status === 400);
  assert.equal(calls, 1);
});

test('Реална мрежова грешка е на български и не минава към mock', async () => {
  globalThis.fetch = async () => { throw new TypeError('network'); };
  await assert.rejects(liveApi('/api/status'),
    error => error.status === 0 && error.message === 'Няма връзка със сървъра.');
});
