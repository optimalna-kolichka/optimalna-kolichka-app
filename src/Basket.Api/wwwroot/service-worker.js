// Кешира статичните файлове (т. 4.1.6). Последният списък и резултат се пазят в IndexedDB само за четене.
// Заявките към /api/* не се кешират: промени без връзка не позволяваме.
const CACHE = 'static-v1';
const FILES = [
  '/', '/index.html', '/css/app.css', '/manifest.webmanifest',
  '/js/app.js', '/js/api.js', '/js/messages.bg.js',
  '/js/views/basket.js', '/js/views/product.js', '/js/views/lists.js', '/js/views/admin.js',
  '/icons/icon-192.png', '/icons/icon-512.png',
];

self.addEventListener('install', (e) => e.waitUntil(caches.open(CACHE).then((c) => c.addAll(FILES))));

self.addEventListener('activate', (e) => e.waitUntil(
  caches.keys().then((keys) => Promise.all(keys.filter((k) => k !== CACHE).map((k) => caches.delete(k))))
));

self.addEventListener('fetch', (e) => {
  if (new URL(e.request.url).pathname.startsWith('/api/')) return;
  e.respondWith(caches.match(e.request).then((hit) => hit ?? fetch(e.request)));
});
