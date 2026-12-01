'use strict';
const sections = [...document.querySelectorAll('main section[id]')];
const dialog = document.querySelector('dialog');
const input = dialog.querySelector('input');
const results = document.querySelector('.results');
const trigger = document.querySelector('#search');
function render() {
  const q = input.value.trim().toLocaleLowerCase().split(/\s+/).filter(Boolean);
  results.replaceChildren();
  const hits = sections.filter(s => q.every(word => s.textContent.toLocaleLowerCase().includes(word)));
  if (!hits.length) { results.textContent = dialog.dataset.empty; return; }
  for (const s of hits) {
    const a = document.createElement('a');
    a.href = '#' + s.id;
    a.textContent = s.querySelector('h2').textContent;
    const snippet = document.createElement('small');
    snippet.textContent = [...s.querySelectorAll('p, li')].find(p => q.some(word => p.textContent.toLocaleLowerCase().includes(word)))?.textContent.slice(0,116) || '';
    a.append(snippet);
    a.onclick = () => dialog.close();
    results.append(a);
  }
}
trigger.hidden = false;
trigger.onclick = () => { render(); dialog.showModal(); input.focus(); };
input.oninput = render;
input.onkeydown = e => { if (e.key === 'Enter') results.querySelector('a')?.click(); };
document.addEventListener('keydown', e => {
  if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); if (!dialog.open) trigger.click(); }
});
function current() { for(const a of document.querySelectorAll('.side a')) { if(a.hash === location.hash) a.setAttribute('aria-current','location'); else a.removeAttribute('aria-current'); } }
window.addEventListener('hashchange', current); current();

for (const link of document.querySelectorAll('.switcher a')) {
  link.addEventListener('click', () => {
    if (sections.some(section => '#' + section.id === location.hash)) link.hash = location.hash;
  });
}
