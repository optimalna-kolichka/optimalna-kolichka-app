import { api } from '../api.js';
import { messages as m } from '../messages.bg.js';
import { el, panel, list, facts, date, errorView } from '../ui.js';

export async function render(root, { signal } = {}) {
  const summaries = await api('/api/lists', { signal });
  const cards = el('div', null, 'stack');
  const detail = panel();
  detail.hidden = true;
  cards.append(el('p', m.listPending, 'muted'));
  let openGeneration = 0;
  if (!summaries.length) cards.append(el('p', m.empty));
  for (const summary of summaries) {
    const card = panel(summary.name);
    card.append(facts([
      [m.positions, summary.items],
      [m.status, summary.isOwner ? m.owner : m.member],
      [m.updatedAt, date(summary.updatedAt)],
    ]));
    const button = el('button', m.openList);
    card.append(button);
    button.addEventListener('click', async () => {
      const id = ++openGeneration;
      detail.hidden = false;
      detail.replaceChildren(el('p', m.loading));
      button.disabled = true;
      try {
        const data = await api(`/api/lists/${summary.id}`, { signal });
        if (id !== openGeneration) return;
        detail.replaceChildren(el('h3', data.name), facts([[m.version, data.version]]),
          el('h3', m.positions), list(data.items, (li, item) => {
            li.textContent = `${item.anyEquivalent ? m.equivalent : m.concrete}: ${m.productId}${item.canonicalId ?? item.chainProductId} × ${item.qty}`;
          }), el('h3', m.members), list(data.members, (li, member) => {
            li.textContent = `${member.userName} — ${member.isOwner ? m.owner : m.member}`;
          }));
      } catch (error) { if (id === openGeneration) errorView(detail, error); }
      finally { button.disabled = false; }
    });
    cards.append(card);
  }
  const columns = el('div', null, 'columns');
  columns.append(cards, detail);
  root.replaceChildren(columns);
}
