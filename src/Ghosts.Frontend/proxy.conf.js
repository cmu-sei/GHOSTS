// ng serve forwards the API's paths to the API, so src/assets/config.json can keep a relative apiUrl
// (as nginx serves it in the container). GHOSTS_API_PROXY_TARGET moves the API off its default port.
const target = process.env.GHOSTS_API_PROXY_TARGET || 'http://localhost:5000';

module.exports = {
  // REST and the SignalR hubs (/api/hubs/...). The Host header is kept (no changeOrigin), so Keycloak sign-in's
  // /api/auth/callback is built on the UI's origin, where the session cookie lives.
  '/api': { target, ws: true },
  // Status (StatusService) and the footer's Swagger link
  '/server': { target, changeOrigin: true },
  '/swagger': { target, changeOrigin: true },
};
