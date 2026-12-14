(() => {
  const $ = id => document.getElementById(id);
  const LS = {
    get(k, d) { try { const v = localStorage.getItem(k); return v == null ? d : JSON.parse(v); } catch { return d; } },
    set(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch {} }
  };
  const fmt = s => { s = Math.max(0, Math.floor(s || 0)); const h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60), x = s % 60;
    return (h ? h + ':' + String(m).padStart(2, '0') : m) + ':' + String(x).padStart(2, '0'); };
  const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const status = (t, err) => { $('status').textContent = t || ''; $('status').className = 'status' + (err ? ' err' : ''); };
  const idFrom = s => { const m = /(?:youtu\.be\/|[?&]v=|\/shorts\/|\/live\/|\/embed\/)([\w-]{11})/.exec(s.trim()); return m ? m[1] : null; };

  // view state
  let tab = 'search', loggedIn = false;
  let search = { items: [], next: null, q: '' };
  let lists = null;                         // my playlists
  let pl = null;                            // open playlist: {id, title, items, next}
  let cur = null, queue = null, st = {}, seeking = false, busy = false;

  // ---------- rendering ----------
  // ---------- columns + sorting ----------
  let sort = LS.get('sort', null);          // { key: 'title'|'ago'|'author'|'dur', dir: 1 (▲) | -1 (▼) }
  const AGO_UNIT = { '초': 1, '분': 60, '시간': 3600, '일': 86400, '주': 604800, '개월': 2592000, '년': 31536000,
    second: 1, minute: 60, hour: 3600, day: 86400, week: 604800, month: 2592000, year: 31536000 };
  const agoSec = a => { const m = /(\d+)\s*(초|분|시간|일|주|개월|년|second|minute|hour|day|week|month|year)/.exec(a || ''); return m ? +m[1] * AGO_UNIT[m[2]] : Infinity; };
  const sortVal = (v, k) => k === 'ago' ? -agoSec(v.ago) : k === 'dur' ? (v.live ? Infinity : v.dur || 0) : (v[k] || '');
  function sorted(items) {
    const arr = items.map((v, i) => ({ v, i }));
    if (!sort) return arr;
    return arr.sort((x, y) => {
      const a = sortVal(x.v, sort.key), b = sortVal(y.v, sort.key);
      const c = typeof a === 'string' ? a.localeCompare(b, 'ko') : (a === b ? 0 : a < b ? -1 : 1);
      return (c || x.i - y.i) * sort.dir;
    });
  }
  const COLS = [['title', '제목'], ['ago', '업로드'], ['author', '채널'], ['dur', '길이']];
  const header = () => '<div class="cols">' + COLS.map(([k, n]) =>
    `<button class="c-${k}${sort && sort.key === k ? ' on' : ''}" data-sort="${k}">${k !== 'title' ? `<span class="grip" data-grip="${k}"></span>` : ''}${n}${sort && sort.key === k ? (sort.dir > 0 ? ' ▲' : ' ▼') : ''}</button>`).join('') + '</div>';

  // column widths: drag the line between two column names (like a file explorer)
  const widths = Object.assign({ ago: 58, author: 84, dur: 52 }, LS.get('widths', {}));
  const applyWidths = () => Object.entries(widths).forEach(([k, w]) => $('list').style.setProperty('--w-' + k, w + 'px'));
  applyWidths();
  let drag = null;
  $('list').addEventListener('mousedown', e => {
    const g = e.target.closest('[data-grip]'); if (!g) return;
    e.preventDefault(); e.stopPropagation();
    drag = { k: g.dataset.grip, x: e.clientX, w: widths[g.dataset.grip] };
    document.body.style.cursor = 'col-resize';
  });
  window.addEventListener('mousemove', e => {
    if (!drag) return;
    widths[drag.k] = Math.max(28, Math.min(320, drag.w + (drag.x - e.clientX)));
    applyWidths();
  });
  window.addEventListener('mouseup', () => {
    if (!drag) return;
    drag = null; document.body.style.cursor = ''; LS.set('widths', widths);
    justDragged = Date.now();
  });
  let justDragged = 0;

  const videoRow = ({ v, i }) => {
    const pos = LS.get('pos', {})[v.id];
    const tm = v.live ? 'LIVE' : pos && v.dur ? fmt(pos) + '/' + fmt(v.dur) : v.dur ? fmt(v.dur) : '';
    return `<li class="${cur && v.id === cur.id ? 'on' : ''}" data-v="${i}"><span class="t c-title" title="${esc(v.title)}">${esc(v.title)}</span>`
      + `<span class="c-ago">${esc((v.ago || '').replace(/^스트리밍 시간:\s*/, ''))}</span><span class="c-author" title="${esc(v.author)}">${esc(v.author)}</span><span class="c-dur">${esc(tm)}</span></li>`;
  };
  const videoList = (items, next) => items.length
    ? header() + '<ul>' + sorted(items).map(videoRow).join('') + '</ul>' + (next ? '<button class="more" id="more">더 보기</button>' : '')
    : '<div class="help">영상이 없어요.</div>';

  function currentItems() {
    if (tab === 'search') return search.items;
    if (tab === 'lists') return pl ? pl.items : [];
    return LS.get('recent', []);
  }

  function render() {
    document.querySelectorAll('.tabs [data-tab]').forEach(b => b.classList.toggle('on', b.dataset.tab === tab));
    $('f').classList.toggle('hide', tab !== 'search');
    $('acct').textContent = loggedIn ? '' : '유튜브 로그인';
    let h = '';
    if (tab === 'search') {
      h = search.q ? videoList(search.items, search.next)
        : '<div class="help">검색하면 제목만 나와요. 누르면 소리만 재생돼요.<br><br>스페이스 = 재생/정지 · Esc = 바로 정지 · ← → = 10초 이동<br>▁ 버튼 = 컨트롤러만 남기고 작게</div>';
    } else if (tab === 'lists') {
      if (!loggedIn) h = '<div class="center"><div class="help">크롬에서 유튜브에 로그인돼 있지 않아요. 로그인하면 내 재생목록이 보여요.</div><button id="loginBtn">유튜브 로그인</button></div>';
      else if (pl) h = `<div class="sub"><button class="link" id="backLists">← 재생목록</button><span>${esc(pl.title)}</span></div>` + (pl.items ? videoList(pl.items, pl.next) : '');
      else if (lists) h = '<ul>' + lists.map((l, i) => `<li data-l="${i}"><span class="t">${esc(l.title)}</span><span class="meta">${esc(l.count || '')}</span></li>`).join('') + '</ul>';
    } else {
      const rec = LS.get('recent', []);
      h = rec.length ? '<div class="sub"><span>최근 들은 것</span><button class="link" id="clr">지우기</button></div>' + videoList(rec, null)
        : '<div class="help">아직 들은 게 없어요.</div>';
    }
    $('list').innerHTML = h;
  }

  // ---------- data ----------
  async function doSearch(q, more) {
    if (busy) return; busy = true;
    status(more ? '불러오는 중…' : '검색 중…');
    const r = await window.api.search(q, more ? search.next : null);
    busy = false;
    if (r.error) { status('검색이 안 돼요. 인터넷 연결을 확인해 주세요. (' + r.error + ')', true); return; }
    if (more) { const seen = new Set(search.items.map(x => x.id)); search.items = search.items.concat(r.items.filter(x => !seen.has(x.id))); }
    else { search.items = r.items; $('main').scrollTop = 0; }
    search.next = r.next; search.q = q; status(''); render();
  }
  async function loadLists() {
    status('재생목록 불러오는 중…');
    const r = await window.api.playlists();
    if (r.error === 'login') { loggedIn = false; status(''); return render(); }
    if (r.error) { status('재생목록을 못 불러왔어요. (' + r.error + ')', true); return; }
    lists = [{ id: 'WL', title: '나중에 볼 동영상', count: '' }, { id: 'LL', title: '좋아요 표시한 동영상', count: '' }]
      .concat(r.lists.filter(l => l.id !== 'WL' && l.id !== 'LL'));
    status(r.lists.length ? '' : '만든 재생목록이 안 보여요. 유튜브에서 재생목록을 만들었는지 확인해 주세요.');
    render();
  }
  async function openList(l, more) {
    if (busy) return; busy = true;
    if (!more) { pl = { id: l.id, title: l.title, items: [], next: null }; render(); }
    status('불러오는 중…');
    const r = await window.api.playlist(pl.id, more ? pl.next : null);
    busy = false;
    if (r.error) { status('못 불러왔어요. (' + r.error + ')', true); return; }
    const seen = new Set(pl.items.map(x => x.id));
    pl.items = pl.items.concat(r.items.filter(x => !seen.has(x.id)));
    pl.next = r.next; status(''); render();
  }

  // ---------- events ----------
  document.querySelector('.tabs').addEventListener('click', async e => {
    const t = e.target.closest('[data-tab]');
    if (t) { tab = t.dataset.tab; status(''); render(); if (tab === 'lists' && loggedIn && !lists) loadLists(); if (tab === 'search') $('q').focus(); return; }
    if (e.target.id === 'acct') {
      if (!loggedIn) login();
    }
  });
  async function login() {
    await window.api.login();
    status('크롬에서 유튜브에 로그인한 뒤 이 창으로 돌아오세요');
  }
  window.addEventListener('focus', async () => {
    const a = await window.api.account();
    if (a.loggedIn !== loggedIn) { loggedIn = a.loggedIn; lists = null; pl = null; status(''); render(); if (loggedIn && tab === 'lists') loadLists(); }
  });

  $('f').addEventListener('submit', e => {
    e.preventDefault();
    const q = $('q').value.trim();
    if (!q) return;
    const id = idFrom(q);
    if (id) { $('q').value = ''; play({ id, title: '유튜브 (' + id + ')', author: '', dur: 0 }, null); return; }
    search.next = null; doSearch(q, false);
  });
  $('list').addEventListener('click', e => {
    const id = e.target.id;
    if (id === 'loginBtn') return login();
    if (id === 'backLists') { pl = null; status(''); return render(); }
    if (id === 'clr') { LS.set('recent', []); LS.set('pos', {}); return render(); }
    if (id === 'more') return tab === 'search' ? doSearch(search.q, true) : openList(null, true);
    const sb = e.target.closest('[data-sort]');
    if (sb && (e.target.closest('[data-grip]') || Date.now() - justDragged < 300)) return;
    if (sb) {
      const k = sb.dataset.sort;
      sort = sort && sort.key === k ? { key: k, dir: -sort.dir } : { key: k, dir: k === 'ago' || k === 'dur' ? -1 : 1 };
      LS.set('sort', sort); return render();
    }
    const li = e.target.closest('li'); if (!li) return;
    if (li.dataset.l != null) return openList(lists[+li.dataset.l], false);
    const items = currentItems(), v = items[+li.dataset.v];
    if (v) play(v, tab === 'lists' && pl ? { items: pl.items, pl } : null);
  });

  // ---------- playback ----------
  function remember(v) {
    const rec = LS.get('recent', []).filter(x => x.id !== v.id);
    rec.unshift({ id: v.id, title: v.title, author: v.author, dur: v.dur || 0, ago: v.ago || '' });
    LS.set('recent', rec.slice(0, 40));
  }
  function savePos(t) {
    if (!cur) return;
    const pos = LS.get('pos', {});
    if (t > 15 && (!cur.dur || t < cur.dur - 20)) pos[cur.id] = Math.floor(t); else delete pos[cur.id];
    const k = Object.keys(pos); if (k.length > 80) delete pos[k[0]];
    LS.set('pos', pos);
  }
  async function play(v, q) {
    if (cur && st.t) savePos(st.t);
    cur = { ...v }; st = {}; queue = q; endedHandled = false; remember(cur);
    $('now').textContent = v.title + (v.author ? ' — ' + v.author : '');
    $('now').title = $('now').textContent;
    const start = LS.get('pos', {})[v.id] || 0;
    status(start ? fmt(start) + '부터 이어서 들어요' : '불러오는 중…');
    render();
    await window.api.play(v.id, start);
  }
  function playNext() {
    if (!queue || !cur) return;
    const i = queue.items.findIndex(x => x.id === cur.id);
    const n = queue.items[i + 1];
    if (n) play(n, queue);
  }

  let lastSave = 0, stuck = 0, endedHandled = false;
  window.api.onState(s => {
    if (s.error) { status(s.error, true); return; }
    if (!cur || s.id !== cur.id) return;
    if (s.loading) { if (++stuck === 30) status('불러오는 게 늦어요… 잠시만요', true); return; }
    stuck = 0;
    if (s.moved) { if (!endedHandled) { endedHandled = true; savePos(0); playNext(); } return; }
    st = s;
    if (s.err) status('재생할 수 없어요: ' + s.err, true);
    else if (s.blocked || s.needClick) showBlocked();
    else if (s.ad) status('광고 끝나길 기다리는 중 (소리 꺼둠)');
    else if (/불러오는|이어서|광고|막았어요/.test($('status').textContent) && s.playing) status('');
    $('pp').textContent = s.playing && !s.ended ? '❚❚' : '▶';
    if (s.d && !s.ad) {
      if (!cur.dur || Math.abs(cur.dur - s.d) > 2) { cur.dur = Math.round(s.d); remember(cur); }
      if (!seeking) { $('seek').value = Math.round(s.t / s.d * 1000); $('time').textContent = fmt(s.t) + ' / ' + fmt(s.d); }
      if (Date.now() - lastSave > 5000) { lastSave = Date.now(); savePos(s.ended ? 0 : s.t); }
    }
    if (s.ended && !endedHandled) { endedHandled = true; savePos(0); playNext(); }
  });

  function showBlocked() {
    status('크롬이 재생을 막았어요. 화면 오른쪽 아래 작은 회색 창을 한 번 클릭해 주세요.', true);
  }

  const toggle = () => cur && window.api.cmd('toggle');
  const skip = n => cur && window.api.cmd('skip', n);
  $('pp').onclick = toggle;
  $('back').onclick = () => skip(-10);
  $('fwd').onclick = () => skip(30);
  $('seek').addEventListener('input', () => { seeking = true; if (st.d) $('time').textContent = fmt($('seek').value / 1000 * st.d) + ' / ' + fmt(st.d); });
  $('seek').addEventListener('change', () => { if (cur && st.d) { endedHandled = false; window.api.cmd('seek', $('seek').value / 1000 * st.d); } setTimeout(() => seeking = false, 700); });

  $('rate').value = String(LS.get('rate', 1));
  window.api.cmd('rate', +$('rate').value);
  $('rate').onchange = () => { LS.set('rate', +$('rate').value); window.api.cmd('rate', +$('rate').value); };
  $('vol').value = LS.get('vol', 70);
  window.api.cmd('vol', +$('vol').value);
  $('vol').oninput = () => { LS.set('vol', +$('vol').value); window.api.cmd('vol', +$('vol').value); };

  const setMini = on => { document.body.classList.toggle('compact', on); $('mini').textContent = on ? '▢' : '▁'; window.api.compact(on); LS.set('mini', on); };
  if (LS.get('mini', false)) setMini(true);
  $('mini').onclick = () => setMini(!document.body.classList.contains('compact'));

  window.api.onKey(k => { if (k === 'toggle') toggle(); });
  document.addEventListener('keydown', e => {
    const a = document.activeElement;
    if (e.key === 'Escape') { if (cur) window.api.cmd('pause'); return; }
    if (a && (a.tagName === 'INPUT' && a.type !== 'range' || a.tagName === 'SELECT')) return;
    if (e.key === ' ') { e.preventDefault(); toggle(); }
    else if (e.key === 'ArrowLeft') { e.preventDefault(); skip(-10); }
    else if (e.key === 'ArrowRight') { e.preventDefault(); skip(10); }
  });
  window.addEventListener('beforeunload', () => { if (st.t) savePos(st.t); });

  render();
  window.api.account().then(a => { loggedIn = a.loggedIn; render(); });
})();
