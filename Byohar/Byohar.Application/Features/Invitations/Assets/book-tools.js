/* Shagun book: the PDF is made on the server, so it is the same file on every phone and computer. */
(function () {
  var hint = document.getElementById('book-hint');
  var button = document.querySelector('#book-tools [data-action="pdf"]');
  if (!button || !hint) return;
  var timer;
  button.addEventListener('click', function (e) {
    if (!hint.hidden) { e.preventDefault(); return; } /* already being made */
    hint.textContent = hint.dataset.making;
    hint.hidden = false;
    clearTimeout(timer);
    timer = setTimeout(function () { hint.hidden = true; }, 12000);
  });
})();
