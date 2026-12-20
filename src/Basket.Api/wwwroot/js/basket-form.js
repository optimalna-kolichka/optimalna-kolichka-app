// FR-06, FR-14, FR-19, FR-20: UI payload и представяне, без оптимизация в клиента.
import { validateDraft } from './list-editor.js';
import { productSearch } from './product-data.js';

function numeric(value) { return ['number', 'string'].includes(typeof value) && String(value).trim() !== '' ? Number(value) : NaN; }
function within(value, min, max) { return Number.isFinite(value) && value >= min && value <= max; }

export function originFrom(lat, lon) {
  lat = numeric(lat); lon = numeric(lon);
  return within(lat, -90, 90) && within(lon, -180, 180) ? { lat, lon } : null;
}

// Търсене в кошницата с незадължителен филтър по район.
export function buildBasketProductSearch({ q, lat, lon, radiusKm }) {
  if (String(lat ?? '').trim() === '' && String(lon ?? '').trim() === '') {
    return productSearch({ q });
  }
  const origin = originFrom(lat, lon);
  if (!origin) return { error: 'INVALID_ORIGIN' };
  const radius = numeric(radiusKm);
  if (!within(radius, .5, 20)) return { error: 'INVALID_RADIUS' };
  return productSearch({ q, ...origin, radiusKm: radius });
}

export function buildOptimizeRequest(fields) {
  const fail = errorCode => ({ errorCode });
  const origin = originFrom(fields.lat, fields.lon);
  if (!origin) return fail('INVALID_ORIGIN');
  const radiusKm = numeric(fields.radiusKm), k = numeric(fields.k);
  if (!within(radiusKm, .5, 20)) return fail('INVALID_RADIUS');
  if (![1, 2, 3].includes(k)) return fail('INVALID_K');
  if (!['Car', 'Walk'].includes(fields.mode)) return fail('INVALID_MODE');
  const body = { origin, radiusKm, k, mode: fields.mode };
  // Изпращаме само настройките на активния режим.
  if (fields.mode === 'Car') {
    const consumptionL100 = numeric(fields.consumptionL100), fuelPriceEur = numeric(fields.fuelPriceEur);
    if (!within(consumptionL100, 3, 20)) return fail('INVALID_CONSUMPTION');
    if (!within(fuelPriceEur, Number.MIN_VALUE, 1000)) return fail('INVALID_FUEL_PRICE');
    Object.assign(body, { consumptionL100, fuelPriceEur });
  } else {
    const maxTourKm = numeric(fields.maxTourKm);
    if (!within(maxTourKm, .5, 10) || !Number.isInteger(maxTourKm * 2)) return fail('INVALID_MAX_TOUR');
    body.maxTourKm = maxTourKm;
  }
  if (fields.source === 'list') {
    const listId = numeric(fields.listId);
    if (!Number.isInteger(listId) || !within(listId, 1, 2147483647)) return fail('SELECT_LIST');
    body.listId = listId;
  } else if (fields.source === 'items') {
    const draft = validateDraft({ name: 'Кошница', version: 0, items: fields.items });
    if (draft.errorCode) return fail(draft.errorCode);
    if (!draft.payload.items.length) return fail('INVALID_ITEMS');
    if (draft.payload.items.some(i => i.qty > 1000)) return fail('OPTIMIZE_QUANTITY_LIMIT');
    body.items = draft.payload.items;
  } else return fail('INVALID_ITEMS');
  return { body };
}

export function routePoints(origin, stores) {
  const start = originFrom(origin?.lat, origin?.lon);
  const stops = (stores ?? []).map(s => originFrom(s.lat, s.lon));
  if (!start || stops.some(s => !s) || !stops.length) return [];
  return [start, ...stops, start].map(p => [p.lat, p.lon]);
}

// Превръща структурирания ProblemDetails в отделни редове; не измисля липсващи стойности.
export function diagnosisRows(body = {}, t, format) {
  const rows = [];
  for (const p of body.products ?? []) {
    const name = p.productName || t.position(p.itemIndex);
    const s = p.nearestStore;
    rows.push([name, s ? [s.chain, s.address, s.distanceKm == null ? '' : t.km(format(s.distanceKm)),
      p.notSelected ? t.notSelected : ''].filter(Boolean).join(' · ') : t.noOffering]);
  }
  for (const [key, label] of [['minRadiusKm', t.minRadius], ['minMaxTourKm', t.minTour]]) {
    if (body[key] != null) rows.push([label, t.km(format(body[key])) +
      (body[key + 'OutOfRange'] ? ' · ' + t.outOfRange : '')]);
  }
  if (body.minStores != null) rows.push([t.minStores, format(body.minStores)]);
  if (body.moreThanThree) rows.push([t.minStores, t.moreThanThree]);
  return rows;
}
