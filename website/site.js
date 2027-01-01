const preview = document.querySelector('#walkthrough .frame');
preview?.addEventListener('click', event => {
  if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
  event.preventDefault();
  const player = document.createElement('iframe');
  player.title = 'AzerothAICompanion walkthrough in Westfall';
  player.allow = 'autoplay; fullscreen; picture-in-picture';
  player.referrerPolicy = 'strict-origin-when-cross-origin';
  player.src = 'https://www.youtube-nocookie.com/embed/wcpQIImhqv4?autoplay=1';
  preview.replaceWith(player);
  player.focus();
});

const shots = [...document.querySelectorAll('.shot')];
const modal = document.querySelector('dialog');
const gallery = document.querySelector('.shots');
const dots = document.querySelector('.dots');
let first = 0, selected = 0;
const wrap = n => (n + shots.length) % shots.length;
const count = () => matchMedia('(max-width:700px)').matches ? 1 : matchMedia('(max-width:900px)').matches ? 2 : 3;

function display(start) {
  first = wrap(start);
  shots.forEach((card, i) => {
    const position = wrap(i - first);
    card.hidden = position >= count();
    if (position === 0) dots.children[i].setAttribute('aria-current', 'true');
    else dots.children[i].removeAttribute('aria-current');
  });
  for (let i=0; i<shots.length; i++) gallery.append(shots[wrap(first+i)]);
}

function show(index) {
  selected = wrap(index);
  const image = shots[selected].querySelector('img');
  const enlarged = modal.querySelector('img');
  enlarged.src = image.src;
  enlarged.alt = image.alt;
  modal.querySelector('h3').textContent = shots[selected].querySelector('strong').textContent;
  modal.querySelector('span').textContent = shots[selected].querySelector('.description').textContent;
  if (!modal.open) modal.showModal();
}

shots.forEach((card, i) => {
  card.onclick = () => show(i);
  const dot = document.createElement('button');
  dot.setAttribute('aria-label', 'Show ' + card.querySelector('strong').textContent);
  dot.onclick = () => display(i);
  dots.append(dot);
});
display(0);
for (const link of document.querySelectorAll('.route-example')) {
  const index = shots.findIndex(card => card.querySelector('img').src === link.href);
  if (index < 0) continue;
  link.addEventListener('click', event => {
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    show(index);
  });
}
document.querySelector('.gallery .prev').onclick = () => display(first-1);
document.querySelector('.gallery .next').onclick = () => display(first+1);
modal.querySelector('.prev').onclick = () => show(selected-1);
modal.querySelector('.next').onclick = () => show(selected+1);
modal.querySelector('.close').onclick = () => modal.close();
modal.onclick = e => {
  const rect = modal.getBoundingClientRect();
  if (e.target === modal && (e.clientX < rect.left || e.clientX > rect.right || e.clientY < rect.top || e.clientY > rect.bottom)) modal.close();
};
modal.onkeydown = e => {
  if (e.key === 'ArrowLeft') show(selected-1);
  if (e.key === 'ArrowRight') show(selected+1);
};
let touch;
gallery.addEventListener('touchstart', e => { touch = e.touches[0].clientX; }, {passive:true});
gallery.addEventListener('touchend', e => {
  const change = e.changedTouches[0].clientX - touch;
  if (Math.abs(change) > 55) display(first - Math.sign(change));
}, {passive:true});

const links = [...document.querySelectorAll('nav a')];
function highlight() {
  let current = '#overview';
  for (const id of ['screenshots','playstyle','download','releases']) {
    if (document.getElementById(id).getBoundingClientRect().top <= 145) current = '#' + id;
  }
  if (scrollY > 0 && window.innerHeight + scrollY >= document.documentElement.scrollHeight - 2) current = '#releases';
  for (const link of links) {
    if (link.hash === current) link.setAttribute('aria-current','location');
    else link.removeAttribute('aria-current');
  }
}
addEventListener('scroll', highlight, {passive:true});
addEventListener('resize', () => { display(first); highlight(); });
highlight();

const goalPanel = document.querySelector('#goal-progress');
if (goalPanel && /^https?:$/.test(location.protocol)) {
  async function refreshGoal() {
    if (document.hidden) return;
    try {
      const response = await fetch('sponsor-goal.php', {signal: AbortSignal.timeout(9000)});
      if (!response.ok) throw new Error('Goal unavailable');
      const {percent} = await response.json();
      if (!Number.isInteger(percent) || percent < 0 || percent > 100) {
        goalPanel.hidden = true;
        return;
      }
      goalPanel.querySelector('progress').value = percent;
      goalPanel.querySelector('small').textContent = percent + '% funded';
      goalPanel.hidden = false;
    } catch {
      goalPanel.hidden = true;
    }
  }
  refreshGoal();
  setInterval(refreshGoal, 15 * 60 * 1000);
  document.addEventListener('visibilitychange', refreshGoal);
}

// Only redraw the cape crop. The shoulder stays fixed as waves travel to the hem.
function animateCape(canvas) {
  const image = canvas.previousElementSibling;
  const ctx = canvas.getContext('2d');
  if (!ctx) return;
  const motion = matchMedia('(prefers-reduced-motion: no-preference)');
  let visible = false, frame, last = -Infinity;
  // Feather the crop into the stationary scene around the fabric.
  const mask = canvas.cloneNode();
  const brush = mask.getContext('2d');
  brush.filter = 'blur(6px)';
  brush.fill(new Path2D('M8 239 L145 90 L336 56 L440 12 L485 12 L414 204 L320 369 L215 357 L135 278 L33 292 Z'));
  function paint(time) {
    frame = requestAnimationFrame(paint);
    if (time - last < 40) return;
    last = time;
    const t = time / 1000;
    for (let x = 0; x < canvas.width; x += 2) {
      const distance = 1 - x / canvas.width;
      const shift = distance ** 1.4 * (8 * Math.sin(t * 1.18 - distance * 6)
        + 3 * Math.sin(t * 1.83 - distance * 10));
      ctx.drawImage(image, 860 + x, 310 - shift, 2, canvas.height, x, 0, 2, canvas.height);
    }

    ctx.save();
    ctx.globalCompositeOperation = 'destination-in';
    ctx.drawImage(mask, 0, 0);
    ctx.restore();
  }
  function update() {
    cancelAnimationFrame(frame);
    if (visible && motion.matches && image.naturalWidth && !document.hidden)
      frame = requestAnimationFrame(paint);
  }
  image.addEventListener('load', update);
  motion.addEventListener('change', update);
  document.addEventListener('visibilitychange', update);
  new IntersectionObserver(([entry]) => {
    visible = entry.isIntersecting;
    update();
  }).observe(canvas);
}
const cape = document.querySelector('.journey canvas');
if (cape && 'IntersectionObserver' in window) animateCape(cape);
