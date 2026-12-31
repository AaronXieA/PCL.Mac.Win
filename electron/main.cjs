const { app, BrowserWindow, ipcMain, dialog, shell, nativeImage } = require('electron');
const fs = require('node:fs/promises');
const { spawn } = require('node:child_process');
const path = require('node:path');
const readline = require('node:readline');
const { autoUpdater } = require('electron-updater');

const allowed = new Set(['state','saveSettings','versions','loaderVersions','install','javaList','javaFind','javaInstall',
  'msBegin','msComplete','msLogout','yggBegin','yggSelect','yggLogout','launch','caps','cape','skin','search',
  'modVersions','modInstall','modList','modToggle','checkMods','applyMods','undoMods','import','export']);
const jobs = new Set();
let window, device, yggSession, updateReady = false;
const selectedFiles = new Set();
const backend = app.isPackaged ? path.join(process.resourcesPath, 'backend', 'PCL.Windows.Backend.exe')
  : path.join(__dirname, '..', 'artifacts', 'backend', 'PCL.Windows.Backend.exe');

function callBackend(op, args = {}) {
  return new Promise((resolve, reject) => {
    const child = spawn(backend, [], { windowsHide: true, stdio: ['pipe','pipe','pipe'] });
    jobs.add(child);
    const lines = readline.createInterface({ input: child.stdout });
    const errors = readline.createInterface({ input: child.stderr });
    let answered = false;
    errors.on('line', line => {
      try { const msg = JSON.parse(line); if (msg.progress) window?.webContents.send('progress', msg.progress); } catch {}
    });
    lines.on('line', line => {
      if (answered) return;
      try {
        const msg = JSON.parse(line); answered = true;
        if (msg.ok) resolve(msg.result); else reject(new Error(msg.error || '操作失败'));
        child.stdin.end();
      } catch { reject(new Error('后端响应格式错误')); }
    });
    child.on('error', err => { jobs.delete(child); reject(err); });
    child.on('close', code => { jobs.delete(child); if (!answered) reject(new Error('后端已退出，代码 ' + code)); });
    child.stdin.on('error', () => {});
    child.stdin.write(JSON.stringify({ ...args, op }) + '\n');
  });
}
function trusted(event) {
  if (!window || event.sender !== window.webContents || event.senderFrame !== window.webContents.mainFrame)
    throw new Error('无效的请求来源');
}
ipcMain.handle('request', async (event, op, args = {}) => {
  trusted(event);
  if (!allowed.has(op) || !args || typeof args !== 'object' || Array.isArray(args)) throw new Error('无效操作');
  if (op === 'msBegin') {
    device = await callBackend(op);
    return { code: device.code, verificationUri: device.verificationUri };
  }
  if (op === 'msComplete') {
    if (!device) throw new Error('请先获取验证码');
    try { return await callBackend(op, { code: device }); } finally { device = null; }
  }
  if (op === 'yggBegin') {
    yggSession = await callBackend(op, args);
    return yggSession.profiles;
  }
  if (op === 'yggSelect') {
    if (!yggSession || !yggSession.profiles.some(p => p.id === args.profile?.id)) throw new Error('请选择角色');
    try { return await callBackend(op, { ...yggSession, profile: args.profile }); } finally { yggSession = null; }
  }
  if (['skin','import','export'].includes(op) && !selectedFiles.has(args.file)) throw new Error('请先选择文件');
  return callBackend(op, args);
});
ipcMain.handle('choose-file', async (event, kind) => {
  trusted(event);
  const filters = { skin: [{ name: 'PNG', extensions: ['png'] }], import: [{ name: '整合包', extensions: ['mrpack','zip'] }],
    java: [{ name: 'Java', extensions: ['exe'] }], export: [{ name: '整合包', extensions: ['mrpack','zip'] }] };
  if (!filters[kind]) throw new Error('无效文件类型');
  const result = kind === 'export' ? await dialog.showSaveDialog(window, { filters: filters[kind], defaultPath: 'pack.mrpack' })
    : await dialog.showOpenDialog(window, { properties: ['openFile'], filters: filters[kind] });
  const file = result.filePath || result.filePaths?.[0];
  if (result.canceled || !file) return null;
  selectedFiles.add(file); return file;
});
const backgroundPath = () => path.join(app.getPath('userData'), 'wallpaper.png');
ipcMain.handle('get-background', async event => {
  trusted(event);
  try { return 'data:image/png;base64,' + (await fs.readFile(backgroundPath())).toString('base64'); }
  catch (error) { if (error.code === 'ENOENT') return null; throw error; }
});
ipcMain.handle('choose-background', async event => {
  trusted(event);
  const choice = await dialog.showOpenDialog(window, { properties: ['openFile'],
    filters: [{ name: '图片', extensions: ['png','jpg','jpeg','webp','bmp'] }] });
  if (choice.canceled || !choice.filePaths[0]) return false;
  const file = choice.filePaths[0];
  if ((await fs.stat(file)).size > 20 * 1024 * 1024) throw new Error('图片不能超过 20 MB');
  let image = nativeImage.createFromPath(file);
  if (image.isEmpty()) throw new Error('无法读取图片');
  const size = image.getSize();
  if (size.width > 4096 || size.height > 4096) image = image.resize({
    ...(size.width >= size.height ? { width: 4096 } : { height: 4096 }), quality: 'good' });
  await fs.mkdir(app.getPath('userData'), { recursive: true });
  await fs.writeFile(backgroundPath(), image.toPNG());
  return true;
});
ipcMain.handle('clear-background', async event => {
  trusted(event); await fs.rm(backgroundPath(), { force: true });
});
ipcMain.handle('cancel', event => {
  trusted(event);
  for (const job of jobs) if (!job.stdin.destroyed && !job.stdin.writableEnded) job.stdin.write('cancel\n');
});
ipcMain.handle('open-link', async (event, link) => {
  trusted(event);
  const url = new URL(link);
  if (url.protocol !== 'https:' || !['microsoft.com','www.microsoft.com','www.minecraft.net','github.com'].includes(url.hostname))
    throw new Error('链接无效');
  await shell.openExternal(url.href);
});
ipcMain.handle('check-updates', async event => {
  trusted(event);
  if (!app.isPackaged) throw new Error('开发模式不检查安装包更新');
  const result = await autoUpdater.checkForUpdates();
  if (!result || result.updateInfo.version === app.getVersion()) await dialog.showMessageBox(window, { message: '当前已是最新版本。' });
});
ipcMain.handle('update-install', event => { trusted(event); if (updateReady) autoUpdater.quitAndInstall(); });
function createWindow() {
  window = new BrowserWindow({ width: 1080, height: 690, minWidth: 800, minHeight: 520, backgroundColor: '#c0def5',
    title: 'PCL.Mac.Win',
    ...(process.platform === 'win32' ? { titleBarStyle: 'hidden',
      titleBarOverlay: { color: '#1370f3', symbolColor: '#ffffff', height: 48 } } : {}),
    webPreferences: { preload: path.join(__dirname, 'preload.cjs'), contextIsolation: true,
      nodeIntegration: false, sandbox: true } });
  window.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  window.webContents.on('will-navigate', e => e.preventDefault());
  window.loadFile(path.join(__dirname, 'ui', 'index.html'));
}
app.whenReady().then(() => {
  createWindow();
  if (app.isPackaged) {
    autoUpdater.autoDownload = false;
    autoUpdater.on('error', err => console.error('Update:', err.message));
    autoUpdater.on('update-available', async info => {
      const answer = await dialog.showMessageBox(window, { type: 'info', buttons: ['下载更新','稍后'],
        message: '发现新版本 ' + info.version, detail: '下载完成后可安装并重启。' });
      if (answer.response === 0) autoUpdater.downloadUpdate().catch(err => dialog.showErrorBox('更新失败', err.message));
    });
    autoUpdater.on('update-downloaded', async () => {
      updateReady = true;
      const answer = await dialog.showMessageBox(window, { buttons: ['安装并重启','稍后'], message: '更新已下载。' });
      if (answer.response === 0) autoUpdater.quitAndInstall();
    });
    autoUpdater.checkForUpdates().catch(() => {});
  }
});
app.on('window-all-closed', () => app.quit());
