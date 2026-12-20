// FR-27: REST параметри и валидация, независими от DOM.
export const reviewStates = ['Pending', 'Confirmed', 'Rejected'];
export const geoStates = ['Pending', 'Found', 'NotFound'];

export function isoDay(value) {
  if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(value) || value.startsWith('0000-')) return false;
  const time = Date.parse(value + 'T00:00:00Z');
  return Number.isFinite(time) && new Date(time).toISOString().slice(0, 10) === value;
}

export function importQuery(from = '', to = '') {
  if ((from && !isoDay(from)) || (to && !isoDay(to)) || (from && to && from > to))
    return { error: 'INVALID_DATE_RANGE' };
  const query = new URLSearchParams();
  if (from) query.set('from', from);
  if (to) query.set('to', to);
  return { path: '/api/admin/imports' + (query.toString() ? '?' + query.toString() : '') };
}

export function reviewQuery(status = 'Pending') {
  if (status !== '' && !reviewStates.includes(status)) return { error: 'INVALID_DECISION' };
  return { path: '/api/admin/match-reviews' + (status ? '?' + new URLSearchParams({ status }) : '') };
}
export function normalizedGeo(value) {
  if (typeof value === 'string' && geoStates.includes(value)) return value;
  if (typeof value === 'string' && /^[012]$/.test(value)) value = Number(value);
  return Number.isInteger(value) ? geoStates[value] ?? null : null;
}
export function storeQuery(status = '2') {
  if (status === '') return { path: '/api/admin/stores' };
  const geo = normalizedGeo(status);
  if (!geo) return { error: 'INVALID_GEO_STATUS' };
  return { path: '/api/admin/stores?geoStatus=' + geoStates.indexOf(geo) };
}

export function fuelBody(value) {
  const raw = String(value ?? '').trim().replace(',', '.');
  // Съхранената стойност е до цент; не допускаме тихо закръгляне.
  if (!/^\d+(?:\.\d{1,2})?$/.test(raw)) return { error: 'INVALID_FUEL_PRICE' };
  const priceEur = Number(raw);
  if (!Number.isFinite(priceEur) || priceEur <= 0 || priceEur > 1000)
    return { error: 'INVALID_FUEL_PRICE' };
  return { body: { priceEur } };
}

export function reviewDecision(id, confirm) {
  if (!Number.isSafeInteger(id) || id <= 0 || typeof confirm !== 'boolean')
    return { error: 'INVALID_DECISION' };
  return { path: '/api/admin/match-reviews/' + id, body: { confirm } };
}

export const canRetry = row => row?.status === 'Failed' ||
  (row?.status === 'Incomplete' && Number.isInteger(row.attempts) && row.attempts < 4);

export function retryRequest(day) {
  return isoDay(day) ? { path: '/api/admin/imports/' + day + '/retry' } : { error: 'INVALID_DATE_RANGE' };
}
