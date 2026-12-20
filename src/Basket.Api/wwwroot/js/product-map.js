import { loadLeaflet } from './basket-map.js';
import { mapOffers } from './product-data.js';
import { el, money } from './ui.js';

// Една карта за избрания продукт; таблицата е налична и без външни ресурси.
export async function showProductMap(container, status, offers, signal) {
  const groups = mapOffers(offers);
  if (!groups.length) {
    container.hidden = true;
    status.textContent = 'Няма оферти с координати за показване на картата.';
    return;
  }
  status.textContent = 'Зареждане на картата…';
  let map;
  const dispose = () => { map?.remove(); map = null; };
  signal?.addEventListener('abort', dispose, { once: true });
  try {
    const L = await loadLeaflet();
    if (signal?.aborted) return;
    map = L.map(container).setView([groups[0].lat, groups[0].lon], 14);
    const tiles = L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
    }).addTo(map);
    status.textContent = 'Изберете маркер, за да видите цените в обекта.';
    tiles.on('tileerror', () => { if (!signal?.aborted) status.textContent =
      'Картографските плочки не са достъпни. Офертите в списъка остават налични.'; });
    for (const group of groups) {
      const label = group.chain + ' · обект №' + group.storeId;
      const popup = el('div');
      popup.append(el('strong', label));
      for (const offer of group.offers) {
        popup.append(el('p', 'Редовна: ' + money(offer.price) +
          (offer.promoPrice != null ? ' / Промо: ' + money(offer.promoPrice) : '')));
        if (offer.isTestData) popup.append(el('p', 'Тестови данни', 'muted'));
      }
      const icon = L.divIcon({ className: 'basket-map-icon',
        html: el('span', '€', 'map-pin selected'), iconSize: [30, 30], iconAnchor: [15, 15] });
      L.marker([group.lat, group.lon], { icon, title: label, alt: label, keyboard: true })
        .bindPopup(popup).addTo(map);
    }
    if (groups.length > 1) map.fitBounds(groups.map(g => [g.lat, g.lon]), { padding: [25, 25], maxZoom: 15 });
  } catch {
    dispose();
    if (!signal?.aborted) {
      container.hidden = true;
      status.textContent = 'Картата временно не е достъпна. Използвайте списъка с оферти.';
    }
  }
}
