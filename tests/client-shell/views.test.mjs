import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

// Минимален DOM за регресии на обработчиците и REST заявките без браузър.
// Това не замества ръчната проверка на карти, графики и CSS.
class Element {
  constructor(tag) {
    this.tagName = tag;
    this.children = [];
    this.events = new Map();
    this.classList = { add() {} };
    this.dataset = {};
    this.validity = { badInput: false };
    this.value = '';
    this.hidden = false;
    this._text = '';
  }
  set textContent(value) { this._text = String(value ?? ''); this.children = []; }
  get textContent() { return this._text + this.children.map(x => x.textContent).join(' '); }
  append(...nodes) {
    if (this.tagName === 'select' && this.children.length === 0 && nodes[0]?.tagName === 'option')
      this.value = nodes[0].value;
    this.children.push(...nodes);
  }
  replaceChildren(...nodes) { this._text = ''; this.children = []; this.append(...nodes); }
  setAttribute(name, value) { this[name] = String(value); }
  removeAttribute(name) { delete this[name]; }
  addEventListener(name, callback) {
    if (!this.events.has(name)) this.events.set(name, []);
    this.events.get(name).push(callback);
  }
  async emit(name, extra = {}) {
    for (const handle of this.events.get(name) ?? []) {
      await handle({ preventDefault() {}, ...extra });
    }
    await settle();
  }
  find(predicate) {
    return (predicate(this) ? [this] : []).concat(this.children.flatMap(n => n.find(predicate)));
  }
  querySelectorAll(selector) {
    if (selector === '[data-view]') return this.find(n => n.dataset.view);
    if (selector === '[data-control]') return this.find(n => n.dataset.control === '1');
    return [];
  }
  querySelector(selector) {
    if (selector === '[data-view="admin"]') return this.find(n => n.dataset.view === 'admin')[0];
    if (selector === '[data-dirty-notice]') return this.find(n => n.dataset.dirtyNotice === '1')[0];
    if (selector.startsWith('#')) return this.find(n => n.id === selector.slice(1))[0];
    return null;
  }
  remove() {}
  focus() {}
  scrollIntoView() {}
}
const settle = async () => {
  for (let i = 0; i < 3; i++) await new Promise(resolve => setImmediate(resolve));
};
const node = (root, id) => {
  const match = root.find(n => n.id === id)[0];
  assert.ok(match, 'Missing element: ' + id);
  return match;
};
const button = (root, label) => {
  const match = root.find(n => n.tagName === 'button' && n.textContent === label)[0];
  assert.ok(match, 'Missing button: ' + label);
  return match;
};
const fixtures = new Map(await Promise.all([
  'products', 'defaults', 'basket-unavailable', 'basket-optimize', 'basket-walk',
  'history-inflated', 'admin-imports', 'admin-match-reviews', 'admin-stores',
].map(async file => [file, JSON.parse(await readFile(
  new URL('../../src/Basket.Api/wwwroot/mock/' + file + '.json', import.meta.url), 'utf8'))])));
const fixture = file => fixtures.get(file);
globalThis.location = { origin: 'http://localhost:8080', search: '' };
globalThis.document = {
  createElement: tag => new Element(tag), cookie: 'XSRF-TOKEN=fixture',
  // Симулираме недостъпна външна библиотека, за да проверим резервния текстов изглед.
  head: { append(...nodes) { for (const item of nodes) item.onerror?.(); } },
};
globalThis.window = { confirm: () => true, dispatchEvent() {} };

const { render: basket } = await import('../../src/Basket.Api/wwwroot/js/views/basket.js');
const { render: lists } = await import('../../src/Basket.Api/wwwroot/js/views/lists.js');
const { render: product } = await import('../../src/Basket.Api/wwwroot/js/views/product.js');
const { render: admin } = await import('../../src/Basket.Api/wwwroot/js/views/admin.js');
const { messages: m } = await import('../../src/Basket.Api/wwwroot/js/messages.bg.js');
const sample = await fixture('products');
const onlyTest = { ...sample[0], name: 'Тестов продукт' };
const mixed = {
  ...sample[1], name: 'Реален продукт', offers: [...sample[1].offers,
    { ...sample[1].offers[0], chainProductId: 900, chain: 'Реална верига', isTestData: false }],
};
const session = { isAuthenticated: true, isAdmin: false, userId: 'owner', userName: 'owner' };
const json = (body, status = 200) => new Response(JSON.stringify(body), { status });
const calls = [];
let handler;
globalThis.fetch = async (input, options = {}) => {
  const url = new URL(input, location.origin);
  const call = { url, method: options.method ?? 'GET', body: options.body ? JSON.parse(options.body) : undefined };
  calls.push(call);
  if (url.pathname === '/api/auth/me') return json(session);
  if (url.pathname === '/api/settings/defaults') return json(await fixture('defaults'));
  return handler(call);
};
const productCalls = () => calls.filter(c => c.url.pathname === '/api/products');
async function enter(root, id, value) {
  const input = node(root, id);
  input.value = value;
  await input.emit('input');
}

