const { contextBridge, ipcRenderer } = require('electron');
contextBridge.exposeInMainWorld('launcher', {
  request: (op, args) => ipcRenderer.invoke('request', op, args),
  chooseFile: kind => ipcRenderer.invoke('choose-file', kind),
  getBackground: () => ipcRenderer.invoke('get-background'),
  chooseBackground: () => ipcRenderer.invoke('choose-background'),
  clearBackground: () => ipcRenderer.invoke('clear-background'),
  checkUpdates: () => ipcRenderer.invoke('check-updates'),
  cancel: () => ipcRenderer.invoke('cancel'),
  openLink: url => ipcRenderer.invoke('open-link', url),
  onProgress: callback => { const listener = (_event, value) => callback(value); ipcRenderer.on('progress', listener);
    return () => ipcRenderer.removeListener('progress', listener); }
});
