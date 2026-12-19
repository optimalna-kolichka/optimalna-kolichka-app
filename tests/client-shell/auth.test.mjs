import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const base = 'http://localhost:8080';
globalThis.location = { origin: base, search: '?mock=1' };
globalThis.document = { cookie: '' };
const { api } = await import('../../src/Basket.Api/wwwroot/js/api.js');
const { getSession, login, register, logout, viewAccess } = await import('../../src/Basket.Api/wwwroot/js/auth.js');
const guest = { isAuthenticated: false, userId: null, userName: null, isAdmin: false };
// Mock никога не вика реалния auth или друг API адрес.
globalThis.fetch = async path => {
  assert.equal(path.protocol, 'file:');
  assert.match(path.pathname, /\/wwwroot\/mock\//);
  return new Response(await readFile(path, 'utf8'));
};

test('Гост: само търсенето и историята са публични', async () => {
  const session = await getSession();
  assert.deepEqual(session, guest);
  assert.equal(viewAccess('product', session), 'allowed');
  for (const name of ['basket', 'lists', 'admin']) assert.equal(viewAccess(name, session), 'login');
  assert.equal(viewAccess('lists', null), 'unknown');
  await api('/api/products?q=мляко');
  await api('/api/chain-products/501/history?storeId=101');
  await assert.rejects(api('/api/lists'), e => e.status === 401);
  await assert.rejects(api('/api/basket/optimize', { method: 'POST' }), e => e.status === 401);
  await assert.rejects(api('/api/admin/imports'), e => e.status === 401);
});

test('Грешни данни, вход като User, изход', async () => {
  await assert.rejects(login('demo', 'wrong'), e => e.status === 401 && e.errorCode === 'INVALID_CREDENTIALS');
  assert.deepEqual(await getSession(), guest);
  assert.equal(await login(' demo ', 'Demo123!'), null);
  const session = await getSession();
  assert.equal(session.userName, 'demo');
  assert.equal(session.isAuthenticated, true);
  assert.equal(session.isAdmin, false);
  assert.equal(viewAccess('lists', session), 'allowed');
  assert.equal(viewAccess('basket', session), 'allowed');
  assert.equal(viewAccess('admin', session), 'forbidden');
  await assert.rejects(api('/api/admin/imports'), e => e.status === 403);
  await api('/api/lists');
  await logout();
  assert.deepEqual(await getSession(), guest);
});

test('Демо регистрация не предоставя Admin, грешките са на български', async () => {
  await assert.rejects(register('test', 'bad', 'Demo123!'), e => e.errorCode === 'INVALID_EMAIL');
  await assert.rejects(register('test', 'test@example.test', 'weak'), e => e.errorCode === 'WEAK_PASSWORD');
  await assert.rejects(register('admin', 'test@example.test', 'Demo123!'), e => e.errorCode === 'USER_ALREADY_EXISTS');
  await register('ivan', 'test@example.test', 'Demo123!');
  const session = await getSession();
  assert.equal(session.userName, 'ivan');
  assert.equal(session.isAdmin, false);
  await logout();
});

test('Admin вижда администрацията, след изход достъпът е отнет', async () => {
  await login('admin', 'Demo123!');
  assert.equal(viewAccess('admin', await getSession()), 'allowed');
  await api('/api/admin/imports');
  await logout();
  assert.deepEqual(await getSession(), guest);
  await assert.rejects(api('/api/admin/imports'), e => e.status === 401);
});
