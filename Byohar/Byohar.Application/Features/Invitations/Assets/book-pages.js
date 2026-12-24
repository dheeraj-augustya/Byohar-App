/* Every Shagun book, whatever its design, on screen and in the PDF:
   1. no text is smaller than 8 pt;
   2. a name or gift too long for its cell gets smaller, then takes one more line;
   3. a long section goes on to a new page with its heading; a row or a gift is never split.
   When done, body[data-ready] is "ok": the PDF waits for it. */
(function () {
  var MM = 96 / 25.4, PAGE = 296.5 * MM, 
    /* A printed page is made a little smaller to leave room for the binding, so its text starts larger. */
    SMALLEST = 8 * 96 / 72 / (window.BOOK_PRESS ? (210 - window.BOOK_PRESS.binding) / 210 : 1);
  var root = document.documentElement;
  var all = function (selector, from) { return Array.prototype.slice.call((from || document).querySelectorAll(selector)); };
  var px = function (el) { return parseFloat(getComputedStyle(el).fontSize); };

  function readable() {
    all('.sheet *').forEach(function (el) {
      if (el.closest('svg')) return;
      var written = Array.prototype.some.call(el.childNodes, function (n) { return n.nodeType === 3 && n.nodeValue.trim(); });
      if (written && px(el) < SMALLEST - .05) el.style.fontSize = SMALLEST + 'px';
    });
  }

  function fitNames() {
    all('.sheet *').forEach(function (el) {
      var style = getComputedStyle(el);
      var clamped = style.webkitLineClamp && style.webkitLineClamp !== 'none';
      if (!clamped && style.textOverflow !== 'ellipsis') return;
      var cut = function () { return clamped ? el.scrollHeight > el.clientHeight + 1 : el.scrollWidth > el.clientWidth + 1; };
      for (var size = px(el); cut() && size > SMALLEST; ) {
        size = Math.max(SMALLEST, size - .7);
        el.style.fontSize = size + 'px';
      }
      if (clamped && cut()) {
        el.style.webkitLineClamp = '3';
        el.style.lineHeight = '1.1';
      } else if (cut()) {
        el.style.whiteSpace = 'normal';
        el.style.overflowWrap = 'anywhere';
        el.style.lineHeight = '1.12';
      }
    });
  }

  /* The rows a block can be divided between, or null when it must stay whole. */
  function rowsOf(block) {
    if (block.tagName === 'TABLE') return block.tBodies[0] && Array.prototype.slice.call(block.tBodies[0].children);
    if (!/^(OL|UL)$/.test(block.tagName) || getComputedStyle(block).columnCount !== 'auto') return null;
    return Array.prototype.slice.call(block.children);
  }

  function shellOf(block, rows) {
    var shell = block.cloneNode(false), into = shell;
    if (block.tagName === 'TABLE') {
      if (block.tHead) shell.appendChild(block.tHead.cloneNode(true));
      into = shell.appendChild(document.createElement('tbody'));
    }
    rows.forEach(function (row) { into.appendChild(row); });
    return shell;
  }

  function continueOn(sheet) {
    var style = getComputedStyle(sheet);
    var limit = sheet.getBoundingClientRect().top + PAGE - parseFloat(style.paddingBottom) + 1;
    var below = function (el) { return el.getBoundingClientRect().bottom > limit; };
    var header = sheet.querySelector(':scope > header'), footer = sheet.querySelector(':scope > footer');
    var blocks = Array.prototype.filter.call(sheet.children, function (el) {
      return el !== header && el !== footer && getComputedStyle(el).position !== 'absolute';
    });
    var at = blocks.findIndex(below);
    if (at < 0) return null;
    var rows = rowsOf(blocks[at]), first = rows ? rows.findIndex(below) : -1, moved;
    if (first > 0) {
      moved = [shellOf(blocks[at], rows.slice(first))].concat(blocks.slice(at + 1));
    } else {
      while (at > 0 && /^H[2-4]$/.test(blocks[at - 1].tagName)) at--;
      if (at === 0) return null; /* one block taller than a page */
      moved = blocks.slice(at);
    }
    var next = sheet.cloneNode(false);
    next.classList.add('is-in');
    all(':scope > [data-art], :scope > [data-edge], :scope > [data-keep]', sheet).forEach(function (el) { next.appendChild(el.cloneNode(true)); });
    if (header) next.appendChild(header.cloneNode(true));
    moved.forEach(function (el) { next.appendChild(el); });
    if (footer) next.appendChild(footer.cloneNode(true));
    sheet.after(next);
    return next;
  }

  function run() {
    /* Measure at real size; designs shrink the page to the screen with --fit. */
    var fit = root.style.getPropertyValue('--fit');
    root.style.setProperty('--fit', '1');
    try {
      readable();
      fitNames();
      all('.sheet.flow').forEach(function (sheet) {
        for (var pages = 0; sheet && pages < 500; pages++) sheet = continueOn(sheet);
      });
    } finally {
      if (fit) root.style.setProperty('--fit', fit); else root.style.removeProperty('--fit');
      /* Pages whose text still doesn't fit: the server writes this in its log. */
      document.body.dataset.cut = all('.sheet').filter(function (s) { return s.scrollHeight > s.clientHeight + 2 && s.clientHeight > PAGE - 9; }).length;
      var ready = function () { document.body.dataset.ready = 'ok'; };
      if (!window.BOOK_PRESS) ready();
      else Promise.resolve().then(window.bookPress).then(ready, function (e) { document.body.dataset.pressError = String(e); ready(); });
    }
  }

  void document.body.offsetHeight; /* starts loading the fonts */
  if (document.fonts && document.fonts.ready) document.fonts.ready.then(run, run); else run();
})();
