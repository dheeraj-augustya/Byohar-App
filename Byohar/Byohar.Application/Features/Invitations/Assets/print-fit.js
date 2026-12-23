// Added by the system to every print card, not typed by the admin.
document.fonts.ready.then(() => {
  const joiner = document.documentElement.lang === 'hi' ? 'संग' : '&';
  // "Aarav & Ananya" becomes three lines; a long name shrinks to fit.
  document.querySelectorAll('[data-fit-names]').forEach((el) => {
    const names = el.textContent.trim().split(/\s+(?:&|and|weds|और|एवं|संग)\s+/i);
    el.textContent = '';
    names.forEach((name, i) => {
      if (i) el.append(Object.assign(document.createElement('span'), { className: 'amp', textContent: joiner }));
      const line = Object.assign(document.createElement('span'), { textContent: name });
      el.append(line);
      let size = parseFloat(getComputedStyle(line).fontSize);
      while (line.scrollWidth > el.clientWidth && size > 20) line.style.fontSize = --size + 'px';
    });
  });
  // A long list of functions shrinks, but never below 8 pt text.
  let ok = true;
  document.querySelectorAll('[data-fit-height]').forEach((el) => {
    const max = 160 * 96 / 25.4 - el.parentElement.querySelector('h2').offsetHeight - 60;
    let zoom = 1;
    while (el.getBoundingClientRect().height > max && zoom > 0.71) el.style.zoom = zoom -= 0.02;
    if (el.getBoundingClientRect().height > max) ok = false;
  });
  document.body.dataset.ready = ok ? 'ok' : 'too-long';
});
