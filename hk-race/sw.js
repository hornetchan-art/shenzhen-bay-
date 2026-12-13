// Service Worker: keep LandsD 3D tiles on the device so later runs load locally.
// Tiles are cache-first (keyed without the API key); the game's own files are
// network-first so updates arrive, with the cache as an offline fallback.
const TILE_CACHE = 'peak-tiles-v1';
const APP_CACHE = 'peak-app-v2';
const TILE_HOST = 'data.map.gov.hk';

self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', e => e.waitUntil((async () => {
  for (const k of await caches.keys()) if (k !== TILE_CACHE && k !== APP_CACHE) await caches.delete(k);
  await self.clients.claim();
})()));

function tileKey(url) {
  const u = new URL(url);
  u.searchParams.delete('key');
  return u.toString();
}

self.addEventListener('fetch', e => {
  const req = e.request;
  if (req.method !== 'GET') return;
  const url = new URL(req.url);
  if (url.hostname === TILE_HOST && url.pathname.includes('/3dtiles/')) {
    e.respondWith((async () => {
      const cache = await caches.open(TILE_CACHE);
      const key = tileKey(req.url);
      const hit = await cache.match(key);
      if (hit) return hit;
      const res = await fetch(req);
      if (res.ok) cache.put(key, res.clone()).catch(() => {}); // quota full: just skip caching
      return res;
    })());
  } else if (url.origin === self.location.origin) {
    e.respondWith((async () => {
      const cache = await caches.open(APP_CACHE);
      try {
        const res = await fetch(req);
        if (res.ok) cache.put(req, res.clone());
        return res;
      } catch (err) {
        const hit = await cache.match(req);
        if (hit) return hit;
        throw err;
      }
    })());
  }
});
