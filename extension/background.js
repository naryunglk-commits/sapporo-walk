// Toolbar icon opens the small player window (or brings it to front).
// Closing the player window also closes the hidden YouTube window.
const get = k => chrome.storage.session.get(k).then(r => r[k]);

chrome.action.onClicked.addListener(async () => {
  const uiWin = await get('uiWin');
  if (uiWin) {
    try { await chrome.windows.update(uiWin, { focused: true, state: 'normal' }); return; } catch (e) {}
  }
  const w = await chrome.windows.create({ url: chrome.runtime.getURL('ui.html'), type: 'popup', width: 470, height: 600, focused: true });
  await chrome.storage.session.set({ uiWin: w.id });
});

chrome.windows.onRemoved.addListener(async id => {
  const uiWin = await get('uiWin'), ytWin = await get('ytWin');
  if (id === uiWin) {
    await chrome.storage.session.remove('uiWin');
    if (ytWin) { chrome.storage.session.remove(['ytWin', 'ytTab']); chrome.windows.remove(ytWin).catch(() => {}); }
  } else if (id === ytWin) {
    chrome.storage.session.remove(['ytWin', 'ytTab']);
  }
});
