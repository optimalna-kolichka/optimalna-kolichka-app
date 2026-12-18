import { api, ApiError } from '../api.js';
import { messages as m } from '../messages.bg.js';
import { el, panel, facts, money, number, errorView } from '../ui.js';

export async function render(root, { signal } = {}) {
  const search = panel();
  const form = el('form');
  const label = el('label', m.searchLabel);
  label.htmlFor = 'product-q';
  const input = el('input');
  input.id = 'product-q';
  input.name = 'q';
  input.placeholder = m.searchPlaceholder;
  input.required = true;
  const button = el('button', m.search);
  button.type = 'submit';
  form.className = 'stack';
  const field = el('div');
  field.append(label, input);
  form.append(field, button);
  search.append(form);

  const results = el('div', null, 'stack');
  root.replaceChildren(search, results);
  form.addEventListener('submit', async event => {
    event.preventDefault();
    const q = input.value.trim();
    if (!q) { errorView(results, new ApiError(400, null, m.errors.EMPTY_SEARCH)); return; }
    button.disabled = true;
    results.replaceChildren(el('p', m.loading));
    try {
      const products = await api(`/api/products?q=${encodeURIComponent(q)}`, { signal });
      if (!products.length) { results.replaceChildren(el('p', m.empty)); return; }
      const cards = products.map(product => {
        const card = panel(product.name);
        for (const offer of product.offers) {
          const section = panel(offer.chain);
          section.append(facts([
            [m.price, money(offer.promoPrice ?? offer.price)],
            [m.unitPrice, offer.unitPrice == null ? m.noUnitPrice : money(offer.unitPrice)],
            [m.status, m.promoClasses[offer.promoClass] ?? '—'],
          ]));
          if (offer.isTestData) section.append(el('p', m.testData, 'notice'));
          const historyButton = el('button', m.history, 'secondary');
          const history = el('div', null, 'stack');
          section.append(historyButton, history);
          historyButton.addEventListener('click', async () => {
            historyButton.disabled = true;
            history.replaceChildren(el('p', m.loading));
            try {
              const data = await api(`/api/chain-products/${offer.chainProductId}/history?storeId=${offer.storeId}&days=60`, { signal });
              history.replaceChildren(facts([
                [m.history, m.observations(number(data.points.length))],
                ['P30', money(data.p30)],
                [m.status, m.promoClasses[data.promoClass] ?? '—'],
              ]), el('p', m.productPending, 'muted'));
              if (data.isTestData) history.append(el('p', m.testData, 'notice'));
            } catch (error) { errorView(history, error); }
            finally { historyButton.disabled = false; }
          });
          card.append(section);
        }
        if (!product.offers.length) card.append(el('p', m.empty));
        return card;
      });
      results.replaceChildren(...cards);
    } catch (error) { errorView(results, error); }
    finally { button.disabled = false; }
  });
}
