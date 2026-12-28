'use strict';

const { app, BrowserWindow } = require('electron');
const fs = require('node:fs');
const path = require('node:path');

const runtime = path.resolve(__dirname, '../../bin/compat/electron/profile');
fs.mkdirSync(runtime, { recursive: true });
app.setPath('userData', runtime);
app.setPath('sessionData', runtime);
app.setPath('crashDumps', runtime);
app.commandLine.appendSwitch('disable-background-networking');

app.whenReady().then(() => {
  const window = new BrowserWindow({
    width: 440, height: 450, minWidth: 380, minHeight: 420, useContentSize: true,
    backgroundColor: '#f7f9fd',
    webPreferences: {
      nodeIntegration: false, contextIsolation: true, sandbox: true,
      devTools: false, spellcheck: false, partition: 'local-preview'
    }
  });
  window.removeMenu();
  window.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  window.webContents.on('will-navigate', event => event.preventDefault());
  window.webContents.session.setPermissionRequestHandler((_contents, _permission, callback) => callback(false));
  window.webContents.session.webRequest.onBeforeRequest((request, done) => {
    done({ cancel: !request.url.startsWith('file:') });
  });
  window.loadFile(path.join(__dirname, 'index.html'), {
    query: { lang: process.argv.includes('--en') ? 'en' : 'zh-CN' }
  });
});

app.on('window-all-closed', () => app.quit());
