const { app, BrowserWindow, ipcMain, net, globalShortcut, Menu, shell } = require('electron');
const path = require('path');
const yt = require('./yt');

app.commandLine.appendSwitch('autoplay-policy', 'no-user-gesture-required');
app.setAppUserModelId('local.memo.soriplayer');

const SELFTEST = process.argv.includes('--selftest');
if (!SELFTEST && !app.requestSingleInstanceLock()) app.quit();

let win = null, player = null, cur = null, want = { vol: 70, rate: 1 }, timer = null;
const FULL = { w: 460, h: 560 }, COMPACT = { w: 460, h: 122 };

function createWindows() {
  Menu.setApplicationMenu(null);
  win = new BrowserWindow({
    width: FULL.w, height: FULL.h, minWidth: 300, minHeight: 80,
    title: '메모', icon: path.join(__dirname, 'build', 'icon.png'),
    backgroundColor: '#fafafa', show: !SELFTEST,
    webPreferences: { preload: path.join(__dirname, 'preload.js'), contextIsolation: true, sandbox: true }
  });
  win.loadFile(path.join(__dirname, 'ui.html'));
  win.on('page-title-updated', e => e.preventDefault());
  win.webContents.setWindowOpenHandler(({ url }) => { if (/^https:\/\//.test(url)) shell.openExternal(url); return { action: 'deny' }; });
  win.on('closed', () => { win = null; if (player && !player.isDestroyed()) player.destroy(); app.quit(); });

  // Hidden window that actually plays YouTube. Small size => YouTube picks a low video quality (saves data).
  player = new BrowserWindow({
    width: 320, height: 240, show: false, skipTaskbar: true,
    webPreferences: { partition: 'persist:yt', backgroundThrottling: false, contextIsolation: true, sandbox: true }
  });
  player.webContents.setAudioMuted(false);
  player.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  player.webContents.on('render-process-gone', () => send('state', { error: '재생기가 멈췄어요. 다시 눌러 주세요.' }));
}

const send = (ch, data) => { if (win && !win.isDestroyed()) win.webContents.send(ch, data); };
const run = js => player && !player.isDestroyed() ? player.webContents.executeJavaScript(js, true).catch(() => null) : Promise.resolve(null);

// Runs inside the YouTube page each tick: keeps volume/speed, mutes & skips ads where YouTube allows, reports state.
const tickJS = (w, id) => `(() => {
  const p = document.getElementById('movie_player'), v = document.querySelector('video');
  if (!p || !v || !p.getCurrentTime) return { loading: true };
  const urlId = new URL(location.href).searchParams.get('v');
  if (urlId && urlId !== ${JSON.stringify(id)}) { try { p.pauseVideo(); } catch(e){} return { moved: true }; }
  const ad = p.classList.contains('ad-showing');
  let err = null;
  try { const ps = p.getPlayerResponse && p.getPlayerResponse().playabilityStatus;
        if (ps && ps.status && ps.status !== 'OK') err = ps.reason || ps.status; } catch(e){}
  if (ad) {
    if (!v.muted) v.muted = true;
    const b = document.querySelector('.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern');
    if (b) b.click();
  } else {
    if (v.muted && ${w.vol} > 0) { v.muted = false; try { p.unMute(); } catch(e){} }
    try { if (p.getVolume() !== ${w.vol}) p.setVolume(${w.vol}); } catch(e){}
    try { if (p.getPlaybackRate() !== ${w.rate}) p.setPlaybackRate(${w.rate}); } catch(e){}
  }
  const st = p.getPlayerState ? p.getPlayerState() : -1;
  if (st === 0) { try { p.pauseVideo(); } catch(e){} }
  return { t: p.getCurrentTime(), d: p.getDuration(), playing: !v.paused, ad, ended: st === 0, err };
})()`;

function startTicker() {
  clearInterval(timer);
  timer = setInterval(async () => {
    if (!cur) return;
    const s = await run(tickJS(want, cur.id));
    if (s) send('state', { id: cur.id, ...s });
  }, 500);
}

ipcMain.handle('search', async (_e, q, next) => {
  try { return await yt.search(q, next, net.fetch); }
  catch (e) { return { error: String(e && e.message || e) }; }
});

ipcMain.handle('play', async (_e, id, start) => {
  cur = { id };
  const url = 'https://www.youtube.com/watch?v=' + encodeURIComponent(id) + (start > 0 ? '&t=' + Math.floor(start) + 's' : '');
  try { await player.loadURL(url); } catch (e) { /* aborted redirects are fine */ }
  startTicker();
  return true;
});

ipcMain.handle('cmd', async (_e, name, arg) => {
  const P = `document.getElementById('movie_player')`;
  switch (name) {
    case 'toggle': return run(`(() => { const p=${P}, v=document.querySelector('video'); if(!p||!v) return; v.paused ? p.playVideo() : p.pauseVideo(); })()`);
    case 'pause': return run(`(() => { const p=${P}; if(p&&p.pauseVideo) p.pauseVideo(); })()`);
    case 'play': return run(`(() => { const p=${P}; if(p&&p.playVideo) p.playVideo(); })()`);
    case 'seek': return run(`(() => { const p=${P}; if(p&&p.seekTo) p.seekTo(${+arg || 0}, true); })()`);
    case 'skip': return run(`(() => { const p=${P}; if(p&&p.seekTo) p.seekTo(Math.max(0, p.getCurrentTime() + (${+arg || 0})), true); })()`);
    case 'vol': want.vol = Math.max(0, Math.min(100, Math.round(+arg))); return true;
    case 'rate': want.rate = +arg || 1; return true;
    case 'stop': cur = null; clearInterval(timer); return player.loadURL('about:blank').catch(() => null);
  }
});

ipcMain.handle('compact', (_e, on) => {
  if (!win) return;
  const [w] = win.getSize();
  if (on) win.setSize(w, COMPACT.h); else win.setSize(w, FULL.h);
});
ipcMain.handle('ontop', (_e, on) => { if (win) win.setAlwaysOnTop(!!on); });

app.on('second-instance', () => { if (win) { if (win.isMinimized()) win.restore(); win.focus(); } });

app.whenReady().then(async () => {
  createWindows();
  globalShortcut.register('MediaPlayPause', () => send('key', 'toggle'));

  if (SELFTEST) {
    const log = (...a) => console.log('[selftest]', ...a);
    try {
      const r = await yt.search('팟캐스트', null, net.fetch);
      log('search results:', r.items.length, 'next:', !!r.next);
      r.items.slice(0, 5).forEach(v => log('  -', v.id, v.dur, v.title, '/', v.author));
      if (r.next) { const r2 = await yt.search('', r.next, net.fetch); log('page2 results:', r2.items.length); }
      const pick = r.items.find(v => v.dur > 300) || r.items[0];
      if (pick) {
        cur = { id: pick.id };
        try { await player.loadURL('https://www.youtube.com/watch?v=' + pick.id); } catch (e) {}
        want.rate = 1.5;
        let last = null;
        for (let i = 0; i < 40; i++) {
          await new Promise(r => setTimeout(r, 1000));
          last = await run(tickJS(want, cur.id));
          if (i % 5 === 4) log('state', i + 1 + 's', JSON.stringify(last));
        }
        const rate = await run(`document.getElementById('movie_player').getPlaybackRate()`);
        log('final rate', rate, 'PLAYBACK', last && last.t > 3 ? 'OK' : 'NOT CONFIRMED');
      }
    } catch (e) { log('ERROR', e && e.stack || e); }
    app.exit(0);
  }
});

app.on('will-quit', () => globalShortcut.unregisterAll());
