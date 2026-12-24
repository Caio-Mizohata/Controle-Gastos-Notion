'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const { afterEach, beforeEach, test } = require('node:test');
const { isSameSite, resolveApiOrigin } = require('../api-origin.cjs');
const { SessionCookieStore, parseSessionCookie } = require('../session-cookie.cjs');

const FUTURE = 'expires=Fri, 01 Jan 2100 00:00:00 GMT';
const flip = (data) => Buffer.from(data).map((byte) => byte ^ 0xff);

let dir;
let file;
const createStore = (options = {}) =>
  new SessionCookieStore({
    file,
    apiOrigin: 'https://api.exemplo',
    encryption: {
      isAvailable: async () => true,
      encrypt: async (text) => flip(text),
      decrypt: async (data) => flip(data).toString(),
    },
    ...options,
  });

beforeEach(async () => {
  dir = await fs.mkdtemp(path.join(os.tmpdir(), 'cg-session-'));
  file = path.join(dir, 'session.bin');
});
afterEach(() => fs.rm(dir, { recursive: true, force: true }));

test('parses only the session cookie and treats an expired one as cleared', () => {
  assert.equal(parseSessionCookie(['outro=1; path=/']), undefined);
  assert.equal(parseSessionCookie([`__Host-cg_session=abc; ${FUTURE}; httponly`]).value, 'abc');
  assert.equal(
    parseSessionCookie(['cg_session=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/']),
    null,
  );
});

test('restores the session after a restart, encrypted on disk', async () => {
  const store = createStore();
  await store.update([`__Host-cg_session=abc; ${FUTURE}`], null);
  assert.ok(!(await fs.readFile(file)).includes('abc'));

  const restarted = createStore();
  await restarted.load();
  assert.equal(restarted.header(), '__Host-cg_session=abc');
});

test('logout removes the session from memory and disk', async () => {
  const store = createStore();
  await store.update([`cg_session=abc; ${FUTURE}`], null);
  await store.update(['cg_session=; expires=Thu, 01 Jan 1970 00:00:00 GMT'], 'cg_session=abc');
  assert.equal(store.header(), null);
  await assert.rejects(fs.access(file));
});

test('discards the session when the API address changes', async () => {
  await createStore().update([`cg_session=abc; ${FUTURE}`], null);
  const other = createStore({ apiOrigin: 'https://outra.exemplo' });
  await other.load();
  assert.equal(other.header(), null);
  await assert.rejects(fs.access(file));
});

test('keeps the session only in memory without system encryption', async () => {
  const store = createStore({ encryption: { isAvailable: async () => false } });
  await store.update([`cg_session=abc; ${FUTURE}`], null);
  assert.equal(store.header(), 'cg_session=abc');
  await assert.rejects(fs.access(file));
});

test('a late answer for the previous user does not replace the current session', async () => {
  const store = createStore();
  await store.update([`cg_session=ana; ${FUTURE}`], null);
  await store.update([`cg_session=bia; ${FUTURE}`], 'cg_session=ana');
  await store.update([`cg_session=ana2; ${FUTURE}`], 'cg_session=ana');
  assert.equal(store.header(), 'cg_session=bia');
});

test('requires HTTPS outside this computer', () => {
  assert.equal(resolveApiOrigin(undefined), 'http://localhost:5130');
  assert.equal(resolveApiOrigin('https://api.exemplo/'), 'https://api.exemplo');
  assert.throws(() => resolveApiOrigin('http://192.168.0.10:5130'), /HTTPS/);
  assert.throws(() => resolveApiOrigin('http://localhost.exemplo.com'), /HTTPS/);
  assert.throws(() => resolveApiOrigin('file:///c:/x'), /HTTPS/);
});

test('compares the whole host when navigating', () => {
  assert.ok(isSameSite('app://controle-gastos/login', 'app://controle-gastos'));
  assert.ok(!isSameSite('app://controle-gastos.exemplo/', 'app://controle-gastos'));
  assert.ok(!isSameSite('http://localhost:42000/', 'http://localhost:4200'));
});
