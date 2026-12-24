/* The book as a printer needs it, made from the finished pages of any design:
   1. inside pages up to the promised number: the family's photos, then lined "Blessings" pages;
   2. the page's own background goes past the cut line (bleed);
   3. room on the binding side: left on odd pages, right on even ones.
   window.BOOK_PRESS comes from the server. book-pages.js calls this before it says the book is ready. */
window.bookPress = function () {
  var press = window.BOOK_PRESS;
  var W = 210, H = 297;
  var all = function (selector, from) { return Array.prototype.slice.call((from || document).querySelectorAll(selector)); };
  var make = function (name, style, parent) {
    var el = document.createElement(name);
    if (style) el.style.cssText = style;
    if (parent) parent.appendChild(el);
    return el;
  };
  var sheets = all('.sheet');
  /* Every design starts with its front cover and ends with its back cover. */
  var inside = sheets.slice(1, -1);
  if (!inside.length) return Promise.reject(new Error('no inside pages'));

  /* ───── More pages ───── */

  var own = inside.length;
  var total = Math.ceil(Math.max(own, press.included) / press.multiple) * press.multiple;
  var room = total - own, model = inside[own - 1], after = model, extra = [];
  var words = model.querySelector('.aw-box') || model.querySelector('h2') || model;
  var ink = getComputedStyle(model.querySelector('.aw-box') || model).color, face = getComputedStyle(words).fontFamily;

  function blank() {
    var page = model.cloneNode(false);
    page.classList.remove('flow');
    page.classList.add('is-in');
    page.removeAttribute('aria-label');
    all(':scope > [data-art], :scope > [data-edge], :scope > .aw-paper', model).forEach(function (el) { page.appendChild(el.cloneNode(true)); });
    after.after(page);
    after = page;
    extra.push(page);
    return page;
  }

  function photoPage(photos) {
    var page = blank(), top = 22, bottom = 22, gap = 8, wide = 160;
    var each = (H - top - bottom - gap * (photos.length - 1)) / photos.length;
    var box = make('div', 'position:absolute;left:0;right:0;top:' + top + 'mm;bottom:' + bottom + 'mm;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:' + gap + 'mm', page);
    photos.forEach(function (photo) {
      var note = photo.caption ? 12 : 0, frame = 6;
      /* As large as fits, but never so large that it prints blurred (200 dots an inch). */
      var scale = Math.min((wide - frame) / photo.width, (each - frame - note) / photo.height, 25.4 / 200);
      var figure = make('figure', 'margin:0;text-align:center;max-width:' + wide + 'mm', box);
      var img = make('img', 'display:block;margin:0 auto;box-sizing:content-box;border:3mm solid #fff;outline:.2mm solid rgba(0,0,0,.22);width:' + photo.width * scale + 'mm;height:' + photo.height * scale + 'mm', figure);
      img.alt = '';
      img.src = photo.src;
      if (!photo.caption) return;
      var caption = make('figcaption', 'margin-top:2.5mm;max-height:9mm;overflow:hidden;font-size:11pt;line-height:1.25;color:' + ink, figure);
      caption.textContent = photo.caption;
      caption.style.fontFamily = face;
    });
  }

  function linedPage() {
    var page = blank(), header = model.querySelector(':scope > header'), title;
    if (header && header.querySelector('h2')) {
      header = header.cloneNode(true);
      all('p', header).forEach(function (p) { p.remove(); });
      all('h2', header).slice(1).forEach(function (h) { h.remove(); });
      title = header.querySelector('h2');
      page.appendChild(header);
    } else {
      title = make('h2', 'position:absolute;left:0;right:0;top:22mm;margin:0;text-align:center;font-weight:600;font-size:22pt;line-height:1.3;color:' + ink, page);
      title.style.fontFamily = face;
      header = title;
    }
    title.textContent = press.title;
    var start = (header.getBoundingClientRect().bottom - page.getBoundingClientRect().top) / (96 / 25.4) + 6;
    var lines = make('div', 'position:absolute;left:24mm;right:24mm;top:' + start + 'mm', page);
    for (var n = Math.floor((H - 24 - start) / 11); n > 0; n--)
      make('div', 'height:11mm;box-sizing:border-box;border-bottom:.25mm solid ' + ink + ';opacity:.38', lines);
  }

  var photos = press.photos.slice(0, room * 2);
  var twos = Math.max(0, photos.length - room), used = photos.length;
  while (photos.length) {
    /* One on a page while there is room; the last ones share. */
    var ones = photos.length - twos * 2;
    photoPage(photos.splice(0, ones > 0 ? 1 : 2));
    if (ones <= 0) twos--;
  }
  var lined = [];
  while (extra.length < room) { linedPage(); lined.push(after); }
  inside = inside.concat(extra);

  /* ───── For the printer ───── */

  var style = make('style', '', document.head);
  style.textContent = '.book{display:block!important;padding:0!important;margin:0!important}'
    + '.press{position:relative;overflow:hidden;break-after:page;break-inside:avoid}.press-last{break-after:auto}'
    + '.press-under,.press-trim{position:absolute}'
    + '.press .sheet{break-after:auto!important;page-break-after:auto!important;margin:0!important;zoom:1!important}'
    + '.press-under .sheet{width:100%!important;height:100%!important;min-height:0!important;padding:0!important;border:0!important}'
    + '.press-under .sheet::before,.press-under .sheet::after{display:none!important}'
    + '.press-over>.sheet{background:none!important;box-shadow:none!important}';

  function put(sheet, bleed, binding, left, name) {
    var width = W + 2 * bleed, height = H + 2 * bleed;
    var page = document.createElement('div');
    page.className = 'press ' + name;
    page.style.cssText = 'width:' + width + 'mm;height:' + height + 'mm';
    var picture = all(':scope > [data-art], :scope > .aw-paper', sheet).map(function (el) {
      var s = getComputedStyle(el);
      return { image: s.backgroundImage, color: s.backgroundColor };
    }).filter(function (p) { return p.image.indexOf('url(') >= 0; })[0];
    sheet.replaceWith(page);

    var scale = (W - binding) / W;
    var x = bleed + (left ? binding : 0), y = bleed + H * (1 - scale) / 2;
    var under = make('div', 'inset:0', page);
    under.className = 'press-under';
    under.appendChild(sheet.cloneNode(false)).removeAttribute('aria-label');
    if (picture) {
      /* A drawn page stays together with its text; the colours of its edges go on to the cut. */
      make('div', 'position:absolute;inset:0;box-sizing:border-box;border-style:solid;border-color:transparent;background-color:' + picture.color
        + ';border-width:' + [y, width - x - W * scale, height - y - H * scale, x].map(function (n) { return n + 'mm'; }).join(' '), under)
        .style.borderImage = picture.image + ' 1 stretch';
    }
    var trim = make('div', 'left:' + bleed + 'mm;top:' + bleed + 'mm;width:' + W + 'mm;height:' + H + 'mm', page);
    trim.className = 'press-trim';
    var over = make('div', 'position:absolute;left:' + (x - bleed) + 'mm;top:' + (y - bleed) + 'mm;width:' + W + 'mm;height:' + H + 'mm;transform-origin:0 0;transform:scale(' + scale + ')', trim);
    over.className = 'press-over';
    over.appendChild(sheet);
    return page;
  }

  put(sheets[0], press.coverBleed, 0, true, 'press-cover');
  inside.forEach(function (sheet, i) {
    var page = put(sheet, press.bleed, press.binding, i % 2 === 0, 'press-inside' + (i === inside.length - 1 ? ' press-last' : ''));
    /* Lined pages are all alike, so one picture of each side is enough for the preview. */
    if (lined.indexOf(sheet) >= 0) page.dataset.same = 'lined-' + i % 2;
  });
  put(sheets[sheets.length - 1], press.coverBleed, 0, true, 'press-cover press-last');

  /* The server prints the covers and the inside pages one after the other. */
  var only = make('style', '', document.head);
  window.bookPressOnly = function (part) {
    var bleed = part === 'cover' ? press.coverBleed : press.bleed;
    only.textContent = part
      ? '@page{size:' + (W + 2 * bleed) + 'mm ' + (H + 2 * bleed) + 'mm;margin:0}.press:not(.press-' + part + '){display:none!important}' : '';
    return true;
  };
  document.body.dataset.press = JSON.stringify({ ownPages: own, pages: total, photos: used, photoRoom: room * 2 });
  return Promise.all(all('.press img').map(function (img) { return img.decode(); }));
};
