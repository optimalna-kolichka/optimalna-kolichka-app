// Само за ?mock=1; промените са в паметта, с локални JSON fixtures като начално състояние.
import { importQuery, reviewStates, normalizedGeo, fuelBody, canRetry, isoDay } from './admin-data.js';

const json = (data, status = 200) => new Response(JSON.stringify(data), { status, headers: { 'Content-Type': 'application/json' } });
const problem = (status, errorCode, title) => json({ errorCode, title }, status);
const fixture = async name => {
  const response = await fetch(new URL('../mock/' + name + '.json', import.meta.url), { cache: 'no-store' });
  if (!response.ok) throw new Error('mock fixture unavailable');
  return response.json();
};
let initialization, fuelOverride;
function state() {
  if (!initialization) initialization = Promise.all(['admin-imports','admin-match-reviews','admin-stores'].map(fixture))
    .then(([imports,reviews,stores]) => ({ imports,reviews,stores }))
    .catch(error => { initialization = null; throw error; });
  return initialization;
}

export async function mockAdmin(method, url, signal, body) {
  const path = url.pathname;
  if (method === 'GET' && path === '/api/settings/defaults' && fuelOverride !== undefined) {
    return json({ ...await fixture('defaults'), fuelPriceEur: fuelOverride });
  }
  if (!path.startsWith('/api/admin/')) return null;
  let input;
  if (body != null) {
    try { input = typeof body === 'string' ? JSON.parse(body) : body; }
    catch { return problem(400, 'INVALID_DECISION'); }
  }
  const s = await state();
  if (signal?.aborted) throw new DOMException('Aborted', 'AbortError');
  if (method === 'GET' && path === '/api/admin/imports') {
    const from = url.searchParams.get('from') ?? '', to = url.searchParams.get('to') ?? '';
    if (importQuery(from,to).error) return problem(400,'INVALID_DATE_RANGE');
    return json(s.imports.filter(r => (!from || r.day >= from) && (!to || r.day <= to))
      .sort((a,b) => b.day.localeCompare(a.day)));
  }
  if (method === 'GET' && path === '/api/admin/match-reviews') {
    const status = url.searchParams.get('status');
    if (status && !reviewStates.includes(status)) return problem(400,'INVALID_DECISION');
    return json(s.reviews.filter(r => !status || r.status === status).sort((a,b) => b.sim-a.sim).slice(0,200));
  }
  if (method === 'GET' && path === '/api/admin/stores') {
    const value = url.searchParams.get('geoStatus'), geo = normalizedGeo(value);
    if (value !== null && !geo) return problem(400,'INVALID_GEO_STATUS');
    return json(s.stores.filter(r => !geo || normalizedGeo(r.geoStatus) === geo));
  }
  if (method === 'PUT' && path === '/api/admin/settings/fuel-price') {
    if (typeof input?.priceEur !== 'number' || fuelBody(input.priceEur).error) return problem(400,'INVALID_FUEL_PRICE');
    fuelOverride = input.priceEur;
    return json({ priceEur: fuelOverride });
  }
  const review = /^\/api\/admin\/match-reviews\/(\d+)$/.exec(path);
  if (method === 'POST' && review) {
    if (typeof input?.confirm !== 'boolean') return problem(400,'INVALID_DECISION');
    const row = s.reviews.find(r => r.id === Number(review[1]));
    if (!row) return problem(404,'REVIEW_NOT_FOUND');
    if (row.status !== 'Pending') return problem(409,'MERGE_CONFLICT','За тази двойка вече има решение.');
    if (row.id === 33 && input.confirm) return problem(409,'MERGE_CONFLICT','Демонстрационен конфликт: различни марки.');
    row.status = input.confirm ? 'Confirmed' : 'Rejected';
    return json({ status: row.status });
  }
  const retry = /^\/api\/admin\/imports\/(\d{4}-\d{2}-\d{2})\/retry$/.exec(path);
  if (method === 'POST' && retry) {
    const day = retry[1];
    if (!isoDay(day)) return problem(400,'INVALID_DATE_RANGE');
    let row = s.imports.find(r => r.day === day);
    if (row?.status === 'Incomplete' && row.attempts >= 4) return problem(409,'MAX_ATTEMPTS_REACHED');
    if (row && !canRetry(row)) return problem(409,'IMPORT_NOT_RETRYABLE');
    const attempts = row?.status === 'Incomplete' ? row.attempts + 1 : 1;
    const updated = { day, status:'Success', attempts, chains:2, stores:2, rows:120, error:null };
    if (!row) { row = {}; s.imports.push(row); }
    Object.assign(row, updated, { rejected:{}, storesNoGeo:1, nextAttemptAt:null });
    return json(updated);
  }
  return null;
}
