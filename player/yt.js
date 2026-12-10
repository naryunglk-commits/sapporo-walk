// YouTube search without an API key, via the same endpoint youtube.com uses.
// `fetchFn` lets the app use Electron's net.fetch (honours system/company proxy).

const CLIENT = { clientName: 'WEB', clientVersion: '2.20251201.01.00', hl: 'ko', gl: 'KR' };
const VIDEOS_ONLY = 'EgIQAQ%3D%3D';

const text = t => !t ? '' : t.simpleText != null ? t.simpleText : (t.runs || []).map(r => r.text).join('') || t.content || '';
const toSec = s => {
  if (!s) return 0;
  return String(s).split(':').reduce((a, x) => a * 60 + (parseInt(x, 10) || 0), 0);
};

function walk(node, out) {
  if (!node || typeof node !== 'object') return;
  if (Array.isArray(node)) { node.forEach(n => walk(n, out)); return; }
  if (node.videoRenderer && node.videoRenderer.videoId) {
    const v = node.videoRenderer;
    const badges = JSON.stringify(v.badges || []) + JSON.stringify(v.thumbnailOverlays || []);
    out.items.push({
      id: v.videoId,
      title: text(v.title),
      author: text(v.ownerText) || text(v.longBylineText),
      dur: toSec(text(v.lengthText)),
      live: !v.lengthText && /LIVE/i.test(badges),
      ago: text(v.publishedTimeText)
    });
    return;
  }
  if (node.lockupViewModel && node.lockupViewModel.contentId && /VIDEO/.test(node.lockupViewModel.contentType || '')) {
    const l = node.lockupViewModel;
    const md = l.metadata && l.metadata.lockupMetadataViewModel;
    const rows = (md && md.metadata && md.metadata.contentMetadataViewModel && md.metadata.contentMetadataViewModel.metadataRows) || [];
    const author = rows[0] && rows[0].metadataParts && rows[0].metadataParts[0] && rows[0].metadataParts[0].text && rows[0].metadataParts[0].text.content;
    const parts = [].concat(...rows.map(r => (r.metadataParts || []).map(x => x.text && x.text.content || '')));
    const ago = parts.find(x => /전$|ago$/.test(x)) || '';
    const s = JSON.stringify(l.contentImage || {});
    const dm = /"text":"(\d{1,2}(?::\d{2}){1,2})"/.exec(s);
    out.items.push({ id: l.contentId, title: (md && md.title && md.title.content) || '', author: author || '', dur: dm ? toSec(dm[1]) : 0, live: /LIVE/.test(s) && !dm, ago });
    return;
  }
  if (node.playlistVideoRenderer && node.playlistVideoRenderer.videoId) {
    const v = node.playlistVideoRenderer;
    const info = text(v.videoInfo).split(/\s*[•·]\s*/);
    if (v.isPlayable !== false) out.items.push({
      id: v.videoId, title: text(v.title), author: text(v.shortBylineText),
      dur: +v.lengthSeconds || toSec(text(v.lengthText)), live: false,
      ago: info.find(x => /전$|ago$/.test(x)) || ''
    });
    return;
  }
  // playlists (library page)
  if (node.lockupViewModel && node.lockupViewModel.contentId && /PLAYLIST|PODCAST/.test(node.lockupViewModel.contentType || '')) {
    const l = node.lockupViewModel, md = l.metadata && l.metadata.lockupMetadataViewModel;
    const s = JSON.stringify(l.contentImage || {});
    const cnt = /"text":"([^"]*\d[^"]*(?:동영상|videos?))"/.exec(s);
    out.lists.push({ id: l.contentId, title: (md && md.title && md.title.content) || '', count: cnt ? cnt[1] : '' });
    return;
  }
  const pr = node.gridPlaylistRenderer || node.playlistRenderer;
  if (pr && pr.playlistId) {
    out.lists.push({ id: pr.playlistId, title: text(pr.title), count: text(pr.videoCountShortText) || text(pr.videoCountText) || (pr.videoCount ? pr.videoCount + '개' : '') });
    return;
  }
  if (node.continuationCommand && node.continuationCommand.token) out.next = node.continuationCommand.token;
  for (const k in node) walk(node[k], out);
}

async function api(endpoint, body, fetchFn, extraHeaders) {
  const r = await fetchFn('https://www.youtube.com/youtubei/v1/' + endpoint + '?prettyPrint=false', {
    method: 'POST',
    credentials: 'include',
    headers: {
      'Content-Type': 'application/json',
      'X-YouTube-Client-Name': '1',
      'X-YouTube-Client-Version': CLIENT.clientVersion,
      'X-Origin': 'https://www.youtube.com',
      ...(extraHeaders || {})
    },
    body: JSON.stringify({ context: { client: CLIENT }, ...body })
  });
  if (!r.ok) throw new Error(endpoint + ' HTTP ' + r.status);
  return parse(await r.json());
}

function parse(d) {
  const out = { items: [], lists: [], next: null };
  walk(d, out);
  const seen = new Set();
  out.items = out.items.filter(v => v.title && !seen.has(v.id) && seen.add(v.id));
  const seenL = new Set();
  out.lists = out.lists.filter(v => v.title && !seenL.has(v.id) && seenL.add(v.id));
  return out;
}

// Logged-in browse (library playlists / playlist contents). headers = auth headers from main.
function browse(browseId, next, fetchFn, headers) {
  return api('browse', next ? { continuation: next } : { browseId }, fetchFn, headers);
}

async function search(query, next, fetchFn = fetch, headers) {
  return api('search', next ? { continuation: next } : { query, params: decodeURIComponent(VIDEOS_ONLY) }, fetchFn, headers);
}

if (typeof module !== 'undefined' && module.exports) module.exports = { search, browse, api, parse, CLIENT };
else self.ytlib = { search, browse, api, parse, CLIENT };