test('Кошница: реалният REST клиент изпраща района и не добавя тестови артикули', async () => {
  calls.length = 0;
  let optimizeResponse = 'basket-unavailable';
  handler = async call => {
    switch (call.url.pathname) {
      case '/api/lists': return json([]);
      case '/api/products': return json([onlyTest, mixed]);
      case '/api/basket/optimize': return json(await fixture(optimizeResponse), optimizeResponse === 'basket-unavailable' ? 422 : 200);
      default: assert.fail('Unexpected endpoint: ' + call.url);
    }
  };
  const root = new Element('div');
  const controller = new AbortController();
  try {
    await basket(root, { signal: controller.signal, session });
    await enter(root, 'basket-product-search', 'мляко & хляб');
    await button(root, m.search).emit('click');
    assert.deepEqual(Object.fromEntries(productCalls().at(-1).url.searchParams), { q: 'мляко & хляб' });
    assert.match(root.textContent, /Реален продукт/);
    assert.doesNotMatch(root.textContent, /Тестов продукт/);
    await enter(root, 'basket-lat', '42.6977');
    assert.doesNotMatch(root.textContent, /Реален продукт/);
    const before = productCalls().length;
    await button(root, m.search).emit('click');
    assert.equal(productCalls().length, before);
    assert.match(root.textContent, /Изходната точка е невалидна/);
    await enter(root, 'basket-lon', '23.3219');
    await enter(root, 'basket-radius', '0.5');
    await button(root, m.search).emit('click');
    assert.deepEqual(Object.fromEntries(productCalls().at(-1).url.searchParams), {
      q: 'мляко & хляб', lat: '42.6977', lon: '23.3219', radiusKm: '0.5',
    });
    const exact = root.find(n => n.tagName === 'button' && n.textContent.includes('Добави конкретния продукт') && n.textContent.includes('Реална верига'))[0];
    assert.ok(exact);
    await exact.emit('click');
    await enter(root, 'basket-radius', '5');
    assert.doesNotMatch(root.textContent, /Добави конкретния продукт/);
    await button(root, m.search).emit('click');
    assert.equal(productCalls().at(-1).url.searchParams.get('radiusKm'), '5');

    const form = root.find(n => n.tagName === 'form')[0];
    await form.emit('submit');
    const sent = calls.filter(c => c.url.pathname === '/api/basket/optimize').at(-1).body;
    assert.equal(sent.radiusKm, 5);
    assert.equal(sent.items[0].chainProductId, 900);
    assert.equal(sent.mode, 'Car');
    assert.match(root.textContent, /Някой продукт не се предлага/);
    optimizeResponse = 'basket-optimize';
    await form.emit('submit');
    assert.match(root.textContent, /Най-добър единичен магазин/);
    await enter(root, 'basket-mode', 'Walk');
    optimizeResponse = 'basket-walk';
    await form.emit('submit');
    const walk = calls.filter(c => c.url.pathname === '/api/basket/optimize').at(-1).body;
    assert.equal(walk.mode, 'Walk');
    assert.ok(!('fuelPriceEur' in walk));
    assert.match(root.textContent, /Какво откъде да купите/);
  } finally { controller.abort(); }
});

test('Списъци: редакторът показва реалните предложения и изпраща избрания продукт', async () => {
  calls.length = 0;
  let saved = { id: 1, name: 'Пазаруване', items: [],
    members: [{ userId: session.userId, userName: session.userName, isOwner: true }], version: 1 };
  handler = async call => {
    if (call.url.pathname === '/api/lists') return json([{ id:1, name:saved.name, items:saved.items.length, isOwner:true, updatedAt:'2026-12-19' }]);
    if (call.url.pathname === '/api/products') return json([onlyTest, mixed]);
    if (call.url.pathname === '/api/lists/1') {
      if (call.method === 'PUT') saved = { ...saved, ...call.body, version: 2 };
      return json(saved);
    }
    assert.fail('Unexpected endpoint: ' + call.url);
  };
  const root = new Element('div');
  const controller = new AbortController();
  try {
    await lists(root, { signal: controller.signal, session });
    await button(root, m.openList).emit('click');
    await enter(root, 'list-product-query', 'хляб');
    const searchForm = root.find(n => n.tagName === 'form' && n.find(x => x.id === 'list-product-query').length)[0];
    await searchForm.emit('submit');
    assert.match(root.textContent, /Реален продукт/);
    assert.doesNotMatch(root.textContent, /Тестов продукт/);
    const exact = root.find(n => n.tagName === 'button' && n.textContent.includes('Реална верига'))[0];
    assert.ok(exact);
    await exact.emit('click');
    const edit = root.find(n => n.tagName === 'form' && n.find(x => x.id === 'list-name').length)[0];
    await edit.emit('submit');
    const put = calls.find(c => c.method === 'PUT');
    assert.equal(put.body.items[0].chainProductId, 900);
    assert.match(root.textContent, /Списъкът е запазен/);
  } finally { controller.abort(); }
});

