import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { catalogChoices, shoppingCatalog, draftFromList, validateDraft, itemConflict, quantityValid, permissions, conflictCurrent, MAX_ITEMS } from '../../src/Basket.Api/wwwroot/js/list-editor.js';

const products = JSON.parse(await readFile(new URL('../../src/Basket.Api/wwwroot/mock/products.json', import.meta.url), 'utf8'));
const [milk, exactMilk] = catalogChoices(products[0]);
const [bread, exactBread] = catalogChoices(products[1]);
const draft = items => ({ name: 'Пазар', version: 1, items });

test('Каталог: различава еквивалент и конкретна опаковка; не повтаря оферти', () => {
  assert.equal(milk.canonicalId, 201); assert.equal(milk.chainProductId, null); assert.equal(milk.unit, 'л');
  assert.equal(exactMilk.chainProductId, 501); assert.equal(exactMilk.canonicalId, null); assert.equal(exactMilk.unit, 'оп');
  assert.equal(catalogChoices({ ...products[0], unit: 'оп', offers: [...products[0].offers, ...products[0].offers] }).length, 1);
  assert.equal(catalogChoices({ ...products[0], unit: 'л ' }).length, 2);
});
test('Реален каталог за пазаруване: тестовите оферти остават само в историята', () => {
  const testOnly = products[0];
  const mixed = { ...products[1], offers: [
    ...products[1].offers,
    { ...products[1].offers[0], chainProductId: 900, isTestData: false },
  ] };
  const withoutOffers = { ...testOnly, productId: 999, offers: [] };
  const filtered = shoppingCatalog([testOnly, mixed, withoutOffers]);
  assert.equal(filtered.length, 1);
  assert.equal(filtered[0].offers.length, 1);
  assert.equal(catalogChoices(filtered[0])[1].chainProductId, 900);
  assert.equal(shoppingCatalog([testOnly], true)[0].offers.length, 2);
  assert.equal(testOnly.offers.length, 2);
});
test('Валидация на дубликати, изключващи се позиции, 20 позиции и количества', () => {
  assert.equal(itemConflict([milk], milk), 'DUPLICATE_ITEM');
  assert.equal(itemConflict([exactMilk], milk), 'CONFLICTING_ITEMS');
  assert.equal(itemConflict([milk], exactMilk), 'CONFLICTING_ITEMS');
  assert.equal(itemConflict([milk], exactBread), null);
  assert.equal(itemConflict(Array.from({ length: MAX_ITEMS }, (_, i) => ({ ...milk, canonicalId: i + 1000 })), bread), 'TOO_MANY_ITEMS');
  for (const qty of ['', 0, -1, 0.0001, 100000, Infinity, true]) assert.equal(quantityValid({ ...milk, qty }), false);
  assert.equal(quantityValid({ ...milk, qty: 1.125 }), true);
  assert.equal(quantityValid({ ...exactMilk, qty: 1.5 }), false);
  assert.equal(quantityValid({ ...milk, unit: 'бр', qty: 1.5 }), false);
  assert.equal(validateDraft(draft([milk, exactMilk])).errorCode, 'CONFLICTING_ITEMS');
  assert.equal(validateDraft({ ...draft([]), name: ' ' }).errorCode, 'INVALID_LIST_NAME');
});
test('PUT изпраща само полетата за запис, не имена или мерни единици от клиента', () => {
  assert.deepEqual(validateDraft(draft([{ ...milk, qty: '1.250' }, exactBread])).payload, {
    name: 'Пазар', version: 1, items: [
      { canonicalId: 201, chainProductId: null, anyEquivalent: true, qty: 1.25 },
      { canonicalId: null, chainProductId: 502, anyEquivalent: false, qty: 1 },
    ],
  });
});
test('Черновата не променя прочетения списък; достъпът зависи от собственост и членство', () => {
  const list = { id: 2, name: 'Имам', version: 7, items: [milk], members: [
    { userId: 'owner', isOwner: true }, { userId: 'member', isOwner: false },
  ] };
  const edited = draftFromList(list); edited.items[0].qty = 5; assert.equal(list.items[0].qty, 1);
  assert.deepEqual(permissions(list, 'owner'), { edit: true, manage: true, leave: false });
  assert.deepEqual(permissions(list, 'member'), { edit: true, manage: false, leave: true });
  assert.deepEqual(permissions(list, 'foreign'), { edit: false, manage: false, leave: false });
  const err = { status: 409, body: { current: list } };
  assert.equal(conflictCurrent(err, 2), list); assert.equal(conflictCurrent(err, 3), null);
  assert.equal(edited.version, 7);
});

