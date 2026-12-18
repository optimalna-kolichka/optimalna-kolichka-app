import { api, mockMode } from '../api.js';
import { messages as m } from '../messages.bg.js';
import { el, panel, facts, list, money, number, date, errorView } from '../ui.js';

export async function render(root, { signal } = {}) {
  const values = await api('/api/settings/defaults', { signal });
  const settings = panel(m.defaults);
  settings.append(facts([
    [m.radius, `${number(values.radiusKm)} км`],
    [m.stores, values.k],
    [m.mode, values.mode === 'Car' ? m.car : m.walk],
    [m.consumption, `${number(values.consumptionL100)} л/100 км`],
    [m.fuelPrice, money(values.fuelPriceEur)],
    [m.maxTour, `${number(values.maxTourKm)} км`],
  ]));
  const result = panel(m.basketPreview);
  result.append(el('p', m.basketPending, 'muted'));
  const columns = el('div', null, 'columns');
  columns.append(settings, result);
  root.replaceChildren(columns);
  if (!mockMode) return;

  const button = el('button', m.showBasketPreview);
  const output = el('div', null, 'stack');
  result.append(button, output);
  button.addEventListener('click', async () => {
    button.disabled = true;
    output.replaceChildren(el('p', m.loading));
    try {
      const data = await api('/api/basket/optimize', {
        method: 'POST', signal,
        body: { listId: 1, origin: { lat: 42.6977, lon: 23.3219 }, ...values },
      });
      const totals = facts([
        [m.basketPrice, money(data.basketPrice)],
        [m.tour, `${number(data.tourKm)} км`],
        [m.fuelCost, money(data.fuelCost)],
        [m.totalCost, money(data.totalCost)],
        [m.saving, data.savings == null ? m.noSingleStore : money(data.savings)],
        [m.pricesDate, date(data.pricesDate)],
      ]);
      const selected = list(data.stores, (li, store) => {
        li.append(el('strong', store.chain), el('p', store.address));
        const lines = data.lines.filter(line => line.storeId === store.id);
        li.append(list(lines, (item, line) => item.append(
          el('span', `${line.productName}: ${number(line.packs)} × ${money(line.packPrice)} = ${money(line.sum)}`))));
      });
      output.replaceChildren(totals, selected);
    } catch (error) { errorView(output, error); }
    finally { button.disabled = false; }
  });
}
