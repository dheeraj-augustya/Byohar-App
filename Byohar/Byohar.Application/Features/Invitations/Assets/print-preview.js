// Admin preview only. Waits for the Fit script, then scales the sheets to the window: the sheets keep
// their real size while they are measured, so the preview breaks lines exactly like the PDF.
(() => {
  const body = document.body;
  const scale = () => { body.style.transform = `scale(${innerWidth / body.offsetWidth})`; };
  const show = () => {
    if (!body.dataset.ready) return;
    watch.disconnect();
    scale();
    addEventListener('resize', scale);
    // The editor shows the "too much text" message.
    parent.postMessage({ printCard: body.dataset.ready }, '*');
  };
  const watch = new MutationObserver(show);
  watch.observe(body, { attributeFilter: ['data-ready'] });
  show();
})();
