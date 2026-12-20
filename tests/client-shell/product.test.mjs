import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { productSearch, historyPath, effectivePrice, sortedOffers, percent, historySeries, mapOffers, inInflatedPeriod } from '../../src/Basket.Api/wwwroot/js/product-data.js';
import { chartConfig } from '../../src/Basket.Api/wwwroot/js/product-chart.js';
import { mockRoute } from '../../src/Basket.Api/wwwroot/js/mock-api.js';

const base = 'http://localhost:8080';
const fixture = async file => JSON.parse(await readFile(new URL('../../src/Basket.Api/wwwroot/mock/' + file, import.meta.url), 'utf8'));
const products = await fixture('products.json');
const offers = products[0].offers;
const inflated = await fixture('history-inflated.json');
const real = await fixture('history.json');
const regular = await fixture('history-regular.json');

test('Публично търсене по име, група и район съгласно API.md', () => {
  const request = new URL(productSearch({ q: ' мляко ', category: '1', lat: '0', lon: '23', radiusKm: '.5' }).path, base);
  assert.equal(request.pathname, '/api/products');
  assert.deepEqual(Object.fromEntries(request.searchParams), { q: 'мляко', category: '1', lat: '0', lon: '23', radiusKm: '0.5' });
  assert.equal(productSearch({ category: 101 }).path, '/api/products?category=101');
  assert.equal(productSearch({ q: 'x', radiusKm: 5 }).path, '/api/products?q=x');
});

test('Отказва празно търсене и невалидни параметри преди REST заявка', () => {
  assert.equal(productSearch({ q: ' ' }).error, 'EMPTY_SEARCH');
  for (const category of ['x',0,102,1.5]) assert.equal(productSearch({ q:'x',category }).error,'INVALID_CATEGORY');
  for (const [lat,lon] of [[42,''],[91,20],[0,181],['x',0]]) assert.equal(productSearch({q:'x',lat,lon}).error,'INVALID_LOCATION');
  for (const radiusKm of [0,21,'x']) assert.equal(productSearch({q:'x',radiusKm}).error,'INVALID_RADIUS');
});

test('Историята се заявява за конкретен ChainProductId и StoreId, не CanonicalId', () => {
  assert.equal(historyPath(offers[1],120).path,'/api/chain-products/501/history?storeId=103&days=120');
  for (const days of [6,121,7.5,'']) assert.equal(historyPath(offers[0],days).error,'INVALID_DAYS');
  assert.equal(historyPath({chainProductId:201,storeId:null},60).error,'INVALID_STORE');
});

test('Оферти по крайна цена; координати 0 са валидни, null не е', () => {
  const fixtures = [{...offers[0],storeId:8,lat:0,lon:0}, {...offers[0],storeId:9,lat:null}, {...offers[0],storeId:8}];
  assert.equal(effectivePrice(offers[0]),1.9);
  assert.equal(effectivePrice(products[1].offers[0]),1.1);
  assert.deepEqual(sortedOffers([...offers].reverse()).map(o=>o.storeId),[101,103]);
  const groups = mapOffers(fixtures);
  assert.equal(groups.length,1); assert.equal(groups[0].offers.length,2); assert.equal(groups[0].lat,0);
});

test('Историята не попълва липсващи наблюдения с нулеви или измислени цени', () => {
  const series = historySeries(real);
  assert.equal(series.labels.length,45);
  assert.equal(series.points.length,43);
  const gap = series.labels.indexOf('2026-12-05');
  assert.equal(series.retail[gap],null);
  assert.equal(series.promo[gap],null);
  assert.equal(series.p30[gap],2.2);
  assert.equal(series.promo.at(-1),1.9);
});

test('P30, отрицателна δ, повишени периоди и необичайни скокове се показват отделно', () => {
  assert.match(percent(inflated.delta),/-4/);
  const s = historySeries(inflated);
  assert.deepEqual(s.bands,[{from:30,to:36}]);
  assert.equal(s.anomalies[30],2.6);
  assert.equal(inInflatedPeriod('2026-12-09',inflated.inflatedPeriods),true);
  const chart = chartConfig(inflated);
  assert.equal(chart.options.spanGaps,false);
  assert.equal(chart.data.datasets.length,4);
  assert.equal(chart.data.datasets[2].data.at(-1),2);
  assert.equal(chart.data.datasets[3].data[30],2.6);
  assert.equal(chartConfig(regular).data.datasets.length,3);
  assert.equal(historySeries({points:[]}).labels.length,0);
});

test('Mock историята различава магазина и продукт без промоция', async () => {
  assert.deepEqual(mockRoute('GET',new URL(historyPath(offers[1],60).path,base)),['history-inflated.json',200]);
  assert.deepEqual(mockRoute('GET',new URL(historyPath(products[1].offers[0],60).path,base)),['history-regular.json',200]);
  globalThis.location = { origin:base,search:'?mock=1' }; globalThis.document = { cookie:'' };
  globalThis.fetch = async path => {
    assert.equal(path.protocol,'file:');
    return new Response(await readFile(path,'utf8'));
  };
  const { api } = await import('../../src/Basket.Api/wwwroot/js/api.js');
  assert.equal((await api('/api/products?q=мляко')).length,1);
  assert.deepEqual(await api('/api/products?q=несъществуващ'),[]);
  assert.equal((await api('/api/products?category=1')).length,2);
  assert.deepEqual(await api('/api/products?category=1&lat=0&lon=0&radiusKm=1'),[]);
  assert.equal((await api(historyPath(offers[1],7).path)).points.length,7);
});
