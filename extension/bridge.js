// window.api for the extension: same interface the UI uses in the desktop version.
// Sound plays in a minimized YouTube window (uses Chrome's own YouTube login).
(() => {
  const S = chrome.storage.session;
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  let unblocking = false, loadingTicks = 0, cur = null, want = { vol: 70, rate: 1, play: true }, timer = null, stateCb = () => {};

  async function ytTab() {
    const { ytTab } = await S.get('ytTab');
    if (!ytTab) return null;
    try { await chrome.tabs.get(ytTab); return ytTab; } catch (e) { return null; }
  }
  // one YouTube window only: calls are queued so two clicks can't open two windows
  let ytLock = Promise.resolve();
  function openYT(url) {
    const job = ytLock.then(() => openYTNow(url));
    ytLock = job.catch(() => {});
    return job;
  }
  async function openYTNow(url) {
    let t = await ytTab();
    if (t) { await chrome.tabs.update(t, { url, muted: false }); return t; }
    // Small window in the bottom-right corner. Chrome won't start playback in a window that was never
    // on screen, so it stays visible (just a grey "메모" box) until sound starts, then gets minimized.
    const W = 200, H = 120, sc = window.screen;
    const pos = { left: Math.max(0, (sc.availLeft || 0) + sc.availWidth - W - 8), top: Math.max(0, (sc.availTop || 0) + sc.availHeight - H - 8) };
    let w;
    try { w = await chrome.windows.create({ url, type: 'popup', focused: false, width: W, height: H, ...pos }); }
    catch (e) { w = await chrome.windows.create({ url, type: 'popup', width: W, height: H }); }
    t = w.tabs[0].id;
    await S.set({ ytWin: w.id, ytTab: t });
    chrome.windows.getCurrent().then(me => chrome.windows.update(me.id, { focused: true })).catch(() => {});
    return t;
  }
  async function waitLoaded(t, ms = 20000) {
    const end = Date.now() + ms;
    while (Date.now() < end) {
      try { const x = await chrome.tabs.get(t); if (x.status === 'complete' && /^https:\/\/www\.youtube\.com\//.test(x.url || '')) return true; } catch (e) { return false; }
      await sleep(250);
    }
    return false;
  }
  async function exec(func, args = []) {
    const t = await ytTab();
    if (!t) return null;
    try {
      const [r] = await chrome.scripting.executeScript({ target: { tabId: t }, world: 'MAIN', func, args });
      return r ? r.result : null;
    } catch (e) { return null; }
  }
  // A YouTube page to run logged-in requests from (reuses the player window if it exists).
  async function helperTab() {
    let t = await ytTab();
    if (!t) {
      await ytLock;
      t = await ytTab();
      if (!t) t = await openYT('https://www.youtube.com/robots.txt');
    }
    await waitLoaded(t);
    return t;
  }

  // ---------- runs inside the YouTube page ----------
  function pageRequest(endpoint, body, client) {
    return (async () => {
      const m = document.cookie.match(/(?:^|; )(?:SAPISID|__Secure-3PAPISID)=([^;]+)/);
      const origin = 'https://www.youtube.com';
      const headers = { 'Content-Type': 'application/json', 'X-Origin': origin,
        'X-YouTube-Client-Name': '1', 'X-YouTube-Client-Version': client.clientVersion };
      if (m) {
        const ts = Math.floor(Date.now() / 1000);
        const buf = await crypto.subtle.digest('SHA-1', new TextEncoder().encode(ts + ' ' + m[1] + ' ' + origin));
        const hex = Array.from(new Uint8Array(buf)).map(b => b.toString(16).padStart(2, '0')).join('');
        headers.Authorization = 'SAPISIDHASH ' + ts + '_' + hex + ' SAPISID1PHASH ' + ts + '_' + hex + ' SAPISID3PHASH ' + ts + '_' + hex;
        headers['X-Goog-AuthUser'] = '0';
      }
      const r = await fetch('/youtubei/v1/' + endpoint + '?prettyPrint=false', {
        method: 'POST', credentials: 'include', headers, body: JSON.stringify({ context: { client }, ...body })
      });
      if (!r.ok) return { error: 'HTTP ' + r.status };
      return { data: await r.json() };
    })();
  }
  function pageTick(w, id) {
    const p = document.getElementById('movie_player'), v = document.querySelector('video');
    if (document.title !== '메모') document.title = '메모';
    // Cover the whole YouTube page so no video/thumbnail is ever visible, even if the window pops up.
    const cov = document.getElementById('sori-cover');
    if (cov) cov.textContent = w.needClick ? '▶ 여기를 한 번 클릭' : '메모';
    if (!cov && document.body) {
      const c = document.createElement('div');
      c.id = 'sori-cover';
      c.style.cssText = 'position:fixed;inset:0;z-index:2147483647;background:#f4f4f4;color:#999;font:13px sans-serif;display:flex;align-items:center;justify-content:center;cursor:default';
      c.textContent = '메모';
      c.addEventListener('click', () => { const vv = document.querySelector('video'); if (vv) vv.play().catch(() => {}); });
      document.body.appendChild(c);
      const st = document.createElement('style');
      st.textContent = 'video{opacity:0!important}';
      document.head.appendChild(st);
    }
    if (!p || !v || !p.getCurrentTime) return { loading: true };
    const urlId = new URL(location.href).searchParams.get('v');
    if (urlId && urlId !== id) { try { p.pauseVideo(); } catch (e) {} window.__soriWas = undefined; return { moved: true }; }
    // "Video paused. Continue watching?" → continue
    const cont = document.querySelector('yt-confirm-dialog-renderer #confirm-button button, yt-confirm-dialog-renderer #confirm-button');
    if (cont && cont.offsetParent !== null) cont.click();
    const ad = p.classList.contains('ad-showing');
    let err = null;
    try { const ps = p.getPlayerResponse && p.getPlayerResponse().playabilityStatus;
      if (ps && ps.status && ps.status !== 'OK') err = ps.reason || ps.status; } catch (e) {}
    if (ad) {
      if (!v.muted) v.muted = true;
      const b = document.querySelector('.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern');
      if (b) b.click();
    } else {
      if (v.muted && w.vol > 0) { v.muted = false; try { p.unMute(); } catch (e) {} }
      try { if (p.getVolume() !== w.vol) p.setVolume(w.vol); } catch (e) {}
      try { if (p.getPlaybackRate() !== w.rate) p.setPlaybackRate(w.rate); } catch (e) {}
    }
    const st = p.getPlayerState ? p.getPlayerState() : -1;
    if (st === 0) { try { p.pauseVideo(); } catch (e) {} }
    // pause/play done outside the controller (media keys, YouTube window) wins
    let ext = null;
    if (!ad && st !== 0 && st !== 3) {
      if (window.__soriWas === true && v.paused && w.play) ext = 'paused';
      if (window.__soriWas === false && !v.paused && !w.play) ext = 'played';
    }
    window.__soriWas = !v.paused;
    if (ext) return { t: p.getCurrentTime(), d: p.getDuration(), playing: !v.paused, ad, ended: false, err, ext };
    if (w.play && v.paused && st !== 0 && !err) {
      // try to start; Chrome may refuse sound autoplay in a window nobody clicked
      v.play().then(() => { window.__soriBlocked = false; }, e => { if (e && e.name === 'NotAllowedError') window.__soriBlocked = true; });
    }
    if (!w.play && !v.paused && !ad) { try { p.pauseVideo(); } catch (e) {} }
    if (!v.paused) window.__soriBlocked = false;
    return { t: p.getCurrentTime(), d: p.getDuration(), playing: !v.paused, ad, ended: st === 0, err, blocked: !!window.__soriBlocked && v.paused };
  }
  function pageLoad(id, start) {
    const p = document.getElementById('movie_player');
    if (!p || !p.loadVideoById || !/\/watch/.test(location.pathname)) return false;
    window.__soriWas = undefined;
    p.loadVideoById({ videoId: id, startSeconds: start || 0 });
    try { history.replaceState(history.state, '', '/watch?v=' + id); } catch (e) {}
    return true;
  }
  function pageCmd(name, arg) {
    const p = document.getElementById('movie_player'), v = document.querySelector('video');
    if (!p || !p.seekTo) return;
    if (name === 'toggle') { v && v.paused ? p.playVideo() : p.pauseVideo(); }
    else if (name === 'pause') p.pauseVideo();
    else if (name === 'play') p.playVideo();
    else if (name === 'seek') p.seekTo(arg, true);
    else if (name === 'skip') p.seekTo(Math.max(0, p.getCurrentTime() + arg), true);
  }

  // ---------- api ----------
  async function loggedRequest(endpoint, body) {
    await helperTab();
    let r = await exec(pageRequest, [endpoint, body, ytlib.CLIENT]);
    if (!r) { await sleep(1500); r = await exec(pageRequest, [endpoint, body, ytlib.CLIENT]); }
    if (!r) throw new Error('유튜브 창 연결 실패');
    if (r.error) throw new Error(r.error);
    return ytlib.parse(r.data);
  }

  let lastT = -1, stall = 0, lastWinCheck = 0;
  async function ytWinState() {
    const { ytWin } = await S.get('ytWin');
    const x = ytWin && await chrome.windows.get(ytWin).catch(() => null);
    return x ? { id: ytWin, state: x.state } : null;
  }
  async function manageWindow(s) {
    const advancing = s.t > lastT + 0.05 && lastT >= 0;
    lastT = s.t;
    if (advancing && s.playing) {
      stall = 0; want.needClick = false;
      if (Date.now() - lastWinCheck > 2000) {
        lastWinCheck = Date.now();
        const w = await ytWinState();
        if (w && w.state !== 'minimized') chrome.windows.update(w.id, { state: 'minimized' }).catch(() => {});
      }
      return;
    }
    if (!want.play || s.ad || s.ended || s.err) { stall = 0; return; }
    stall++;
    if (stall === 6 || stall % 40 === 0) {          // stuck ~3s: put the little grey window back on screen
      const w = await ytWinState();
      if (w && w.state === 'minimized') chrome.windows.update(w.id, { state: 'normal', focused: false }).catch(() => {});
    }
    if (stall === 14) want.needClick = true;         // still stuck: needs one click in that window
  }

  function startTicker() {
    lastT = -1; stall = 0;
    clearInterval(timer);
    timer = setInterval(async () => {
      if (!cur) return;
      const s = await exec(pageTick, [want, cur]);
      if (s && s.loading && ++loadingTicks % 16 === 0) {
        const t = await ytTab();
        const x = t && await chrome.tabs.get(t).catch(() => null);
        if (x && x.status === 'complete' && !/\/watch\?/.test(x.url || '')) openYT('https://www.youtube.com/watch?v=' + encodeURIComponent(cur));
      }
      if (s && !s.loading) loadingTicks = 0;
      if (s && s.ext) want.play = s.ext === 'played';
      if (s && !s.loading && !s.moved) await manageWindow(s);
      if (s) stateCb({ id: cur, ...s, needClick: want.needClick });
      else {
        stateCb({ id: cur, loading: true });
        if (++loadingTicks % 6 === 0 && !(await ytTab())) openYT('https://www.youtube.com/watch?v=' + encodeURIComponent(cur));
      }
    }, 500);
  }

  window.api = {
    async search(q, next) {
      const body = next ? { continuation: next } : { query: q, params: decodeURIComponent('EgIQAQ%3D%3D') };
      try { return await ytlib.search(q, next, (u, o) => fetch(u, { ...o, credentials: 'omit' })); }
      catch (e) {
        try { const r = await loggedRequest('search', body); return { items: r.items, next: r.next }; }
        catch (e2) { return { error: String(e2.message || e2) }; }
      }
    },
    async play(id, start) {
      cur = id; want.play = true;
      // Reuse the open YouTube page (keeps Chrome's "user clicked here" permission for sound)
      if (await ytTab() && await exec(pageLoad, [id, start || 0])) { startTicker(); return true; }
      await openYT('https://www.youtube.com/watch?v=' + encodeURIComponent(id) + (start > 0 ? '&t=' + Math.floor(start) + 's' : ''));
      startTicker();
      return true;
    },
    async cmd(name, arg) {
      if (name === 'vol') { want.vol = Math.max(0, Math.min(100, Math.round(+arg))); return; }
      if (name === 'rate') { want.rate = +arg || 1; return; }
      if (!cur) return;
      if (name === 'toggle') want.play = !want.play;
      if (name === 'pause') want.play = false;
      if (name === 'play') want.play = true;
      if (name === 'seek' || name === 'skip') return exec(pageCmd, [name, +arg || 0]);
    },
    async unblock() {
      // Show the YouTube window so one click there allows sound; minimize again once it plays.
      const { ytWin } = await S.get('ytWin');
      if (!ytWin) return;
      unblocking = true; setTimeout(() => unblocking = false, 60000);
      await chrome.windows.update(ytWin, { state: 'normal', focused: true, width: 520, height: 420 });
      const t0 = Date.now();
      const iv = setInterval(async () => {
        const st = await exec(() => { const v = document.querySelector('video'); return v && !v.paused; });
        if (st || Date.now() - t0 > 60000) {
          clearInterval(iv); unblocking = false;
          if (st) { chrome.windows.update(ytWin, { state: 'minimized' }).catch(() => {}); const me = await chrome.windows.getCurrent(); chrome.windows.update(me.id, { focused: true }).catch(() => {}); }
        }
      }, 500);
    },
    async compact(on) {
      const w = await chrome.windows.getCurrent();
      await chrome.windows.update(w.id, { height: on ? 150 : 600 });
    },
    async account() {
      const a = await chrome.cookies.get({ url: 'https://www.youtube.com', name: 'SAPISID' });
      const b = a || await chrome.cookies.get({ url: 'https://www.youtube.com', name: '__Secure-3PAPISID' });
      return { loggedIn: !!b };
    },
    async login() {
      await chrome.tabs.create({ url: 'https://accounts.google.com/ServiceLogin?service=youtube&hl=ko&continue=' + encodeURIComponent('https://www.youtube.com/') });
      return false;
    },
    async logout() { return true; },
    async playlists() {
      try {
        if (!(await this.account()).loggedIn) return { error: 'login' };
        let r = await loggedRequest('browse', { browseId: 'FEplaylist_aggregation' });
        if (!r.lists.length) r = await loggedRequest('browse', { browseId: 'FElibrary' });
        return { lists: r.lists };
      } catch (e) { return { error: String(e.message || e) }; }
    },
    async playlist(id, next) {
      try {
        const r = await loggedRequest('browse', next ? { continuation: next } : { browseId: id.startsWith('VL') ? id : 'VL' + id });
        return { items: r.items, next: r.next };
      } catch (e) { return { error: String(e.message || e) }; }
    },
    onState(cb) { stateCb = cb; },
    onKey() {},
    ontop() {}
  };
})();
