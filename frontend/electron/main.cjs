'use strict';

const fs = require('node:fs');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const {
  app,
  BrowserWindow,
  dialog,
  ipcMain,
  net,
  protocol,
  safeStorage,
  shell,
} = require('electron');
const { autoUpdater } = require('electron-updater');
const { isSameSite, resolveApiOrigin } = require('./api-origin.cjs');
const { SessionCookieStore } = require('./session-cookie.cjs');

const APP_SCHEME = 'app';
const WINDOW_ICONS = { darwin: 'icon.icns', win32: 'icon.ico' };
const DOWNLOAD_PAGE = 'https://github.com/Caio-Mizohata/Controle-Gastos-Notion/releases/latest';
const APP_ORIGIN = `${APP_SCHEME}://controle-gastos`;
const DEV_URL = (process.env.ELECTRON_RENDERER_URL || '').replace(/\/+$/, '');
const BROWSER_DIR = path.resolve(__dirname, '../dist/frontend/browser');

const CONTENT_SECURITY_POLICY = [
  "default-src 'self'",
  "script-src 'self'",
  "connect-src 'self'",
  "img-src 'self' data:",
  // Angular adds component styles as <style> elements.
  "style-src 'self' 'unsafe-inline'",
  "object-src 'none'",
  "base-uri 'self'",
  "form-action 'self'",
  "frame-ancestors 'none'",
].join('; ');

let apiOrigin;
let sessionCookie;

const HOP_BY_HOP_HEADERS = new Set([
  'connection',
  'content-length',
  'cookie',
  'host',
  'keep-alive',
  'origin',
  'referer',
  'transfer-encoding',
]);

protocol.registerSchemesAsPrivileged([
  {
    scheme: APP_SCHEME,
    privileges: {
      standard: true,
      secure: true,
      supportFetchAPI: true,
      corsEnabled: true,
    },
  },
]);

function resolveStaticFile(pathname) {
  let decoded;
  try {
    decoded = decodeURIComponent(pathname);
  } catch {
    return null;
  }

  const relative = decoded.replace(/^\/+/, '') || 'index.html';
  const candidate = path.resolve(BROWSER_DIR, relative);

  if (candidate !== BROWSER_DIR && !candidate.startsWith(BROWSER_DIR + path.sep)) {
    return null;
  }

  if (fs.existsSync(candidate) && fs.statSync(candidate).isFile()) {
    return candidate;
  }

  if (!path.extname(candidate)) {
    const indexPath = path.join(BROWSER_DIR, 'index.html');
    return fs.existsSync(indexPath) ? indexPath : null;
  }

  return null;
}

async function proxyApiRequest(request, reqUrl) {
  const targetUrl = `${apiOrigin}${reqUrl.pathname}${reqUrl.search}`;
  const headers = new Headers();

  for (const [key, value] of request.headers.entries()) {
    if (!HOP_BY_HOP_HEADERS.has(key.toLowerCase())) {
      headers.set(key, value);
    }
  }

  const sentCookie = sessionCookie.header();
  if (sentCookie) {
    headers.set('Cookie', sentCookie);
  }

  const init = {
    method: request.method,
    headers,
    // The cookie is handled here; it must not enter the browser session or follow a redirect.
    credentials: 'omit',
    redirect: 'error',
  };

  if (request.method !== 'GET' && request.method !== 'HEAD') {
    const body = await request.arrayBuffer();
    if (body.byteLength > 0) {
      init.body = body;
    }
  }

  try {
    const response = await net.fetch(targetUrl, init);
    await sessionCookie.update(response.headers.getSetCookie(), sentCookie);

    const responseHeaders = new Headers(response.headers);
    for (const name of ['set-cookie', 'content-encoding', 'content-length']) {
      responseHeaders.delete(name);
    }
    return new Response(response.status === 204 ? null : response.body, {
      status: response.status,
      headers: responseHeaders,
    });
  } catch {
    return Response.error();
  }
}

function registerAppProtocol() {
  protocol.handle(APP_SCHEME, async (request) => {
    const reqUrl = new URL(request.url);

    if (reqUrl.pathname === '/api' || reqUrl.pathname.startsWith('/api/')) {
      return proxyApiRequest(request, reqUrl);
    }

    const filePath = resolveStaticFile(reqUrl.pathname);
    if (!filePath) {
      return new Response('Not found', { status: 404 });
    }

    const file = await net.fetch(pathToFileURL(filePath).toString());
    const headers = new Headers(file.headers);
    headers.set('Content-Security-Policy', CONTENT_SECURITY_POLICY);
    headers.set('X-Content-Type-Options', 'nosniff');
    headers.set('Referrer-Policy', 'no-referrer');
    return new Response(file.body, { status: file.status, headers });
  });
}

