/* Shagun book: "Save as PDF" opens the browser's print window. Designs may listen for
   "shagunbook:print" to get ready (open every section, stop animations). */
(function () {
  var tools = document.getElementById('book-tools');
  var hint = document.getElementById('book-hint');
  if (!tools) return;
  var timer;
  function say(text) {
    hint.textContent = text;
    hint.hidden = false;
    clearTimeout(timer);
    timer = setTimeout(function () { hint.hidden = true; }, 7000);
  }
  tools.addEventListener('click', function (e) {
    var button = e.target.closest('button[data-action="pdf"]');
    if (!button) return;
    document.dispatchEvent(new CustomEvent('shagunbook:print'));
    document.documentElement.classList.add('book-printing');
    say(hint.dataset.print);
    setTimeout(function () {
      try { window.print(); } catch (err) { say(hint.dataset.help); }
    }, 60);
  });
  window.addEventListener('afterprint', function () {
    document.documentElement.classList.remove('book-printing');
  });
})();
