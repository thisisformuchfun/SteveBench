for (const group of document.querySelectorAll('[data-board]')) {
  const controls = group.querySelector('.chart-tools');
  const body = group.querySelector('tbody');
  if (!controls || !body) continue;
  controls.hidden = false;
  for (const button of controls.querySelectorAll('button')) {
    button.addEventListener('click', () => {
      const rows = [...body.rows];
      rows.sort((a, b) => button.dataset.sort === 'name'
        ? a.dataset.name.localeCompare(b.dataset.name)
        : Number(b.dataset.solved) - Number(a.dataset.solved) || a.dataset.name.localeCompare(b.dataset.name));
      body.append(...rows);
      for (const peer of controls.querySelectorAll('button')) peer.setAttribute('aria-pressed', String(peer === button));
    });
  }
}
function openLinkedCase() {
  const target = document.getElementById(location.hash.slice(1));
  if (target instanceof HTMLDetailsElement) target.open = true;
}
openLinkedCase();
window.addEventListener('hashchange', openLinkedCase);
