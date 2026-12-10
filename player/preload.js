const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('api', {
  search: (q, next) => ipcRenderer.invoke('search', q, next),
  play: (id, start) => ipcRenderer.invoke('play', id, start),
  cmd: (name, arg) => ipcRenderer.invoke('cmd', name, arg),
  compact: on => ipcRenderer.invoke('compact', on),
  ontop: on => ipcRenderer.invoke('ontop', on),
  onState: cb => ipcRenderer.on('state', (_e, s) => cb(s)),
  onKey: cb => ipcRenderer.on('key', (_e, k) => cb(k))
});
