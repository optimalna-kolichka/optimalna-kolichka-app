import { api, ApiError, mockMode } from '../api.js';
import { messages as m } from '../messages.bg.js';
import { el, panel, facts, list, money, number, date, errorView } from '../ui.js';
import { catalogChoices, shoppingCatalog, itemConflict, itemLabel, quantityUnit, wholeQuantity } from '../list-editor.js';
import { buildOptimizeRequest, buildBasketProductSearch, originFrom, diagnosisRows } from '../basket-form.js';
import { mountMap } from '../basket-map.js';

const t = m.basket;
function field(label, id, type, value = '', attributes = {}) {
  const box = el('div'), node = el('input');
  node.type = type; node.id = id; node.value = value;
  for (const [key, val] of Object.entries(attributes)) node.setAttribute(key, val);
  const title = el('label', label); title.htmlFor = id; box.append(title, node);
  return { box, node };
}
function select(label, id, options, value) {
  const box = el('div'), node = el('select'), title = el('label', label);
  node.id = id; title.htmlFor = id;
  for (const [key, name] of options) { const opt = el('option', name); opt.value = key; node.append(opt); }
  node.value = value; box.append(title, node); return { box, node };
}
function button(label, type = 'button') {
  const node = el('button', label, type === 'button' ? 'secondary' : '');
  node.type = type; return node;
}
function notice(root, code) { errorView(root, new ApiError(400, { errorCode: code }, m.errors[code] ?? m.http[400])); }

function renderResult(output, data) {
  const totals = panel(t.result);
  const rows = [
    [m.mode, data.mode === 'Car' ? m.car : m.walk],
    [m.basketPrice, money(data.basketPrice)], [m.tour, t.km(number(data.tourKm))],
  ];
  if (data.mode === 'Car') rows.push([m.fuelCost, money(data.fuelCost)]);
  rows.push([m.totalCost, money(data.totalCost)], [m.pricesDate, date(data.pricesDate)]);
  totals.append(facts(rows));
  if (data.bestSingleStore) {
    const s = data.bestSingleStore;
    totals.append(facts([[t.bestSingle, [s.chain, s.address, money(s.totalCost)].join(' · ')],
      [m.saving, money(data.savings)]]));
  } else totals.append(el('p', m.noSingleStore, 'notice'));
  if (mockMode) totals.append(el('p', t.mockFixed, 'notice notice-demo'));
  const shopping = panel(t.selected); shopping.classList.add('stack');
  for (const [index, store] of data.stores.entries()) {
    const card = el('section', null, 'basket-store');
    card.append(el('h3', t.stop(index + 1, store.chain)), el('p', store.address));
    for (const line of data.lines.filter(l => l.storeId === store.id)) {
      const row = el('div', null, 'basket-line');
      row.append(el('strong', line.productName), facts([
        [m.price, money(line.packPrice)], [m.unitPrice, line.unitPrice == null ? m.noUnitPrice : money(line.unitPrice)],
        [m.packs, number(line.packs)], [m.totalCost, money(line.sum)],
      ]));
      if (line.promoClass != null) row.append(el('p', t.promo(m.promoClasses[line.promoClass] ?? line.promoClass), 'promo-tag'));
      card.append(row);
    }
    shopping.append(card);
  }
  const candidates = panel(t.candidates(data.candidates.length));
  candidates.append(list(data.candidates, (li, s) => li.append(
    el('strong', s.chain), el('div', [s.address, s.distanceKm == null ? '' : t.km(number(s.distanceKm))].filter(Boolean).join(' · ')))));
  output.replaceChildren(totals, shopping, candidates);
}

