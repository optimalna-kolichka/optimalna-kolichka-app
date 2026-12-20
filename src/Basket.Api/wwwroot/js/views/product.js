import { api, ApiError } from '../api.js';
import { messages as m } from '../messages.bg.js';
import { el, panel, facts, money, number, date, errorView } from '../ui.js';
import { productSearch, historyPath, effectivePrice, sortedOffers, percent, historySeries, inInflatedPeriod } from '../product-data.js';
import { showProductMap } from '../product-map.js';
import { showPriceChart } from '../product-chart.js';

const validation = code => new ApiError(400, { errorCode: code }, m.errors[code] ?? m.http[400]);
const classification = (value, promo) => m.promoClasses[value] ?? (promo != null ? 'Няма оценка' : 'Няма промоция');
function field(id, label, options = {}) {
  const box = el('div'), caption = el('label', label), input = el('input');
  caption.htmlFor = id; input.id = id;
  Object.assign(input, options);
  box.append(caption, input);
  return { box, input };
}

function historyTable(data) {
  const wrap = el('div', null, 'history-table');
  const table = el('table');
  const headers = el('tr');
  for (const title of ['Дата', 'Редовна цена', 'Промо цена', 'Отбелязване']) {
    const th = el('th', title); th.scope = 'col'; headers.append(th);
  }
  const head = el('thead'); head.append(headers);
  const body = el('tbody'), anomalies = new Set(data.anomalies ?? []);
  for (const p of historySeries(data).points) {
    const row = el('tr');
    const notes = [];
    if (inInflatedPeriod(p.day, data.inflatedPeriods)) notes.push('Повишена цена');
    if (anomalies.has(p.day)) notes.push('Необичаен скок');
    for (const text of [date(p.day), money(p.price), money(p.promoPrice), notes.join('; ') || '—'])
      row.append(el('td', text));
    body.append(row);
  }
  table.append(head, body); wrap.append(table);
  return wrap;
}

function describe(data) {
  const texts = {
    Real: 'Отстъпката спрямо P30 е поне 5%.',
    Inflated: 'Отстъпката е под 5% и преди промоцията е наблюдавана цена поне 110% от P30.',
    Fictitious: 'Отстъпката е нулева или отрицателна и условието H не е изпълнено.',
    WeakDiscount: 'Отстъпката е положителна, но под 5%, без изпълнено условие H.',
    InsufficientData: 'Недостатъчно наблюдения за окончателна оценка.',
  };
  return texts[data.promoClass] ?? 'Няма оценка за последния наблюдаван ден.';
}

function renderHistory(root, data, offer, signal) {
  const points = data.points ?? [];
  root.replaceChildren(el('h3', offer.chain + ' · обект №' + offer.storeId));
  if (data.isTestData || offer.isTestData) root.append(el('p', m.testData, 'notice'));
  if (!points.length) { root.append(el('p', 'Няма ценови наблюдения за избрания период.', 'muted')); return; }
  const chartBox = el('div', null, 'price-chart');
  const canvas = el('canvas');
  canvas.setAttribute('role', 'img');
  canvas.setAttribute('aria-label', 'Графика на цената по дни; данните са и в таблицата по-долу.');
  chartBox.append(canvas);
  const status = el('p', null, 'muted'); status.setAttribute('role', 'status');
  root.append(facts([
    ['Наблюдавани дни', number(points.length)],
    ['Начало на промоцията', date(data.promoStart)],
    ['P30 (най-ниска цена през предходните 30 дни)', money(data.p30)],
    ['δ (отстъпка спрямо P30)', percent(data.delta)],
    ['H (наблюдавано повишение поне 10%)', data.h == null ? '—' : data.h ? 'Да' : 'Не'],
    ['Оценка', m.promoClasses[data.promoClass] ?? 'Няма оценка'],
  ]), el('p', describe(data)), el('p', 'Оценката е аналитична, а не правно заключение за нарушение.', 'muted'),
    chartBox, status, el('p', 'Прекъсванията на линиите означават липса на наблюдение или липса на промоция.', 'muted'));
  if (data.inflatedPeriods?.length) {
    const periods = el('ul');
    for (const p of data.inflatedPeriods) periods.append(el('li', date(p.from) + ' – ' + date(p.to)));
    root.append(el('h3', 'Периоди на повишена цена'), periods);
  }
  const details = el('details'); details.open = true;
  details.append(el('summary', 'Цени по наблюдавани дни'), historyTable(data));
  root.append(details);
  void showPriceChart(chartBox, canvas, status, data, signal);
}

