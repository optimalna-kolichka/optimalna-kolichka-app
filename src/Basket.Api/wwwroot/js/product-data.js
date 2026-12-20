// FR-07, FR-23–25: чисти функции за REST договора и визуализиране без измислени цени.
const trimmed = value => String(value ?? '').trim();
const numeric = value => trimmed(value) === '' ? null : Number(trimmed(value));
const inRange = (v, min, max) => Number.isFinite(v) && v >= min && v <= max;

export function productSearch(input) {
  const q = trimmed(input.q), category = numeric(input.category);
  const lat = numeric(input.lat), lon = numeric(input.lon), radius = numeric(input.radiusKm);
  if (!q && category === null) return { error: 'EMPTY_SEARCH' };
  if (category !== null && (!Number.isInteger(category) || !inRange(category, 1, 101)))
    return { error: 'INVALID_CATEGORY' };
  if ((lat !== null || lon !== null) && (!inRange(lat, -90, 90) || !inRange(lon, -180, 180)))
    return { error: 'INVALID_LOCATION' };
  if (radius !== null && !inRange(radius, .5, 20)) return { error: 'INVALID_RADIUS' };
  const query = new URLSearchParams();
  if (q) query.set('q', q);
  if (category !== null) query.set('category', category);
  if (lat !== null) {
    query.set('lat', lat); query.set('lon', lon);
    if (radius !== null) query.set('radiusKm', radius);
  }
  return { path: '/api/products?' + query.toString() };
}

export function historyPath(offer, days) {
  const id = Number(offer?.chainProductId), storeId = Number(offer?.storeId), period = numeric(days);
  if (!Number.isSafeInteger(id) || id <= 0 || !Number.isSafeInteger(storeId) || storeId <= 0)
    return { error: 'INVALID_STORE' };
  if (!Number.isInteger(period) || !inRange(period, 7, 120)) return { error: 'INVALID_DAYS' };
  return { path: '/api/chain-products/' + id + '/history?' + new URLSearchParams({ storeId, days: period }) };
}
export const effectivePrice = offer => offer.promoPrice ?? offer.price;

export function sortedOffers(offers) {
  return [...(offers ?? [])].sort((a, b) => effectivePrice(a) - effectivePrice(b)
    || a.storeId - b.storeId || a.chainProductId - b.chainProductId);
}

export function mapOffers(offers) {
  const groups = new Map();
  for (const offer of sortedOffers(offers)) {
    if (!inRange(offer.lat, -90, 90) || !inRange(offer.lon, -180, 180)) continue;
    // Една точка за един обект; пазим всички оферти към него.
    if (!groups.has(offer.storeId))
      groups.set(offer.storeId, { storeId: offer.storeId, chain: offer.chain,
        lat: offer.lat, lon: offer.lon, offers: [] });
    groups.get(offer.storeId).offers.push(offer);
  }
  return [...groups.values()];
}

export const percent = value => value == null ? '—' :
  new Intl.NumberFormat('bg-BG', { style: 'percent', maximumFractionDigits: 2 }).format(value);
export const inInflatedPeriod = (day, periods) => (periods ?? []).some(p => day >= p.from && day <= p.to);

export function historySeries(data) {
  const points = [...(data.points ?? [])].sort((a, b) => a.day.localeCompare(b.day));
  const result = { points, labels: [], retail: [], promo: [], p30: [], anomalies: [], bands: [] };
  if (!points.length) return result;
  const byDay = new Map(points.map(p => [p.day, p]));
  const anomalies = new Set(data.anomalies ?? []);
  const first = Date.parse(points[0].day + 'T00:00:00Z');
  const last = Date.parse(points.at(-1).day + 'T00:00:00Z');
  // Липсващ календарен ден има null и прекъсва линията, не нулева цена.
  for (let time = first; time <= last; time += 86400000) {
    const day = new Date(time).toISOString().slice(0, 10), p = byDay.get(day);
    result.labels.push(day);
    result.retail.push(p?.price ?? null);
    result.promo.push(p?.promoPrice ?? null);
    result.p30.push(data.p30 ?? null);
    result.anomalies.push(p && anomalies.has(day) ? effectivePrice(p) : null);
  }
  for (const period of data.inflatedPeriods ?? []) {
    const indices = result.labels.flatMap((day, i) => day >= period.from && day <= period.to ? [i] : []);
    if (indices.length) result.bands.push({ from: indices[0], to: indices.at(-1) });
  }
  return result;
}
