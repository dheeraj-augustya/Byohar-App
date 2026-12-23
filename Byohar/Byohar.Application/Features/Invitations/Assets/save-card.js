/* "Download card": turns the guest's invitation page into one tall image they can keep or forward.
 *
 * How a design takes part (all optional):
 *  - window "invitation:capture" fires just before the picture is taken. Use it to skip an intro
 *    and show anything that normally appears on scroll. "invitation:captured" fires afterwards.
 *  - While capturing, <html> has the class "inv-capturing" and every animation is switched off.
 *  - Elements with data-capture="hide" (buttons, links) are left out of the image.
 */
(function () {
  'use strict';
  var button = document.getElementById('inv-save');
  var sheet = document.getElementById('inv-sheet');
  var lib = window.htmlToImage;
  if (!button || !sheet || !lib) return;

  var root = document.documentElement;
  var shot = sheet.querySelector('.inv-shot');
  var hint = sheet.querySelector('.inv-hint');
  var title = sheet.querySelector('h2');
  var download = sheet.querySelector('[data-action="download"]');
  var share = sheet.querySelector('[data-action="share"]');
  var close = sheet.querySelector('.inv-close');
  var isAppleMobile = /iP(hone|ad|od)/.test(navigator.userAgent) ||
    (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  var busy = false;
  var file = null;
  var objectUrl = '';

  function fileName() {
    var meta = document.querySelector('meta[name="invitation-file"]');
    var name = (meta && meta.content || 'Invitation').replace(/[\\/:*?"<>|#%]+/g, '').replace(/\s+/g, ' ').trim();
    return name.slice(0, 90) + '.jpg';
  }

  function isTransparent(colour) {
    return !colour || colour === 'transparent' || /rgba\(.*,\s*0\)$/.test(colour);
  }

  function pageBackground() {
    var body = getComputedStyle(document.body).backgroundColor;
    if (!isTransparent(body)) return body;
    var html = getComputedStyle(root).backgroundColor;
    return isTransparent(html) ? '#ffffff' : html;
  }

  // Font services list every subset of every weight (Google Fonts: often 100+ files). Only the
  // faces this page actually loaded are drawn, so embed just those: a smaller, much faster picture.
  function usedFontCss(css) {
    var used = {};
    var count = 0;
    document.fonts.forEach(function (face) {
      if (face.status !== 'loaded') return;
      used[fontKey(face.family, face.style, face.weight, face.unicodeRange)] = true;
      count++;
    });
    if (!count) return css;
    return css.replace(/@font-face\s*{[^}]*}/g, function (rule) {
      var key = fontKey(read(rule, 'font-family'), read(rule, 'font-style') || 'normal',
        read(rule, 'font-weight') || '400', read(rule, 'unicode-range') || 'U+0-10FFFF');
      return used[key] ? rule : '';
    });
  }

  function read(rule, property) {
    var match = new RegExp(property + '\\s*:\\s*([^;}]+)').exec(rule);
    return match ? match[1].trim() : '';
  }

  // The same face can be written differently (quotes, "bold" or 700, U+0000-00FF or U+0-FF).
  function fontKey(family, style, weight, range) {
    var w = String(weight).trim().toLowerCase();
    if (w === 'normal') w = '400';
    if (w === 'bold') w = '700';
    var ranges = String(range).split(',').map(function (part) {
      var bounds = part.trim().replace(/^u\+/i, '').split('-');
      var from = parseInt(bounds[0].replace(/\?/g, '0'), 16);
      var to = bounds.length > 1 ? parseInt(bounds[1], 16) : parseInt(bounds[0].replace(/\?/g, 'f'), 16);
      return from + '-' + to;
    }).sort().join(',');
    return [String(family).replace(/["']/g, '').trim().toLowerCase(), String(style).trim().toLowerCase(), w, ranges].join('|');
  }

  function nextFrame() {
    return new Promise(function (resolve) { requestAnimationFrame(function () { requestAnimationFrame(resolve); }); });
  }

  function keep(node) {
    if (node.nodeType !== 1) return true;
    if (node.id === 'inv-save' || node.id === 'inv-sheet') return false;
    return node.getAttribute('data-capture') !== 'hide';
  }

  function openSheet(state) {
    sheet.hidden = false;
    sheet.setAttribute('data-state', state);
    title.textContent = sheet.getAttribute('data-' + state); // working, ready or error, in the card's language
    download.hidden = state !== 'ready';
    share.hidden = state !== 'ready' || !canShare();
    hint.hidden = state !== 'ready';
  }

  function closeSheet() {
    sheet.hidden = true;
    button.focus();
  }

  function canShare() {
    try { return !!(file && navigator.canShare && navigator.canShare({ files: [file] })); } catch (e) { return false; }
  }

  async function capture() {
    var wide = window.innerWidth > 560;
    root.classList.add('inv-capturing');
    if (wide) root.classList.add('inv-narrow');
    window.dispatchEvent(new CustomEvent('invitation:capture'));
    try {
      // Let the design show everything, then wait for any font that only now came into view.
      await nextFrame();
      if (document.fonts && document.fonts.ready) await document.fonts.ready;

      var node = document.body;
      var width = node.offsetWidth;
      var height = Math.max(node.scrollHeight, node.offsetHeight);
      // Always twice the screen size, so the card stays sharp on any phone. Phones limit how big a
      // picture can be, so very long cards are drawn a little smaller.
      var ratio = Math.max(1, Math.min(2, 14000 / height));
      var options = {
        width: width,
        height: height,
        pixelRatio: ratio,
        backgroundColor: pageBackground(),
        style: { margin: '0', transform: 'none' },
        filter: keep,
        imagePlaceholder: 'data:image/gif;base64,R0lGODlhAQABAAAAACH5BAEKAAEALAAAAAABAAEAAAICTAEAOw==',
      };
      options.fontEmbedCSS = document.fonts ? usedFontCss(await lib.getFontEmbedCSS(node, options)) : undefined;
      // Safari sometimes leaves fonts and images out of the first drawing; the second one is complete.
      if (isAppleMobile || /^((?!chrome|android).)*safari/i.test(navigator.userAgent)) await lib.toCanvas(node, options);
      var canvas = await lib.toCanvas(node, options);
      // JPEG keeps a tall card to a size WhatsApp sends quickly (PNG is several times larger).
      return await new Promise(function (resolve) { canvas.toBlob(resolve, 'image/jpeg', 0.88); });
    } finally {
      root.classList.remove('inv-capturing', 'inv-narrow');
      window.dispatchEvent(new CustomEvent('invitation:captured'));
    }
  }

  button.addEventListener('click', async function () {
    if (busy) return;
    busy = true;
    button.setAttribute('aria-busy', 'true');
    shot.textContent = '';
    openSheet('working');
    try {
      var blob = await capture();
      if (!blob) throw new Error('No image');
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      objectUrl = URL.createObjectURL(blob);
      file = new File([blob], fileName(), { type: 'image/jpeg' });

      var img = new Image();
      img.alt = sheet.getAttribute('data-ready');
      img.src = objectUrl;
      shot.appendChild(img);
      download.href = objectUrl;
      download.setAttribute('download', file.name);
      hint.textContent = sheet.getAttribute(isAppleMobile ? 'data-hint-apple' : 'data-hint');
      openSheet('ready');
      (canShare() && isAppleMobile ? share : download).focus();
    } catch (error) {
      var message = document.createElement('p');
      message.className = 'inv-error';
      message.textContent = sheet.getAttribute('data-failed');
      shot.appendChild(message);
      openSheet('error');
      if (window.console) console.error('Download card failed', error);
    } finally {
      busy = false;
      button.removeAttribute('aria-busy');
    }
  });

  share.addEventListener('click', async function () {
    if (!canShare()) return;
    try {
      await navigator.share({ files: [file], title: document.title });
    } catch (error) {
      if (error && error.name !== 'AbortError') download.click();
    }
  });

  close.addEventListener('click', closeSheet);
  sheet.addEventListener('click', function (event) { if (event.target === sheet && !busy) closeSheet(); });
  document.addEventListener('keydown', function (event) { if (event.key === 'Escape' && !sheet.hidden && !busy) closeSheet(); });
})();