export async function render(root, { signal } = {}) {
  const search = panel('Търсене на продукт'), form = el('form', null, 'stack');
  form.noValidate = true;
  const q = field('product-q', m.searchLabel, { placeholder: m.searchPlaceholder, type: 'search' });
  const group = field('product-category', 'Група на КЗП (номер 1–101)', { type: 'number', min: '1', max: '101', step: '1' });
  const lat = field('product-lat', 'Географска ширина', { type: 'number', step: 'any', placeholder: '42.6977' });
  const lon = field('product-lon', 'Географска дължина', { type: 'number', step: 'any', placeholder: '23.3219' });
  const radius = field('product-radius', 'Радиус около координатите (км)', { type: 'number', min: '.5', max: '20', step: '.5', value: '5' });
  const location = el('details', null, 'stack'), pair = el('div', null, 'basket-pair');
  pair.append(lat.box, lon.box);
  location.append(el('summary', 'Филтър по район (по избор)'), pair, radius.box);
  const submit = el('button', m.search); submit.type = 'submit';
  form.append(q.box, group.box, location, submit);
  search.append(form);
  const results = el('div', null, 'stack');
  results.setAttribute('aria-live', 'polite');
  root.replaceChildren(search, results);

  let searchController, selectionController, historyController;
  const cancelHistory = () => historyController?.abort();
  const cancelSelection = () => { cancelHistory(); selectionController?.abort(); };
  const cancelSearch = () => { cancelSelection(); searchController?.abort(); };
  signal?.addEventListener('abort', cancelSearch, { once: true });

  function showProducts(products) {
    if (!products.length) { results.replaceChildren(el('p', 'Няма намерени продукти.', 'muted')); return; }
    const choices = panel('Намерени продукти (' + number(products.length) + ')');
    const select = el('select'); select.id = 'product-selection';
    const label = el('label', 'Изберете продукт за сравнение'); label.htmlFor = select.id;
    for (const [i, p] of products.entries()) {
      const o = el('option', p.name + ' (' + number(p.offers?.length ?? 0) + ' оферти)'); o.value = String(i); select.append(o);
    }
    const productRoot = el('div', null, 'stack');
    choices.append(label, select);
    results.replaceChildren(choices, productRoot);

    function showSelected() {
      cancelSelection();
      selectionController = new AbortController();
      const selectedSignal = selectionController.signal;
      const product = products[Number(select.value)], offers = sortedOffers(product.offers);
      const section = panel(product.name), offerList = el('div', null, 'product-offers stack');
      const mapPanel = panel('Оферти на картата'), map = el('div', null, 'basket-map');
      const mapStatus = el('p', null, 'muted'); mapStatus.setAttribute('role', 'status');
      mapPanel.append(map, mapStatus);
      const historyPanel = panel(m.history), days = field('product-days', 'Период (7–120 дни)', {
        type: 'number', min: '7', max: '120', step: '1', value: '60',
      });
      const historyRoot = el('div', null, 'stack');
      historyRoot.setAttribute('aria-live', 'polite');
      historyRoot.append(el('p', 'Изберете оферта, за да видите историята на конкретния магазин.', 'muted'));
      historyPanel.append(days.box, historyRoot);
      let activeOffer;
      async function loadHistory(offer) {
        cancelHistory();
        if (selectedSignal.aborted) return;
        historyController = new AbortController();
        const currentSignal = historyController.signal;
        activeOffer = offer;
        const request = historyPath(offer, days.input.value);
        if (request.error) { errorView(historyRoot, validation(request.error)); return; }
        historyRoot.replaceChildren(el('p', m.loading));
        try {
          const data = await api(request.path, { signal: currentSignal });
          if (!currentSignal.aborted) renderHistory(historyRoot, data, offer, currentSignal);
        } catch (error) {
          if (!currentSignal.aborted) errorView(historyRoot, error);
        }
      }
      days.input.addEventListener('change', () => { if (activeOffer) void loadHistory(activeOffer); });
      for (const offer of offers) {
        const card = el('article', null, 'basket-store');
        card.append(el('h3', offer.chain + ' · обект №' + offer.storeId),
          el('p', money(effectivePrice(offer)), 'offer-price'),
          facts([
            ['Редовна цена', money(offer.price)],
            ['Промоционална цена', offer.promoPrice == null ? 'Няма промоция' : money(offer.promoPrice)],
            [m.unitPrice, offer.unitPrice == null ? m.noUnitPrice : money(offer.unitPrice) + ' / ' + product.unit],
            ['Оценка', classification(offer.promoClass, offer.promoPrice)],
          ]));
        if (offer.isTestData) card.append(el('p', m.testData, 'notice'));
        const button = el('button', 'Покажи история', 'secondary'); button.type = 'button';
        button.addEventListener('click', () => { void loadHistory(offer); historyPanel.scrollIntoView({ block: 'nearest' }); });
        card.append(button); offerList.append(card);
      }
      if (!offers.length) offerList.append(el('p', 'Няма налични оферти.', 'muted'));
      section.append(el('p', 'Оферти по възходяща крайна цена. Обектите са означени с техния номер.', 'muted'), offerList);
      productRoot.replaceChildren(section, mapPanel, historyPanel);
      void showProductMap(map, mapStatus, offers, selectedSignal);
    }
    select.addEventListener('change', showSelected); showSelected();
  }

  form.addEventListener('submit', async event => {
    event.preventDefault();
    cancelSearch();
    searchController = new AbortController();
    const currentSignal = searchController.signal;
    const inputs = [q.input, group.input, lat.input, lon.input, radius.input];
    const request = productSearch({ q: q.input.value, category: group.input.value,
      lat: lat.input.value, lon: lon.input.value, radiusKm: radius.input.value });
    if (inputs.some(input => input.validity?.badInput)) {
      errorView(results, new ApiError(400, null, m.http[400])); return;
    }
    if (request.error) { errorView(results, validation(request.error)); return; }
    results.replaceChildren(el('p', m.loading));
    try {
      const products = await api(request.path, { signal: currentSignal });
      if (!currentSignal.aborted) showProducts(products);
    } catch (error) {
      if (!currentSignal.aborted) errorView(results, error);
    }
  });
}
