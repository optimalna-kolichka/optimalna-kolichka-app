import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { buildOptimizeRequest, buildBasketProductSearch, originFrom, routePoints, diagnosisRows } from '../../src/Basket.Api/wwwroot/js/basket-form.js';
import { messages as m } from '../../src/Basket.Api/wwwroot/js/messages.bg.js';
import { catalogChoices } from '../../src/Basket.Api/wwwroot/js/list-editor.js';

const defaults = { lat: '42.6977', lon: '23.3219', radiusKm: '5', k: '2', mode: 'Car',
  consumptionL100: '7', fuelPriceEur: '1.30', maxTourKm: '3', source: 'list', listId: '1' };
const build = overrides => buildOptimizeRequest({ ...defaults, ...overrides });
test('Оптимизация от запазен списък: Car включва само параметрите за автомобил', () => {
  assert.deepEqual(build().body, { origin: { lat: 42.6977, lon: 23.3219 }, radiusKm: 5, k: 2,
    mode: 'Car', consumptionL100: 7, fuelPriceEur: 1.3, listId: 1 });
});
test('Walk изпраща D_max, не изпраща параметрите на автомобила', () => {
  assert.deepEqual(build({ mode: 'Walk', maxTourKm: '4.5', consumptionL100: '', fuelPriceEur: '' }).body,
    { origin: { lat: 42.6977, lon: 23.3219 }, radiusKm: 5, k: 2, mode: 'Walk', maxTourKm: 4.5, listId: 1 });
});
test('Параметри и граници съвпадат с OptimizeRequestValidator', () => {
  for (const [field, values, code] of [
    ['lat', ['', -90.01, Infinity], 'INVALID_ORIGIN'], ['lon', [181], 'INVALID_ORIGIN'],
    ['radiusKm', [0.49, 20.01, ''], 'INVALID_RADIUS'], ['k', [0, 4, 1.5], 'INVALID_K'],
    ['mode', ['0', 'bike'], 'INVALID_MODE'], ['consumptionL100', [2.99, 20.01], 'INVALID_CONSUMPTION'],
    ['fuelPriceEur', [0, 1000.01], 'INVALID_FUEL_PRICE'], ['listId', [0, 1.1, ''], 'SELECT_LIST'],
  ]) for (const value of values) assert.equal(build({ [field]: value }).errorCode, code);
  for (const value of [.25, 10.5, 3.2, '']) assert.equal(build({ mode:'Walk', maxTourKm:value }).errorCode,'INVALID_MAX_TOUR');
  assert.ok(build({ radiusKm:.5, k:1, consumptionL100:3, fuelPriceEur:.01 }).body);
  assert.ok(build({ radiusKm:20, k:3, consumptionL100:20, fuelPriceEur:1000 }).body);
  assert.deepEqual(originFrom(0,0), {lat:0,lon:0});
  assert.equal(originFrom('',0), null);
});
test('Временна кошница: няма listId, няма display metadata, валидация на позиции', () => {
  const product = {productId:201, name:'Мляко', unit:'л', offers:[{chainProductId:501,chain:'А'}]};
  const [equivalent, concrete] = catalogChoices(product);
  assert.deepEqual(build({ source:'items', items:[{...equivalent,qty:'1.25'}] }).body.items,
    [{canonicalId:201,chainProductId:null,anyEquivalent:true,qty:1.25}]);
  assert.ok(!('listId' in build({ source:'items',items:[concrete] }).body));
  assert.equal(build({source:'items',items:[]}).errorCode,'INVALID_ITEMS');
  assert.equal(build({source:'items',items:[equivalent,concrete]}).errorCode,'CONFLICTING_ITEMS');
  assert.equal(build({source:'items',items:[{...concrete,qty:1.5}]}).errorCode,'INVALID_QUANTITY');
  assert.equal(build({source:'items',items:[{...concrete,qty:1001}]}).errorCode,'OPTIMIZE_QUANTITY_LIMIT');
});
test('Картата използва реда на посещение и затваря обиколката', () => {
  const start = {lat:42,lon:23}, stores = [{lat:42.2,lon:23.1,id:2},{lat:42.1,lon:23.2,id:1}];
  assert.deepEqual(routePoints(start,stores),[[42,23],[42.2,23.1],[42.1,23.2],[42,23]]);
  assert.deepEqual(routePoints(start,[]),[]);
  assert.deepEqual(routePoints(start,[{lat:null,lon:23}]),[]);
});
test('422: показва всички липсващи позиции, най-близък магазин и ограничения', () => {
  const t = m.basket;
  const rows = diagnosisRows({ products:[
    { itemIndex:1, productName:'Мляко', nearestStore:{chain:'А',address:'Адрес',distanceKm:1.7},notSelected:true },
    { itemIndex:2, productName:'Хляб', nearestStore:null },
  ], minRadiusKm:22,minRadiusKmOutOfRange:true,minMaxTourKm:4.5 }, t, String);
  assert.match(rows[0][1], /А · Адрес · 1.7 км/);
  assert.ok(rows[0][1].includes(t.notSelected));
  assert.equal(rows[1][1],t.noOffering);
  assert.ok(rows[2][1].includes(t.outOfRange));
  assert.deepEqual(diagnosisRows({minStores:3},t,String),[[t.minStores,'3']]);
  assert.deepEqual(diagnosisRows({moreThanThree:true},t,String),[[t.minStores,t.moreThanThree]]);
  assert.deepEqual(diagnosisRows({},t,String),[]);
});
globalThis.location = {origin:'http://localhost:8080',search:'?mock=1'};
globalThis.document = {cookie:''};
globalThis.fetch = async path => {
  assert.equal(path.protocol,'file:');
  assert.match(path.pathname,/\/wwwroot\/mock\//);
  return new Response(await readFile(path,'utf8'));
};
const {api} = await import('../../src/Basket.Api/wwwroot/js/api.js');
test('Mock: auth, двата режима и трите диагностични сценария, без реален API', async () => {
  const post = (body,suffix='') => api('/api/basket/optimize'+suffix,{method:'POST',body});
  await assert.rejects(post(build().body),e=>e.status===401);
  await api('/api/auth/login',{method:'POST',body:{userName:'demo',password:'Demo123!'}});
  const car=await post(build().body);
  assert.equal(car.mode,'Car'); assert.equal(car.totalCost,6.2); assert.equal(car.bestSingleStore.totalCost,7.4);
  const walk=await post(build({mode:'Walk'}).body);
  assert.equal(walk.mode,'Walk'); assert.equal(walk.totalCost,walk.basketPrice); assert.equal(walk.fuelCost,0);
  for (const [scenario,code] of [['unavailable','PRODUCT_UNAVAILABLE'],['stores','STORE_LIMIT_EXCEEDED'],['tour','TOUR_LIMIT_EXCEEDED']])
    await assert.rejects(post(build().body,'?scenario='+scenario),e=>e.status===422&&e.errorCode===code);
  assert.equal((await api('/api/geocode?q=София')).lat,42.6977);
  await api('/api/auth/logout',{method:'POST'});
});

test('Търсене в кошницата: без точка или с валиден район', () => {
  const request = overrides => buildBasketProductSearch({
    q: 'мляко', lat: '42.6977', lon: '23.3219', radiusKm: '5', ...overrides,
  });
  const url = new URL(request().path, location.origin);
  assert.deepEqual(Object.fromEntries(url.searchParams), {
    q: 'мляко', lat: '42.6977', lon: '23.3219', radiusKm: '5',
  });
  const global = new URL(request({ lat: '', lon: '' }).path, location.origin);
  assert.deepEqual(Object.fromEntries(global.searchParams), { q: 'мляко' });
  assert.equal(request({ lon: '' }).error, 'INVALID_ORIGIN');
  for (const radiusKm of ['', '0.49', '20.01'])
    assert.equal(request({ radiusKm }).error, 'INVALID_RADIUS');
});

test('Mock: радиусът променя офертите при търсене в кошницата', async () => {
  const search = radiusKm => buildBasketProductSearch({
    q: 'мляко', lat: '42.6977', lon: '23.3219', radiusKm,
  }).path;
  const near = await api(search('0.5'));
  const wide = await api(search('5'));
  assert.equal(near[0].offers.length, 1);
  assert.equal(wide[0].offers.length, 2);
});

test('Mock използва 1,3 × Хаверсин при търсене в района', async () => {
  const path = buildBasketProductSearch({
    q: 'мляко', lat: '42.699', lon: '23.3209', radiusKm: '0.5',
  }).path;
  assert.deepEqual(await api(path), []);
});
