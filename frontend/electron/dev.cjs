'use strict';

const { spawn } = require('node:child_process');
const path = require('node:path');
const electronPath = require('electron');

const DEV_URL = 'http://localhost:4200';
const FRONTEND_DIR = path.resolve(__dirname, '..');
const isWin = process.platform === 'win32';

function killTree(child) {
  if (!child || child.killed || !child.pid) return;
  if (isWin) {
    spawn('taskkill', ['/pid', String(child.pid), '/T', '/F'], { stdio: 'ignore' });
  } else {
    child.kill('SIGTERM');
  }
}

async function waitForServer(url, timeoutMs = 60_000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    try {
      const res = await fetch(url);
      if (res.ok) return;
    } catch {
      // server still starting
    }
    await new Promise((r) => setTimeout(r, 500));
  }
  throw new Error(`Servidor Angular não respondeu em ${url} após ${timeoutMs / 1000}s.`);
}

async function main() {
  const ngServe = spawn(isWin ? 'npm.cmd' : 'npm', ['start'], {
    cwd: FRONTEND_DIR,
    stdio: 'inherit',
  });

  const cleanup = () => killTree(ngServe);
  process.on('SIGINT', cleanup);
  process.on('SIGTERM', cleanup);

  try {
    await waitForServer(DEV_URL);
  } catch (err) {
    console.error(err.message);
    cleanup();
    process.exit(1);
  }

  const electron = spawn(electronPath, ['.'], {
    cwd: FRONTEND_DIR,
    stdio: 'inherit',
    env: { ...process.env, ELECTRON_RENDERER_URL: DEV_URL },
  });

  electron.on('close', (code) => {
    cleanup();
    process.exit(code ?? 0);
  });
}

main();
