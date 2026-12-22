const root = document.documentElement;
const theme = document.querySelector('.theme');
const header = document.querySelector('.site-header');
const menu = document.querySelector('.menu');
const nav = document.querySelector('nav');
const dialog = document.querySelector('dialog');
const viewer = dialog.querySelector('.viewer');
const zoom = dialog.querySelector('.zoom');
const screenshots = [...document.querySelectorAll('.screen')];

for (const image of screenshots) image.dataset.dark = image.getAttribute('src');

function setTheme(value) {
  const name = value === 'light' ? 'light' : 'dark';
  root.dataset.theme = name;
  theme.setAttribute('aria-checked', String(name === 'dark'));
  document.querySelector('meta[name=theme-color]').content = getComputedStyle(root).getPropertyValue('--bg').trim();
  for (const image of screenshots) {
    image.src = image.dataset[name];
    image.parentElement.href = image.src;
  }
}
setTheme(root.dataset.theme);
theme.hidden = false;
theme.addEventListener('click', () => {
  setTheme(root.dataset.theme === 'light' ? 'dark' : 'light');
  try { localStorage.setItem('voltura-site-theme', root.dataset.theme); } catch { /* Session only. */ }
});
addEventListener('storage', event => {
  if (event.key === 'voltura-site-theme') setTheme(event.newValue);
});

menu.hidden = false;
function toggleMenu(open) {
  menu.setAttribute('aria-expanded', String(open));
  nav.classList.toggle('open', open);
}
menu.addEventListener('click', () => toggleMenu(!nav.classList.contains('open')));
document.addEventListener('click', event => {
  if (!menu.contains(event.target)) toggleMenu(false);
});
document.addEventListener('focusin', event => {
  if (!header.contains(event.target)) toggleMenu(false);
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && nav.classList.contains('open')) {
    toggleMenu(false);
    menu.focus();
  }
});

const links = [...header.querySelectorAll('a[href^="#"]')];
const sections = links.map(link => document.querySelector(link.hash));
let frame;
function updateHeader() {
  frame = null;
  header.classList.toggle('scrolled', scrollY > 8);
  const current = sections.findLastIndex(section => section.getBoundingClientRect().top <= header.offsetHeight + 45);
  links.forEach((link, index) => {
    if (current === index) link.setAttribute('aria-current', 'location');
    else link.removeAttribute('aria-current');
  });
}
addEventListener('scroll', () => { frame ??= requestAnimationFrame(updateHeader); }, { passive: true });
addEventListener('resize', updateHeader);
updateHeader();

function setZoom(enlarged) {
  viewer.classList.toggle('zoomed', enlarged);
  zoom.textContent = enlarged ? 'Zoom out' : 'Zoom in';
  zoom.setAttribute('aria-pressed', String(enlarged));
  viewer.scrollTo(0, 0);
}
zoom.onclick = () => setZoom(!viewer.classList.contains('zoomed'));
viewer.querySelector('img').onclick = zoom.onclick;
dialog.onclick = event => {
  if (event.target === dialog) dialog.close();
};
for (const image of screenshots) {
  image.parentElement.addEventListener('click', event => {
    if (!dialog.showModal || event.ctrlKey || event.metaKey || event.shiftKey) return;
    event.preventDefault();
    const large = viewer.querySelector('img');
    large.src = image.src;
    large.alt = image.alt;
    setZoom(false);
    dialog.showModal();
  });
}

if (matchMedia('(hover: hover) and (pointer: fine)').matches) {
  const glow = document.createElement('div');
  glow.className = 'page-light';
  document.body.append(glow);
  let move;
  let x, y;
  document.addEventListener('pointermove', event => {
    x = event.clientX;
    y = event.clientY;
    move ??= requestAnimationFrame(() => {
      glow.style.transform = 'translate3d(' + x + 'px,' + y + 'px,0) translate(-50%,-50%)';
      glow.style.opacity = '1';
      move = null;
    });
  }, { passive: true });
  document.documentElement.addEventListener('pointerleave', () => { glow.style.opacity = '0'; });
}
