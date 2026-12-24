// Added by the system to every design made from artwork, before our other scripts.
// Splits the couple's names and makes text smaller, never below 8 pt, until it fits its box.
(() => {
  const couple = (text) => text.trim().split(/\s+(?:&|and|weds|और|एवं|संग)\s+/i);
  document.querySelectorAll('[data-couple]').forEach((el) => {
    const names = couple(el.textContent), part = el.dataset.couple;
    if (part !== 'lines') {
      el.textContent = names[part - 1] || '';
      return;
    }
    const joiner = document.documentElement.lang === 'hi' ? 'संग' : '&';
    el.textContent = '';
    names.forEach((name, i) => {
      if (i) el.append(Object.assign(document.createElement('span'), { className: 'aw-and', textContent: joiner }));
      el.append(Object.assign(document.createElement('span'), { textContent: name }));
    });
  });

  const fit = () => document.querySelectorAll('[data-box]').forEach((box) => {
    const inner = box.firstElementChild;
    const tooBig = () => inner.scrollWidth > box.clientWidth + 1 || inner.scrollHeight > box.clientHeight + 1;
    box.style.removeProperty('--k');
    if (box.dataset.box === 'shrink') {
      const least = 8 / parseFloat(getComputedStyle(box).getPropertyValue('--aw-pt'));
      for (let k = 1; tooBig() && k > least; ) box.style.setProperty('--k', k = Math.max(least, k * 0.97));
    }
    box.toggleAttribute('data-cut', tooBig());
  });
  void document.body.offsetHeight; // starts loading the fonts
  document.fonts.ready.then(fit, fit);
  let width = innerWidth;
  addEventListener('resize', () => { if (innerWidth !== width) { width = innerWidth; fit(); } });
})();
