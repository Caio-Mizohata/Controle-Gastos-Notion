'use strict';

const fs = require('node:fs/promises');

const SESSION_COOKIE = /^(?:__Host-)?cg_session$/;

/** Reads the session out of `Set-Cookie`: a cookie, `null` when it was cleared, `undefined` when absent. */
function parseSessionCookie(setCookies, now = Date.now()) {
  for (const header of setCookies) {
    const [pair, ...attributes] = header.split(';').map((part) => part.trim());
    const separator = pair.indexOf('=');
    const name = pair.slice(0, separator);
    if (separator < 1 || !SESSION_COOKIE.test(name)) continue;

    const value = pair.slice(separator + 1);
    const expiresAttribute = attributes.find((item) => /^expires=/i.test(item));
    const expiresAt = expiresAttribute ? Date.parse(expiresAttribute.slice(8)) : null;
    if (!value || (expiresAt !== null && !(expiresAt > now))) return null;
    return { name, value, expiresAt };
  }
  return undefined;
}

/**
 * Keeps the session cookie in the main process, out of the renderer's reach, and
 * encrypted on disk. Without system encryption it lives only in memory.
 */
class SessionCookieStore {
  constructor({ file, apiOrigin, encryption }) {
    this._file = file;
    this._apiOrigin = apiOrigin;
    this._encryption = encryption;
    this._cookie = null;
    this._writing = Promise.resolve();
  }

  async load() {
    try {
      const encrypted = await fs.readFile(this._file);
      const { apiOrigin, cookie } = JSON.parse(await this._encryption.decrypt(encrypted));
      // A session belongs to the server that issued it.
      if (apiOrigin === this._apiOrigin) {
        this._cookie = cookie;
      } else {
        await fs.rm(this._file, { force: true });
      }
    } catch {
      // No saved session, or one that this system user can no longer decrypt.
      this._cookie = null;
    }
  }

  header() {
    if (this._cookie?.expiresAt && this._cookie.expiresAt <= Date.now()) {
      this._cookie = null;
    }
    return this._cookie ? `${this._cookie.name}=${this._cookie.value}` : null;
  }

  /** `sentHeader` is what the request carried: a late answer must not replace a newer session. */
  update(setCookies, sentHeader) {
    const cookie = parseSessionCookie(setCookies);
    if (cookie === undefined || sentHeader !== this.header()) return this._writing;

    this._cookie = cookie;
    this._writing = this._writing.then(() => this._save(cookie)).catch(() => undefined);
    return this._writing;
  }

  async _save(cookie) {
    if (!cookie || !(await this._encryption.isAvailable())) {
      await fs.rm(this._file, { force: true });
      return;
    }
    const content = JSON.stringify({ apiOrigin: this._apiOrigin, cookie });
    await fs.writeFile(this._file, await this._encryption.encrypt(content));
  }
}

module.exports = { SessionCookieStore, parseSessionCookie };
