import { test } from 'node:test';
import assert from 'node:assert/strict';

const base = 'https://localhost:8443';
globalThis.location = { origin: base, search: '' };
globalThis.document = { cookie: '' };
const { getSession, login, register, logout } = await import('../../src/Basket.Api/wwwroot/js/auth.js');
const json = (body, status = 200) => new Response(JSON.stringify(body), { status });
const user = { isAuthenticated: true, userId: 'server-id', userName: 'ivan', isAdmin: false };
const guest = { isAuthenticated: false, userId: null, userName: null, isAdmin: false };

test('Истински вход и изход: нов CSRF токен, cookie credentials и сесия от сървъра', async () => {
  let session = guest;
  let token = 0;
  let writes = 0;
  globalThis.fetch = async (url, options) => {
    const path = new URL(url, base).pathname;
    assert.equal(options.credentials, 'same-origin');
    assert.equal(options.cache, 'no-store');
    if (path === '/api/auth/me') {
      assert.ok(!options.method || options.method === 'GET');
      globalThis.document.cookie = `XSRF-TOKEN=token-${++token}`;
      return json(session);
    }
    assert.equal(options.method, 'POST');
    assert.equal(options.headers.get('X-CSRF-TOKEN'), `token-${token}`);
    writes++;
    if (path === '/api/auth/login') {
      assert.deepEqual(JSON.parse(options.body), { userName: 'ivan', password: 'Strong123!' });
      session = user;
    } else if (path === '/api/auth/logout') {
      assert.equal(options.body, undefined);
      session = guest;
    } else assert.fail(path);
    return new Response(null, { status: 204 });
  };
  assert.deepEqual(await getSession(), guest);
  await login(' ivan ', 'Strong123!');
  assert.deepEqual(await getSession(), user);
  await logout();
  assert.deepEqual(await getSession(), guest);
  assert.equal(writes, 2);
  assert.equal(token, 5);
});

test('Регистрацията изпраща договорените полета; API грешката се превежда', async () => {
  globalThis.fetch = async (url, options) => {
    if (new URL(url, base).pathname === '/api/auth/me') {
      globalThis.document.cookie = 'XSRF-TOKEN=reg';
      return json(guest);
    }
    assert.equal(new URL(url, base).pathname, '/api/auth/register');
    assert.deepEqual(JSON.parse(options.body), { userName: 'ivan', email: 'ivan@example.test', password: 'weak' });
    assert.equal(options.headers.get('X-CSRF-TOKEN'), 'reg');
    return json({ errorCode: 'WEAK_PASSWORD' }, 400);
  };
  await assert.rejects(register(' ivan ', ' ivan@example.test ', 'weak'), e => e.status === 400 && e.message === 'Паролата не отговаря на изискванията.');
});

test('Повреден отговор не предоставя достъп или фалшива сесия', async () => {
  for (const body of [null, {}, { ...guest, isAdmin: true }, { ...user, userId: null }]) {
    globalThis.fetch = async () => json(body);
    await assert.rejects(getSession(), e => e.message.includes('неочакван'));
  }
});
