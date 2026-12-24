// Added by the system to every print card, not typed by the admin.

// Makes the symbol smaller until no point of its drawing comes within 1.5 mm of the arch.
function keepInsideArch(cover) {
  const symbol = cover.querySelector('.symbol');
  const arch = cover.querySelector('.art > path.thin'); // the inner line, left half
  if (!symbol || !arch) return;
  const outline = (shape, count) => {
    const toScreen = shape.getScreenCTM();
    const length = shape.getTotalLength();
    return Array.from({ length: count + 1 }, (_, i) => shape.getPointAtLength(length * i / count).matrixTransform(toScreen));
  };
  const frame = cover.getBoundingClientRect();
  const middle = frame.left + frame.width / 2;
  // How low the arch comes at each distance from the middle.
  const low = [];
  outline(arch, 1500).forEach((p) => {
    const x = Math.round(Math.abs(p.x - middle));
    low[x] = Math.max(low[x] ?? 0, p.y);
  });
  const drawn = () => {
    if (symbol.tagName !== 'IMG') return [...symbol.querySelectorAll('path, rect, circle, ellipse, line, polyline, polygon')].flatMap((s) => outline(s, 60));
    const box = symbol.getBoundingClientRect();
    const half = Math.min(box.width, box.height * symbol.naturalWidth / symbol.naturalHeight) / 2;
    return Array.from({ length: 21 }, (_, i) => ({ x: middle + half * (i / 10 - 1), y: box.top }));
  };
  const gap = 1.5 * 96 / 25.4;
  const touches = () => drawn().some((p) => p.y - gap < (low[Math.round(Math.abs(p.x - middle))] ?? 0));
  let height = symbol.getBoundingClientRect().height;
  while (touches() && height > 50) symbol.style.maxHeight = (height -= 2) + 'px';
}

Promise.all([document.fonts.ready, ...[...document.images].map((i) => i.decode().catch(() => {}))]).then(() => {
  // "Aarav & Ananya" becomes three lines; a long name shrinks to fit.
  document.querySelectorAll('[data-fit-names]').forEach((el) => {
    const names = el.textContent.trim().split(/\s+(?:&|and|weds|और|एवं|संग)\s+/i);
    el.textContent = '';
    const joiner = document.documentElement.lang === 'hi' ? 'संग' : '&';
    names.forEach((name, i) => {
      if (i) el.append(Object.assign(document.createElement('span'), { className: 'amp', textContent: joiner }));
      const line = Object.assign(document.createElement('span'), { textContent: name });
      el.append(line);
      let size = parseFloat(getComputedStyle(line).fontSize);
      while (line.scrollWidth > el.clientWidth && size > 20) line.style.fontSize = --size + 'px';
    });
  });
  // A cover with too much on it: first the blessing line gets smaller, then the names.
  document.querySelectorAll('.cover').forEach((cover) => {
    const items = [...cover.children].filter((el) => !el.matches('.art, [data-art], [data-edge]'));
    const style = getComputedStyle(cover);
    const room = cover.clientHeight - parseFloat(style.paddingTop) - parseFloat(style.paddingBottom);
    const tooTall = () => items.at(-1).getBoundingClientRect().bottom - items[0].getBoundingClientRect().top > room;
    const shrink = (el, least) => {
      let size = parseFloat(getComputedStyle(el).fontSize);
      while (tooTall() && size > least) el.style.fontSize = --size + 'px';
    };
    cover.querySelectorAll('.blessing').forEach((el) => shrink(el, 14));
    cover.querySelectorAll('.names span').forEach((el) => shrink(el, 20));
    keepInsideArch(cover);
  });
  // A long list of functions shrinks, but never below 8 pt text.
  let ok = true;
  document.querySelectorAll('[data-fit-height]').forEach((el) => {
    const max = 150 * 96 / 25.4 - el.parentElement.querySelector('h2').offsetHeight - 60;
    let zoom = 1;
    while (el.getBoundingClientRect().height > max && zoom > 0.71) el.style.zoom = zoom -= 0.02;
    if (el.getBoundingClientRect().height > max) ok = false;
  });
  // Boxes on artwork: box-fit.js has marked those whose text still doesn't fit.
  document.body.dataset.ready = ok && !document.querySelector('[data-cut]') ? 'ok' : 'too-long';
});
