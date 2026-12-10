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
      live: !v.lengthText && /LIVE/i.test(badges)
    });
    return;
  }
  if (node.lockupViewModel && node.lockupViewModel.contentId && /VIDEO/.test(node.lockupViewModel.contentType || '')) {
    const l = node.lockupViewModel;
    const md = l.metadata && l.metadata.lockupMetadataViewModel;
    const rows = (md && md.metadata && md.metadata.contentMetadataViewModel && md.metadata.contentMetadataViewModel.metadataRows) || [];
    const author = rows[0] && rows[0].metadataParts && rows[0].metadataParts[0] && rows[0].metadataParts[0].text && rows[0].metadataParts[0].text.content;
    const s = JSON.stringify(l.contentImage || {});
    const dm = /"text":"(\d{1,2}(?::\d{2}){1,2})"/.exec(s);
    out.items.push({ id: l.contentId, title: (md && md.title && md.title.content) || '', author: author || '', dur: dm ? toSec(dm[1]) : 0, live: /LIVE/.test(s) && !dm });
    return;
  }
  if (node.continuationCommand && node.continuationCommand.token) out.next = node.continuationCommand.token;
  for (const k in node) walk(node[k], out);
}

async function search(query, next, fetchFn = fetch) {
  const body = { context: { client: CLIENT } };
  if (next) body.continuation = next; else { body.query = query; body.params = decodeURIComponent(VIDEOS_ONLY); }
  const r = await fetchFn('https://www.youtube.com/youtubei/v1/search?prettyPrint=false', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'X-YouTube-Client-Name': '1',
      'X-YouTube-Client-Version': CLIENT.clientVersion,
      'Origin': 'https://www.youtube.com'
    },
    body: JSON.stringify(body)
  });
  if (!r.ok) throw new Error('search HTTP ' + r.status);
  const d = await r.json();
  const out = { items: [], next: null };
  walk(d, out);
  const seen = new Set();
  out.items = out.items.filter(v => v.title && !seen.has(v.id) && seen.add(v.id));
  return out;
}

module.exports = { search };