export async function render(root, { signal } = {}) {
  const values = await api('/api/settings/defaults', { signal });
  if (signal?.aborted) return;
  let summaries = [], listError;
  try { summaries = await api('/api/lists', { signal }); }
  catch (error) { if (error.name === 'AbortError') return; listError = error; }

  let busy = false, items = [], tried = false;
  const form = el('form', null, 'stack');
  // Валидация през общите български съобщения вместо браузърни текстове.
  form.noValidate = true;
  const controls = el('fieldset', null, 'basket-fields stack');
  const sourceCard = panel(t.source); sourceCard.classList.add('stack');
  const source = select(t.source, 'basket-source', [['list', t.savedList], ['items', t.quickItems]],
    summaries.length ? 'list' : 'items');
  const saved = el('div', null, 'stack');
  const listSelect = select(t.selectList, 'basket-list', [['', t.selectList], ...summaries.map(s =>
    [String(s.id), s.name + ' (' + s.items + ')'])], summaries.length ? String(summaries[0].id) : '');
  const listsLink = el('a', t.editLists); listsLink.href = '#lists';
  saved.append(listSelect.box, listsLink);
  if (!summaries.length) saved.append(el('p', m.lists.emptyLists, 'muted'));
  if (listError) saved.append(el('p', listError.message, 'error'));
  const quick = el('div', null, 'stack');
  const query = field(m.searchLabel, 'basket-product-search', 'search', '', { placeholder: m.searchPlaceholder });
  const search = button(m.search);
  const choices = el('div', null, 'stack'), cart = el('div', null, 'stack'), cartErrors = el('div');
  quick.append(el('p', t.sourceHelp, 'muted'), query.box, search, choices, cart, cartErrors);
  sourceCard.append(source.box, saved, quick);
  const locationCard = panel(t.origin); locationCard.classList.add('stack');
  const address = field(t.address, 'basket-address', 'text', '', { maxlength: 200 });
  const resolve = button(t.resolve), locationStatus = el('p', '', 'muted');
  locationStatus.setAttribute('role', 'status');
  const lat = field(t.lat, 'basket-lat', 'number', mockMode ? 42.6977 : '', { step: 'any', min: -90, max: 90 });
  const lon = field(t.lon, 'basket-lon', 'number', mockMode ? 23.3219 : '', { step: 'any', min: -180, max: 180 });
  const coords = el('div', null, 'basket-pair'); coords.append(lat.box, lon.box);
  locationCard.append(address.box, resolve, el('p', t.coordinates, 'muted'), coords, locationStatus);

  const params = panel(t.parameters); params.classList.add('stack');
  const radius = field(t.radius, 'basket-radius', 'number', values.radiusKm, { min: .5, max: 20, step: 'any' });
  const k = select(t.maxStores, 'basket-k', [[1, '1'], [2, '2'], [3, '3']], String(values.k));
  const mode = select(m.mode, 'basket-mode', [['Car', m.car], ['Walk', m.walk]], values.mode);
  const consumption = field(t.consumption, 'basket-consumption', 'number', values.consumptionL100, { min: 3, max: 20, step: 'any' });
  const fuel = field(t.fuel, 'basket-fuel', 'number', values.fuelPriceEur, { min: 0, max: 1000, step: 'any' });
  const maxTour = field(t.maxTour, 'basket-max-tour', 'number', values.maxTourKm, { min: .5, max: 10, step: .5 });
  const carFields = el('div', null, 'basket-pair'); carFields.append(consumption.box, fuel.box);
  params.append(radius.box, k.box, mode.box, carFields, maxTour.box);
  let scenario;
  if (mockMode) {
    scenario = select(t.mockScenario, 'basket-scenario', [['success', t.scenarioSuccess], ['unavailable', t.scenarioUnavailable],
      ['stores', t.scenarioStores], ['tour', t.scenarioTour]], 'success');
    params.append(scenario.box, el('p', t.mockFixed, 'notice notice-demo'));
  }
  const submit = button(t.optimize, 'submit');
  controls.append(sourceCard, locationCard, params, submit); form.append(controls);

  const right = el('div', null, 'stack'), mapPanel = panel(t.map);
  const mapNode = el('div', null, 'basket-map'), mapStatus = el('p', '', 'muted');
  mapNode.setAttribute('aria-label', t.map); mapStatus.setAttribute('role', 'status');
  mapPanel.append(mapNode, mapStatus, el('p', t.routeNote, 'muted'));
  const output = el('div', null, 'stack'); output.append(el('p', t.noResult, 'notice'));
  output.setAttribute('aria-live', 'polite'); right.append(mapPanel, output);
  const columns = el('div', null, 'columns basket-columns'); columns.append(form, right);
  root.replaceChildren(columns);
  const currentOrigin = () => originFrom(lat.node.value, lon.node.value);
  const map = mountMap(mapNode, mapStatus, { signal, onOrigin: (a, b) => {
    if (busy) return;
    lat.node.value = a.toFixed(6); lon.node.value = b.toFixed(6);
    choices.replaceChildren();
    locationStatus.textContent = ''; invalidate(false);
  } });
  map.update({ origin: currentOrigin() });

  function invalidate(fit = false) {
    map.update({ origin: currentOrigin(), stores: [], candidates: [] }, fit);
    if (tried) output.replaceChildren(el('p', t.changed, 'notice'));
  }
  function toggle() {
    saved.hidden = source.node.value !== 'list';
    quick.hidden = source.node.value !== 'items';
    carFields.hidden = mode.node.value !== 'Car'; maxTour.box.hidden = !carFields.hidden;
  }
  toggle();
  function drawItems() {
    cart.replaceChildren(el('h3', m.lists.itemCount(items.length)));
    for (const item of items) {
      const card = el('div', null, 'list-item stack');
      card.append(el('strong', itemLabel(item) + (item.chainName ? ' · ' + item.chainName : '')),
        el('span', item.anyEquivalent ? m.equivalent : m.concrete, 'muted'));
      const qty = field(m.lists.quantity + ' (' + (m.lists.units[quantityUnit(item)] ?? quantityUnit(item)) + ')',
        'basket-qty-' + (item.canonicalId ? 'group-' + item.canonicalId : 'chain-' + item.chainProductId),
        'number', item.qty, { min: wholeQuantity(item) ? 1 : .001, max: 1000, step: wholeQuantity(item) ? 1 : .001 });
      qty.node.addEventListener('input', () => { item.qty = qty.node.value; invalidate(); });
      const remove = button(m.lists.remove);
      remove.addEventListener('click', () => { items = items.filter(i => i !== item); drawItems(); invalidate(); });
      card.append(qty.box, remove); cart.append(card);
    }
    if (!items.length) cart.append(el('p', m.lists.noItems, 'muted'));
  }
  drawItems();
  async function run(work, errorRoot) {
    if (busy || signal?.aborted) return;
    busy = true; controls.disabled = true;
    try { await work(); }
    catch (error) { if (!signal?.aborted) errorView(errorRoot, error); }
    finally { busy = false; controls.disabled = false; submit.textContent = t.optimize; }
  }
  async function searchProducts() {
    const q = query.node.value.trim();
    if (!q) { notice(choices, 'EMPTY_SEARCH'); return; }
    if (lat.node.validity.badInput || lon.node.validity.badInput) {
      notice(choices, 'INVALID_ORIGIN'); return;
    }
    const request = buildBasketProductSearch({
      q, lat: lat.node.value, lon: lon.node.value, radiusKm: radius.node.value,
    });
    if (request.error) { notice(choices, request.error); return; }
    await run(async () => {
      choices.replaceChildren(el('p', m.loading));
      const products = shoppingCatalog(await api(request.path, { signal }), mockMode);
      if (signal?.aborted) return;
      choices.replaceChildren();
      for (const product of products) {
        const card = el('div', null, 'list-item stack');
        card.append(el('strong', product.name));
        for (const item of catalogChoices(product)) {
          const label = item.anyEquivalent ? m.lists.addEquivalent :
            m.lists.addConcrete + ' · ' + item.chainName + ' · ' + money(item.offerPrice);
          const add = button(label);
          add.addEventListener('click', () => {
            const conflict = itemConflict(items, item);
            if (conflict) { notice(cartErrors, conflict); return; }
            cartErrors.replaceChildren(); items.push({ ...item }); drawItems(); invalidate();
          });
          card.append(add);
        }
        choices.append(card);
      }
      if (!products.length) choices.append(el('p', m.empty));
    }, choices);
  }
  search.addEventListener('click', searchProducts);
  query.node.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); void searchProducts(); } });
  async function resolveAddress() {
    const q = address.node.value.trim();
    if (!q || q.length > 200) { locationStatus.textContent = m.errors.INVALID_ADDRESS; return; }
    await run(async () => {
      locationStatus.textContent = m.loading;
      const p = await api('/api/geocode?q=' + encodeURIComponent(q), { signal });
      if (signal?.aborted) return;
      const point = originFrom(p.lat, p.lon);
      if (!point) throw new ApiError(400, null, m.errors.INVALID_ORIGIN);
      lat.node.value = point.lat; lon.node.value = point.lon;
      locationStatus.textContent = t.resolved(p.displayName);
      choices.replaceChildren();
      invalidate(true);
    }, output);
    if (locationStatus.textContent === m.loading) locationStatus.textContent = '';
  }
  resolve.addEventListener('click', resolveAddress);
  address.node.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); void resolveAddress(); } });
  for (const f of [lat, lon, radius, k, mode, consumption, fuel, maxTour, source, listSelect, scenario].filter(Boolean)) {
    f.node.addEventListener('input', () => {
      if (f === lat || f === lon) locationStatus.textContent = '';
      if (f === lat || f === lon || f === radius) choices.replaceChildren();
      toggle(); invalidate();
    });
  }

  form.addEventListener('submit', event => {
    event.preventDefault();
    if (busy) return;
    tried = true;
    const result = buildOptimizeRequest({
      lat: lat.node.value, lon: lon.node.value, radiusKm: radius.node.value, k: k.node.value, mode: mode.node.value,
      consumptionL100: consumption.node.value, fuelPriceEur: fuel.node.value, maxTourKm: maxTour.node.value,
      source: source.node.value, listId: listSelect.node.value, items,
    });
    if (result.errorCode) { notice(output, result.errorCode); return; }
    void run(async () => {
      submit.textContent = t.searching; output.replaceChildren(el('p', m.loading));
      map.update({ origin: result.body.origin, candidates: [], stores: [] });
      const suffix = mockMode && scenario.node.value !== 'success' ? '?scenario=' + scenario.node.value : '';
      try {
        const data = await api('/api/basket/optimize' + suffix, { method: 'POST', body: result.body, signal });
        if (signal?.aborted) return;
        renderResult(output, data);
        map.update({ origin: result.body.origin, candidates: data.candidates, stores: data.stores });
      } catch (error) {
        if (error.status !== 422) throw error;
        errorView(output, error);
        const rows = diagnosisRows(error.body, t, number);
        if (rows.length) { const details = panel(); details.append(facts(rows)); output.append(details); }
      }
    }, output);
  });
}
