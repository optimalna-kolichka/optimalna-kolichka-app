import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { isoDay, importQuery, reviewQuery, normalizedGeo, storeQuery, fuelBody,
  reviewDecision, canRetry, retryRequest } from '../../src/Basket.Api/wwwroot/js/admin-data.js';

const base = 'https://localhost:8443';
globalThis.location = { origin:base, search:'?mock=1' };
globalThis.document = { cookie:'' };
const source = '../../src/Basket.Api/wwwroot/js/api.js';
const { api: demo } = await import(source);
globalThis.location = { origin:base, search:'' };
const { api: live } = await import(source + '?admin-live');
const json = (body,status=200) => new Response(JSON.stringify(body),{status,headers:{'Content-Type':'application/json'}});
const login = (api,userName) => api('/api/auth/login',{method:'POST',body:{userName,password:'Demo123!'}});
const logout = api => api('/api/auth/logout',{method:'POST'});

test('Отчет: коректни календарни дати и незадължителни граници', () => {
  assert.equal(isoDay('2024-02-29'),true);
  assert.equal(isoDay('2026-02-29'),false);
  assert.equal(isoDay('0000-01-01'),false);
  assert.equal(importQuery().path,'/api/admin/imports');
  assert.equal(importQuery('2026-12-13','2026-12-15').path,'/api/admin/imports?from=2026-12-13&to=2026-12-15');
  assert.equal(importQuery('','2026-12-15').path,'/api/admin/imports?to=2026-12-15');
  assert.equal(importQuery('2026-12-16','2026-12-15').error,'INVALID_DATE_RANGE');
  assert.equal(importQuery('2026-02-30','').error,'INVALID_DATE_RANGE');
});

test('Цената на горивото е число в евро, положителна и с до два десетични знака', () => {
  assert.deepEqual(fuelBody('1,35'),{body:{priceEur:1.35}});
  assert.deepEqual(fuelBody('0.01'),{body:{priceEur:.01}});
  assert.deepEqual(fuelBody('1000'),{body:{priceEur:1000}});
  for (const value of ['',0,-1,'1.234','1e2','1abc',1000.01,NaN,Infinity])
    assert.equal(fuelBody(value).error,'INVALID_FUEL_PRICE');
});

test('Queue: true и false са отделни решения; филтри и валидни идентификатори', () => {
  assert.equal(reviewQuery().path,'/api/admin/match-reviews?status=Pending');
  assert.equal(reviewQuery('').path,'/api/admin/match-reviews');
  assert.equal(reviewQuery('Rejected').path,'/api/admin/match-reviews?status=Rejected');
  assert.equal(reviewQuery('Unknown').error,'INVALID_DECISION');
  assert.deepEqual(reviewDecision(31,false),{path:'/api/admin/match-reviews/31',body:{confirm:false}});
  assert.deepEqual(reviewDecision(31,true).body,{confirm:true});
  assert.equal(reviewDecision(0,true).error,'INVALID_DECISION');
  assert.equal(reviewDecision(31,'false').error,'INVALID_DECISION');
});

test('Филтър на обектите: numerics и enum names, без смесване на чакащ и ненамерен', () => {
  assert.equal(storeQuery().path,'/api/admin/stores?geoStatus=2');
  assert.equal(storeQuery('0').path,'/api/admin/stores?geoStatus=0');
  assert.equal(storeQuery('').path,'/api/admin/stores');
  assert.equal(storeQuery('4').error,'INVALID_GEO_STATUS');
  assert.equal(normalizedGeo(0),'Pending'); assert.equal(normalizedGeo('NotFound'),'NotFound');
  assert.equal(normalizedGeo('2'),'NotFound'); assert.equal(normalizedGeo(null),null);
});

test('Retry: Failed винаги може да се повтори; Incomplete само преди четвърти опит', () => {
  assert.equal(canRetry({status:'Failed',attempts:4}),true);
  assert.equal(canRetry({status:'Incomplete',attempts:3}),true);
  assert.equal(canRetry({status:'Incomplete',attempts:4}),false);
  assert.equal(canRetry({status:'Pending',attempts:0}),false);
  assert.equal(canRetry({status:'Success',attempts:1}),false);
  assert.equal(retryRequest('2026-12-14').path,'/api/admin/imports/2026-12-14/retry');
  assert.equal(retryRequest('bad').error,'INVALID_DATE_RANGE');
});

