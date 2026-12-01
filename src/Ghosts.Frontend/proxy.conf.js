// ng serve forwards the API's paths to the API, so src/assets/config.json can keep a relative apiUrl
// (as nginx serves it in the container). GHOSTS_API_PROXY_TARGET moves the API off its default port.
// GHOSTS_BASE_PATH (e.g. /ghosts) serves the app under that path (start.js); the prefix is kept on the way to the API,
// which runs with the same PathBase.
const target = process.env.GHOSTS_API_PROXY_TARGET || 'http://localhost:5000';
const base = (process.env.GHOSTS_BASE_PATH || '').trim().replace(/^\/+|\/+$/g, '');
const prefix = base ? `/${base}` : '';

module.exports = {
  // REST and the SignalR hubs (/api/hubs/...). The Host header is kept (no changeOrigin), so Keycloak sign-in's
  // /api/auth/callback is built on the UI's origin, where the session cookie lives.
  [`${prefix}/api`]: { target, ws: true },
  // Status (StatusService) and the footer's Swagger link
  [`${prefix}/server`]: { target, changeOrigin: true },
  [`${prefix}/swagger`]: { target, changeOrigin: true },
};
