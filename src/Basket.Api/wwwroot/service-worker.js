// Обновен кеш за основата на клиента. Не кешираме API, mock или лични данни.
const CACHE = 'static-v7';
const FILES = [
  '/', '/index.html', '/css/app.css', '/manifest.webmanifest',
  '/js/app.js', '/js/basket-form.js', '/js/basket-map.js', '/js/auth.js', '/js/list-editor.js', '/js/mock-lists.js', '/js/api.js', '/js/messages.bg.js', '/js/mock-api.js', '/js/ui.js',
  '/js/admin-data.js', '/js/mock-admin.js', '/js/product-data.js', '/js/product-map.js', '/js/product-chart.js', '/js/views/basket.js', '/js/views/product.js', '/js/views/lists.js', '/js/views/admin.js',
  '/icons/icon-192.png', '/icons/icon-512.png',
];
self.addEventListener('install', event => event.waitUntil(
  caches.open(CACHE).then(cache => cache.addAll(FILES)).then(() => self.skipWaiting())
));
self.addEventListener('activate', event => event.waitUntil(
  caches.keys().then(keys => Promise.all(keys
    .filter(key => key.startsWith('static-') && key !== CACHE)
    .map(key => caches.delete(key)))).then(() => self.clients.claim())
));
self.addEventListener('fetch', event => {
  const url = new URL(event.request.url);
  if (event.request.method !== 'GET' || url.origin !== self.location.origin ||
      url.pathname.startsWith('/api/') || url.pathname.startsWith('/mock/') ||
      url.searchParams.get('mock') === '1' || !FILES.includes(url.pathname)) return;
  event.respondWith(fetch(event.request).then(response => {
    if (response.ok) {
      const copy = response.clone();
      event.waitUntil(caches.open(CACHE).then(cache => cache.put(event.request, copy)));
    }
    return response;
  }).catch(async () => (await caches.match(event.request)) ?? Response.error()));
});