test('Продукт: тестовата верига остава видима за ценовата история', async () => {
  calls.length = 0;
  handler = async call => {
    if (call.url.pathname === '/api/products') return json([onlyTest]);
    if (call.url.pathname.includes('/history')) return json(await fixture('history-inflated'));
    assert.fail('Unexpected endpoint: ' + call.url);
  };
  const root = new Element('div');
  const controller = new AbortController();
  try {
    await product(root, { signal: controller.signal });
    await enter(root, 'product-q', 'Тестов продукт');
    await root.find(n => n.tagName === 'form')[0].emit('submit');
    assert.match(root.textContent, /Тестов продукт/);
    assert.match(root.textContent, /Тестови данни/);
    await button(root, 'Покажи история').emit('click');
    assert.match(root.textContent, /P30/);
    assert.match(root.textContent, /Периоди на повишена цена/);
    assert.match(root.textContent, /Графиката не е достъпна/);
    assert.ok(calls.some(c => c.url.pathname.includes('/history')));
  } finally { controller.abort(); }
});

test('Администрация: потребител без роля не зарежда админ данни; администратор вижда отчетите', async () => {
  calls.length = 0;
  handler = async call => {
    if (call.url.pathname === '/api/admin/imports') return json(await fixture('admin-imports'));
    if (call.url.pathname === '/api/admin/match-reviews') return json(await fixture('admin-match-reviews'));
    if (call.url.pathname === '/api/admin/stores') return json(await fixture('admin-stores'));
    assert.fail('Unexpected endpoint: ' + call.url);
  };
  const root = new Element('div');
  const controller = new AbortController();
  try {
    await admin(root, { signal: controller.signal, session });
    assert.equal(calls.length, 0);
    assert.match(root.textContent, /само за администратори/);
    await admin(root, { signal: controller.signal, session: { ...session, isAdmin: true } });
    for (const p of ['/api/admin/imports', '/api/admin/match-reviews', '/api/admin/stores'])
      assert.ok(calls.some(c => c.url.pathname === p), p);
    assert.match(root.textContent, /Опашка за съпоставяне/);
    assert.match(root.textContent, /Текуща цена по подразбиране/);
  } finally { controller.abort(); }
});

test('Банерът се опреснява след приключване на вноса без презареждане', async () => {
  calls.length = 0;
  let status = { pricesDate: '2026-12-16', isStale: true, staleChains: 2 };
  handler = async call => {
    if (call.url.pathname === '/api/status') return json(status);
    assert.fail('Unexpected endpoint: ' + call.url);
  };
  const page = new Element('body');
  for (const id of ['view','navigation','site-title','site-footer','mock-banner','auth','stale-banner']) {
    const n = new Element('div');
    n.id = id;
    page.append(n);
  }
  for (const view of ['basket', 'lists', 'product', 'admin']) {
    const link = new Element('a');
    link.dataset.view = view;
    node(page, 'navigation').append(link);
  }
  const doc = document;
  doc.getElementById = id => node(page, id);
  doc.hidden = false;
  doc.addEventListener = () => {};
  window.addEventListener = () => {};
  location.hash = '#product';
  let refresh;
  const oldInterval = globalThis.setInterval;
  globalThis.setInterval = (fn, delay) => {
    assert.equal(delay, 60000);
    refresh = fn;
    return 1;
  };
  // Node 18 няма navigator; в браузър то винаги съществува.
  if (!globalThis.navigator) globalThis.navigator = {};
  try {
    await import('../../src/Basket.Api/wwwroot/js/app.js');
    await settle();
    const banner = node(page, 'stale-banner');
    assert.match(banner.textContent, /Цените са към/);
    assert.equal(banner.hidden, false);
    status = { pricesDate: '2026-12-19', isStale: false, staleChains: 0 };
    assert.equal(typeof refresh, 'function');
    refresh();
    await settle();
    assert.equal(banner.hidden, true);
    assert.equal(banner.textContent, '');
  } finally { globalThis.setInterval = oldInterval; }
});
