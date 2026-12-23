'use strict';

const fs = require('node:fs');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const { app, BrowserWindow, ipcMain, net, protocol, shell } = require('electron');
const { autoUpdater } = require('electron-updater');

const APP_SCHEME = 'app';
const APP_ORIGIN = `${APP_SCHEME}://controle-gastos`;
const API_ORIGIN = (process.env.CONTROLE_GASTOS_API_URL || 'http://localhost:5130').replace(
  /\/+$/,
  '',
);
const DEV_URL = (process.env.ELECTRON_RENDERER_URL || '').replace(/\/+$/, '');
const BROWSER_DIR = path.resolve(__dirname, '../dist/frontend/browser');

const HOP_BY_HOP_HEADERS = new Set([
  'connection',
  'content-length',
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
  const targetUrl = `${API_ORIGIN}${reqUrl.pathname}${reqUrl.search}`;
  const headers = new Headers();

  for (const [key, value] of request.headers.entries()) {
    if (!HOP_BY_HOP_HEADERS.has(key.toLowerCase())) {
      headers.set(key, value);
    }
  }

  const init = {
    method: request.method,
    headers,
  };

  if (request.method !== 'GET' && request.method !== 'HEAD') {
    const body = await request.arrayBuffer();
    if (body.byteLength > 0) {
      init.body = body;
    }
  }

  try {
    return await net.fetch(targetUrl, init);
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

    return net.fetch(pathToFileURL(filePath).toString());
  });
}

function createWindow() {
  const win = new BrowserWindow({
    width: 1280,
    height: 800,
    minWidth: 960,
    minHeight: 640,
    icon: path.join(__dirname, process.platform === 'darwin' ? 'icon.icns' : 'icon.ico'),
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
    const allowedOrigin = DEV_URL || APP_ORIGIN;
    if (!url.startsWith(allowedOrigin)) {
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
  autoUpdater.autoInstallOnAppQuit = true;

  const sendStatus = (payload) => {
    for (const win of BrowserWindow.getAllWindows()) {
      if (!win.isDestroyed()) {
        win.webContents.send('desktop:update-status', payload);
      }
    }
  };

  autoUpdater.on('checking-for-update', () => sendStatus({ state: 'checking' }));
  autoUpdater.on('update-available', (info) =>
    sendStatus({ state: 'available', version: info.version }),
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

app.whenReady().then(() => {
  if (!DEV_URL) {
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
