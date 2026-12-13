// Превключване между изгледите. Всеки изглед е отделен модул в js/views/ (т. 4.1.6).
const views = {
  basket: () => import('./views/basket.js'),
  product: () => import('./views/product.js'),
  lists: () => import('./views/lists.js'),
  admin: () => import('./views/admin.js'),
};

async function show() {
  const name = location.hash.slice(1) || 'basket';
  const module = await (views[name] ?? views.basket)();
  module.render(document.getElementById('view'));
}

window.addEventListener('hashchange', show);
show();

if ('serviceWorker' in navigator) {
  navigator.serviceWorker.register('service-worker.js');
}
