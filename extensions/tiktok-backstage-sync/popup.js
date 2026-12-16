document.getElementById('btnOpenBackstage')?.addEventListener('click', () => {
  chrome.tabs.create({ url: 'https://live-backstage.tiktok.com/portal/anchor/list' });
});

document.getElementById('btnOpenKpi')?.addEventListener('click', () => {
  chrome.tabs.create({ url: 'https://tinopstar8386.github.io/passion-star-web/tiktok-live-kpi.html' });
});
