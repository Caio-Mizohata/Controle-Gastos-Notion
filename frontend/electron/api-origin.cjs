'use strict';

const LOOPBACK_HOSTS = new Set(['localhost', '127.0.0.1', '[::1]']);

/** Passwords and the session travel to this address, so plain HTTP is only for this computer. */
function resolveApiOrigin(value) {
  let url;
  try {
    url = new URL(value || 'http://localhost:5130');
  } catch {
    throw new Error('CONTROLE_GASTOS_API_URL não é um endereço válido.');
  }
  if (url.protocol !== 'https:' && !(url.protocol === 'http:' && LOOPBACK_HOSTS.has(url.hostname))) {
    throw new Error('CONTROLE_GASTOS_API_URL deve usar HTTPS (HTTP só é aceito neste computador).');
  }
  return url.href.replace(/\/+$/, '');
}

/** `URL.origin` is "null" for custom schemes such as app://. */
function isSameSite(url, allowed) {
  try {
    const a = new URL(url);
    const b = new URL(allowed);
    return a.protocol === b.protocol && a.host === b.host;
  } catch {
    return false;
  }
}

module.exports = { resolveApiOrigin, isSameSite };