function createWindow() {
  const win = new BrowserWindow({
    width: 1280,
    height: 800,
    minWidth: 960,
    minHeight: 640,
    icon: path.join(__dirname, WINDOW_ICONS[process.platform] ?? 'icon.png'),
    title: 'Controle de Gastos',
    autoHideMenuBar: true,
    webPreferences: {
      preload: path.join(__dirname, 'preload.cjs'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
    },
  });

  win.on('page-title-updated', (event) => {
    event.preventDefault();
  });

  win.webContents.setWindowOpenHandler(({ url }) => {
    if (/^https?:\/\//i.test(url)) {
      shell.openExternal(url);
    }
    return { action: 'deny' };
  });

  win.webContents.on('will-navigate', (event, url) => {
    if (!isSameSite(url, DEV_URL || APP_ORIGIN)) {
      event.preventDefault();
    }
  });

  if (DEV_URL) {
    win.loadURL(DEV_URL);
  } else {
    win.loadURL(`${APP_ORIGIN}/`);
  }
}

function registerUpdateHandlers() {
  autoUpdater.autoDownload = false;
  // macOS only installs updates signed with an Apple certificate, which this app does not have.
  const manual = process.platform === 'darwin';
  // On Linux installing asks for the admin password, so it only happens when the user asks.
  autoUpdater.autoInstallOnAppQuit = process.platform === 'win32';

  const sendStatus = (payload) => {
    for (const win of BrowserWindow.getAllWindows()) {
      if (!win.isDestroyed()) {
        win.webContents.send('desktop:update-status', payload);
      }
    }
  };

  autoUpdater.on('checking-for-update', () => sendStatus({ state: 'checking' }));
  autoUpdater.on('update-available', (info) =>
    sendStatus({ state: 'available', version: info.version, manual }),
  );
  autoUpdater.on('update-not-available', (info) =>
    sendStatus({ state: 'not-available', version: info.version }),
  );
  autoUpdater.on('download-progress', (progress) =>
    sendStatus({ state: 'downloading', percent: Math.round(progress.percent) }),
  );
  autoUpdater.on('update-downloaded', (info) =>
    sendStatus({ state: 'downloaded', version: info.version }),
  );
  autoUpdater.on('error', (error) =>
    sendStatus({ state: 'error', message: error?.message || 'Erro ao verificar atualizações.' }),
  );

  ipcMain.handle('desktop:get-version', () => app.getVersion());

  ipcMain.handle('desktop:check-updates', async () => {
    if (!app.isPackaged) {
      return {
        ok: false,
        message: 'Atualizações automáticas funcionam apenas no app instalado.',
      };
    }

    try {
      await autoUpdater.checkForUpdates();
      return { ok: true };
    } catch (error) {
      return {
        ok: false,
        message: error?.message || 'Não foi possível verificar atualizações.',
      };
    }
  });

  ipcMain.handle('desktop:download-update', async () => {
    try {
      if (manual) {
        await shell.openExternal(DOWNLOAD_PAGE);
        return { ok: true };
      }
      await autoUpdater.downloadUpdate();
      return { ok: true };
    } catch (error) {
      return {
        ok: false,
        message: error?.message || 'Não foi possível baixar a atualização.',
      };
    }
  });

  ipcMain.handle('desktop:install-update', () => {
    autoUpdater.quitAndInstall();
  });
}

function createSessionCookieStore() {
  return new SessionCookieStore({
    file: path.join(app.getPath('userData'), 'session.bin'),
    apiOrigin,
    encryption: {
      isAvailable: async () =>
        (await safeStorage.isAsyncEncryptionAvailable()) &&
        // On Linux without a keyring, Electron "encrypts" with a fixed key.
        !(
          process.platform === 'linux' &&
          safeStorage.getSelectedStorageBackend() === 'basic_text'
        ),
      encrypt: (text) => safeStorage.encryptStringAsync(text),
      decrypt: async (data) => (await safeStorage.decryptStringAsync(data)).result,
    },
  });
}

app.whenReady().then(async () => {
  if (!DEV_URL) {
    try {
      apiOrigin = resolveApiOrigin(process.env.CONTROLE_GASTOS_API_URL);
    } catch (error) {
      dialog.showErrorBox('Controle de Gastos', error.message);
      app.quit();
      return;
    }
    sessionCookie = createSessionCookieStore();
    await sessionCookie.load();
    registerAppProtocol();
  }
  registerUpdateHandlers();
  createWindow();

  app.on('activate', () => {
    if (BrowserWindow.getAllWindows().length === 0) {
      createWindow();
    }
  });
});

app.on('window-all-closed', () => {
  if (process.platform !== 'darwin') {
    app.quit();
  }
});
