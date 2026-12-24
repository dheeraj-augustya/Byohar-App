// The admin's "Test" button: finds text that is cut, runs off its page or covers the page number.
// Runs inside the finished page and returns [{ where, text }].
(() => {
  const found = [], seen = new Set();
  const sheets = [...document.querySelectorAll('.sheet')];
  const show = (el) => (el.innerText || el.textContent || '').trim().replace(/\s+/g, ' ').slice(0, 70);
  const report = (where, el, reason) => {
    const text = show(el), key = where + text;
    if (!text || seen.has(key) || found.length >= 40) return;
    seen.add(key);
    found.push({ where, text, reason });
  };
  const place = (el) => {
    const sheet = el.closest('.sheet');
    if (sheet) return 'Page ' + (sheets.indexOf(sheet) + 1);
    const part = el.closest('section, header, footer, article');
    const title = part && part.querySelector('h1, h2, h3');
    return title ? show(title).slice(0, 40) : 'Card';
  };
  for (const el of document.querySelectorAll('body *')) {
    if (el.closest('svg, script, style, [aria-hidden="true"], #book-tools, #book-hint, #inv-save, #inv-sheet, #doors, .doors')) continue;
    if (![...el.childNodes].some((n) => n.nodeType === 3 && n.nodeValue.trim())) continue;
    const style = getComputedStyle(el);
    if (!el.getClientRects().length || style.visibility === 'hidden') continue;
    const range = document.createRange();
    range.selectNodeContents(el);
    const text = range.getBoundingClientRect(), sheet = el.closest('.sheet');
    const page = sheet ? sheet.getBoundingClientRect() : { left: 0, right: document.documentElement.clientWidth, top: -Infinity, bottom: Infinity };
    if (text.left < page.left - 2 || text.right > page.right + 2 || text.bottom > page.bottom + 2) { report(place(el), el, 'outside'); continue; }
    if (style.overflow !== 'visible' && (el.scrollWidth > el.clientWidth + 1 || el.scrollHeight > el.clientHeight + 3) && el.clientWidth) { report(place(el), el, 'cut'); continue; }
    for (let box = el.parentElement; box && box !== sheet && box !== document.body; box = box.parentElement) {
      // A box on artwork measured itself (box-fit.js); a font's empty space above and below its letters is not text.
      if (box.hasAttribute('data-box')) { if (box.hasAttribute('data-cut')) report(place(el), el, 'cut'); break; }
      if (getComputedStyle(box).overflowX === 'visible') continue;
      const edge = box.getBoundingClientRect();
      if (text.right > edge.right + 2 || text.left < edge.left - 2 || text.bottom > edge.bottom + 4) { report(place(el), el, 'cut'); break; }
    }
    const foot = sheet && sheet.querySelector('.folio');
    if (foot && !foot.contains(el) && style.position !== 'absolute' && !el.closest('.seal') && text.bottom > foot.getBoundingClientRect().top + 1) report(place(el), el, 'footer');
  }
  return JSON.stringify(found);
})()
