import { api } from '../api.js';
import { messages as m } from '../messages.bg.js';
import { el, panel, list, facts, money, number, date, errorView } from '../ui.js';

export async function render(root, { signal } = {}) {
  const columns = el('div', null, 'columns');
  root.replaceChildren(el('p', m.adminPending, 'muted'), columns);
  // Независими заявки: проблем в една секция не скрива останалите.
  async function load(title, path, draw) {
    const section = panel(title);
    const output = el('div');
    output.append(el('p', m.loading));
    section.append(output);
    columns.append(section);
    try { draw(output, await api(path, { signal })); }
    catch (error) { errorView(output, error); }
  }
  await Promise.all([
    load(m.imports, '/api/admin/imports', (output, rows) => output.replaceChildren(
      list(rows, (li, row) => li.append(facts([
        [m.pricesDate, date(row.day)], [m.status, m.importStatuses[row.status] ?? '—'],
        [m.rows, number(row.rows)], [m.attempts, row.attempts],
      ]))))),
    load(m.reviewQueue, '/api/admin/match-reviews?status=Pending', (output, rows) => output.replaceChildren(
      list(rows, (li, row) => li.append(el('strong', `${row.a.name} / ${row.b.name}`),
        el('p', `${m.similarity}: ${number(row.sim * 100)}%`))))),
    load(m.storesNoGeo, '/api/admin/stores?geoStatus=2', (output, rows) => output.replaceChildren(
      list(rows, (li, row) => {
        li.append(el('strong', row.chain), el('p', row.address ?? row.kzpObjectName));
      }))),
    load(m.fuelPrice, '/api/settings/defaults', (output, values) => output.replaceChildren(
      facts([[m.fuelPrice, money(values.fuelPriceEur)]]))),
  ]);
}