test('Mock: отказ на гост и User за четене и запис, разрешение само за Admin', async () => {
  globalThis.fetch = async path => {
    assert.equal(path.protocol,'file:');
    assert.match(path.pathname,/\/wwwroot\/mock\//);
    return new Response(await readFile(path,'utf8'));
  };
  const mutation = {method:'PUT',body:{priceEur:1.5}};
  await assert.rejects(demo('/api/admin/imports'),e=>e.status===401);
  await assert.rejects(demo('/api/admin/settings/fuel-price',mutation),e=>e.status===401);
  await login(demo,'demo');
  await assert.rejects(demo('/api/admin/imports'),e=>e.status===403);
  await assert.rejects(demo('/api/admin/settings/fuel-price',mutation),e=>e.status===403);
  await logout(demo); await login(demo,'admin');
  assert.ok((await demo('/api/admin/imports')).length>0);
});

test('Mock: отчетът филтрира, retry обновява записа и спазва отказите от сървъра', async () => {
  const request = importQuery('2026-12-14','2026-12-15').path;
  const rows = await demo(request);
  assert.deepEqual(rows.map(r=>r.day),['2026-12-15','2026-12-14']);
  assert.equal(rows[1].rejected['Невалидна цена'],3);
  assert.equal((await demo(retryRequest('2026-12-14').path,{method:'POST'})).attempts,3);
  assert.equal((await demo(request))[1].status,'Success');
  assert.equal((await demo(retryRequest('2026-12-15').path,{method:'POST'})).attempts,1);
  await assert.rejects(demo(retryRequest('2026-12-13').path,{method:'POST'}),e=>e.errorCode==='MAX_ATTEMPTS_REACHED');
  await assert.rejects(demo(retryRequest('2026-12-16').path,{method:'POST'}),e=>e.errorCode==='IMPORT_NOT_RETRYABLE');
  assert.equal((await demo(retryRequest('2026-12-11').path,{method:'POST'})).status,'Success');
  assert.equal((await demo(importQuery('2026-12-11','2026-12-11').path)).length,1);
});

test('Mock: решение се записва, 409 пази причина и нерешена двойка', async () => {
  const decide = (id,confirm) => {
    const {path,body}=reviewDecision(id,confirm);
    return demo(path,{method:'POST',body});
  };
  assert.equal((await demo(reviewQuery().path)).length,3);
  assert.equal((await decide(31,true)).status,'Confirmed');
  assert.equal((await decide(32,false)).status,'Rejected');
  await assert.rejects(decide(33,true),e=>e.status===409 && e.errorCode==='MERGE_CONFLICT' && /различни марки/.test(e.body.title));
  assert.equal((await demo(reviewQuery().path))[0].id,33);
  assert.equal((await demo(reviewQuery('Confirmed').path))[0].id,31);
  assert.equal((await demo(reviewQuery('Rejected').path))[0].id,32);
  await assert.rejects(decide(31,true),e=>e.status===409);
});

test('Mock: филтър на магазини и цена, прочетена от defaults след записа', async () => {
  assert.equal((await demo(storeQuery('2').path))[0].geoStatus,2);
  assert.equal((await demo(storeQuery('0').path))[0].geoStatus,0);
  assert.equal((await demo(storeQuery('').path)).length,3);
  await assert.rejects(demo('/api/admin/settings/fuel-price',{method:'PUT',body:{priceEur:0}}), e=>e.errorCode==='INVALID_FUEL_PRICE');
  assert.deepEqual(await demo('/api/admin/settings/fuel-price',{method:'PUT',body:fuelBody('1,35').body}),{priceEur:1.35});
  assert.equal((await demo('/api/settings/defaults')).fuelPriceEur,1.35);
  await logout(demo);
  await assert.rejects(demo('/api/admin/imports'), e=>e.status===401);
});

test('Реален REST: CSRF за записи, без mock fallback; 403 изискване за смяна на парола', async () => {
  let token=0, changed=false;
  globalThis.fetch = async (url,options) => {
    const path = new URL(url,base).pathname;
    assert.equal(options.credentials,'same-origin');
    assert.equal(options.cache,'no-store');
    if (path==='/api/auth/me') {
      globalThis.document.cookie='XSRF-TOKEN=admin-'+(++token);
      return json({isAuthenticated:true,userName:'admin',userId:'admin-id',isAdmin:true});
    }
    if (path==='/api/admin/imports') return changed ? json([]) : json({errorCode:'PASSWORD_CHANGE_REQUIRED'},403);
    assert.equal(options.headers.get('X-CSRF-TOKEN'),'admin-'+token);
    if (path==='/api/auth/change-password') {
      assert.equal(options.method,'POST');
      assert.deepEqual(JSON.parse(options.body),{currentPassword:'old-test',newPassword:'new-test'});
      changed=true;
      return new Response(null,{status:204});
    }
    assert.equal(path,'/api/admin/match-reviews/31');
    assert.equal(options.method,'POST');
    assert.deepEqual(JSON.parse(options.body),{confirm:false});
    return json({errorCode:'MERGE_CONFLICT',title:'За тази двойка вече има решение.'},409);
  };
  await assert.rejects(live('/api/admin/imports'),e=>e.status===403 && e.errorCode==='PASSWORD_CHANGE_REQUIRED');
  await live('/api/auth/change-password',{method:'POST',body:{currentPassword:'old-test',newPassword:'new-test'}});
  assert.deepEqual(await live('/api/admin/imports'),[]);
  await assert.rejects(live('/api/admin/match-reviews/31',{method:'POST',body:{confirm:false}}),
    e=>e.status===409 && e.body.title.includes('вече има решение'));
  assert.equal(token,2);
});