const base = 'http://localhost:8080';
globalThis.location = { origin: base, search: '?mock=1' };
globalThis.document = { cookie: '' };
globalThis.fetch = async path => {
  assert.equal(path.protocol, 'file:'); assert.match(path.pathname, /\/wwwroot\/mock\//);
  return new Response(await readFile(path, 'utf8'));
};
const { api } = await import('../../src/Basket.Api/wwwroot/js/api.js');
const { login, logout } = await import('../../src/Basket.Api/wwwroot/js/auth.js');
const get = id => api(`/api/lists/${id}`);
const put = (id, body, scenario = '') => api(`/api/lists/${id}${scenario}`, { method: 'PUT', body });
const post = (path, body) => api(path, { method: 'POST', body });
const del = path => api(path, { method: 'DELETE' });

test('Mock CRUD: собственик създава, редактира и изтрива, празен списък е допустим', async () => {
  await login('demo', 'Demo123!');
  const created = await post('/api/lists', { name: 'Тестов списък' });
  assert.equal(created.items.length, 0);
  const saved = await put(created.id, validateDraft({ ...draft([milk, exactBread]), version: created.version }).payload);
  assert.equal(saved.name, 'Пазар'); assert.equal(saved.items[0].productName, milk.productName); assert.ok(saved.version > created.version);
  assert.deepEqual(await get(created.id), saved);
  assert.equal((await api('/api/lists')).find(l => l.id === created.id).items, 2);
  await assert.rejects(put(created.id, { name: 'X', version: saved.version, items: [milk, milk] }), e => e.errorCode === 'DUPLICATE_ITEM');
  await del(`/api/lists/${created.id}`);
  await assert.rejects(get(created.id), e => e.status === 404);
  await logout();
});

test('Mock споделяне: член редактира, не управлява; стар запис получава 409 и актуалното съдържание', async () => {
  await login('demo', 'Demo123!');
  const created = await post('/api/lists', { name: 'Семеен' });
  const id = created.id;
  await post(`/api/lists/${id}/members`, { userName: 'demo2' });
  const ownerDraft = draftFromList(await get(id));
  await logout(); await login('demo2', 'Demo123!');
  assert.equal((await api('/api/lists')).find(i => i.id === id).isOwner, false);
  const read = await get(id);
  const changed = await put(id, { name: 'Редактиран от член', items: [bread], version: read.version });
  await assert.rejects(del(`/api/lists/${id}`), e => e.status === 403);
  await assert.rejects(post(`/api/lists/${id}/members`, { userName: 'admin' }), e => e.status === 403);
  await logout(); await login('admin', 'Demo123!'); await assert.rejects(get(id), e => e.status === 404);
  await logout(); await login('demo', 'Demo123!');
  ownerDraft.items.push(exactMilk);
  await assert.rejects(put(id, validateDraft(ownerDraft).payload), e => {
    const current = conflictCurrent(e, id); assert.equal(current.version, changed.version); assert.equal(current.items[0].canonicalId, bread.canonicalId); return true;
  });
  assert.deepEqual(await get(id), changed);
  const fresh = draftFromList(await get(id)); fresh.items.push(exactMilk);
  await put(id, validateDraft(fresh).payload);
  await logout(); await login('demo2', 'Demo123!');
  await del(`/api/lists/${id}/members/mock-demo2`);
  await assert.rejects(get(id), e => e.status === 404);
  await logout(); await login('demo', 'Demo123!');
  await post(`/api/lists/${id}/members`, { userName: 'demo2' });
  await del(`/api/lists/${id}/members/mock-demo2`);
  assert.equal((await get(id)).members.length, 1);
  await del(`/api/lists/${id}`); await logout();
});

test('Mock симулация на 409 оставя чуждата промяна и не записва черновата', async () => {
  await login('demo', 'Demo123!');
  const created = await post('/api/lists', { name: 'Конфликт' });
  const local = { ...draft([milk]), version: created.version };
  await assert.rejects(put(created.id, validateDraft(local).payload, '?scenario=conflict'), e => {
    const server = conflictCurrent(e, created.id); assert.ok(server.version > created.version);
    assert.equal(server.items.length, 0); assert.notEqual(server.name, local.name); return true;
  });
  assert.equal((await get(created.id)).items.length, 0);
  await del(`/api/lists/${created.id}`); await logout();
});
