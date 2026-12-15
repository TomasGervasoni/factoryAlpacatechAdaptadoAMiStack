// Service Worker mínimo para cumplir requisito de PWA instalable en Android
// Sin cache offline - solo registro para habilitar "Instalar app" y Web Share Target

self.addEventListener('install', (event) => {
  // Activación inmediata sin esperar
  self.skipWaiting();
});

self.addEventListener('activate', (event) => {
  // Tomar control inmediato
  event.waitUntil(self.clients.claim());
});

// No interceptamos fetch - dejamos que el navegador maneje todo normalmente
// Esto evita problemas de cache y permite que la app funcione online normalmente

// Manejo de notificaciones push (para p9o3 futuro)
self.addEventListener('push', (event) => {
  if (!event.data) return;

  const data = event.data.json();
  const title = data.title || 'Factory';
  const options = {
    body: data.body || 'Nueva notificación',
    icon: '/icon-192.png',
    badge: '/icon-192.png',
    vibrate: [200, 100, 200],
    tag: data.tag || 'factory-notification',
    renotify: true,
    data: data.url ? { url: data.url } : undefined
  };

  event.waitUntil(self.registration.showNotification(title, options));
});

self.addEventListener('notificationclick', (event) => {
  event.notification.close();

  const url = event.notification.data?.url || '/';
  event.waitUntil(
    self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((clients) => {
      // Si ya hay una ventana abierta, enfocarla
      for (const client of clients) {
        if (client.url.includes(self.location.origin) && 'focus' in client) {
          return client.focus();
        }
      }
      // Sino, abrir nueva
      return self.clients.openWindow(url);
    })
  );
});