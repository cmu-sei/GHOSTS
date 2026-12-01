/**
 * Every address the UI requests is relative to the page's <base href>, the one place GHOSTS's root path lives
 * (/ at build time; /ghosts/ when the image runs with APP_BASEHREF=/ghosts). These turn such a path into the full
 * address. A path must not start with "/": "api/me" becomes "/ghosts/api/me". An absolute address is kept as it is.
 */
export function resolveAddress(path: string, base: string = document.baseURI): string {
  return new URL(path, base).toString();
}

/** The same address for a WebSocket: http becomes ws and https wss. */
export function webSocketAddress(path: string, base: string = document.baseURI): string {
  const url = new URL(path, base);
  url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
  return url.toString();
}

/** A path inside the app (/scenarios/3) as an address under the base: /ghosts/scenarios/3. */
export function appAddress(appPath: string, base: string = document.baseURI): string {
  return resolveAddress(appPath.replace(/^\/+/, ''), base);
}

/** Where the browser is, as a path inside the app (/scenarios/3?tab=a), without the base's prefix. */
export function currentAppPath(href: string = location.href, base: string = document.baseURI): string {
  const prefix = new URL(base).pathname.replace(/\/$/, '');
  const here = new URL(href);
  const path = here.pathname.startsWith(prefix + '/') || here.pathname === prefix ? here.pathname.slice(prefix.length) : here.pathname;
  return (path || '/') + here.search;
}

/** The folder an address is in: the API's root from its api address (…/ghosts/api → …/ghosts/). */
export function parentAddress(address: string): string {
  return new URL('./', address.replace(/\/+$/, '')).toString();
}
