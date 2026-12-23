"use strict";
const book = window.SHAGUN_BOOK;
const root = document.documentElement;
root.classList.add('js');
const SHEET_WIDTH = (210 * 96) / 25.4;
function fit() {
    const room = Math.min(window.innerWidth, root.clientWidth) - 24;
    root.style.setProperty('--fit', String(Math.max(0.3, Math.min(1, room / SHEET_WIDTH))));
}
fit();
window.addEventListener('resize', fit);
function monogram(name) {
    return name
        .split(/\s*(?:&|\+|\band\b|\bweds\b|और|संग|,|\/)\s*/i)
        .map((part) => part.trim())
        .filter((part) => part.length > 0)
        .slice(0, 2)
        .map((part) => part.charAt(0).toUpperCase());
}
if (book) {
    const letters = monogram(book.wedding.name);
    document.querySelectorAll('[data-m1]').forEach((el) => { var _a; return (el.textContent = (_a = letters[0]) !== null && _a !== void 0 ? _a : ''); });
    document.querySelectorAll('[data-m2]').forEach((el) => { var _a; return (el.textContent = (_a = letters[1]) !== null && _a !== void 0 ? _a : ''); });
    if (letters.length < 2)
        document.querySelectorAll('[data-amp]').forEach((el) => (el.hidden = true));
}
const rupees = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 0 });
const counters = Array.from(document.querySelectorAll('[data-count]'));
const finals = new Map(counters.map((el) => { var _a; return [el, (_a = el.textContent) !== null && _a !== void 0 ? _a : '']; }));
function countUp(el) {
    const target = Number(el.dataset.count);
    if (!isFinite(target) || target <= 0 || matchMedia('(prefers-reduced-motion: reduce)').matches)
        return;
    const start = performance.now();
    const duration = 1800;
    const step = (now) => {
        var _a;
        const t = Math.min(1, (now - start) / duration);
        const eased = 1 - Math.pow(1 - t, 4);
        el.textContent = t < 1 ? '₹' + rupees.format(Math.round(target * eased)) : (_a = finals.get(el)) !== null && _a !== void 0 ? _a : '';
        if (t < 1)
            requestAnimationFrame(step);
    };
    requestAnimationFrame(step);
}
const sheets = Array.from(document.querySelectorAll('.sheet'));
function showAll() {
    sheets.forEach((s) => s.classList.add('is-in'));
    finals.forEach((text, el) => (el.textContent = text));
}
if ('IntersectionObserver' in window) {
    const seen = new IntersectionObserver((items) => {
        for (const item of items) {
            if (!item.isIntersecting)
                continue;
            const sheet = item.target;
            sheet.classList.add('is-in');
            sheet.querySelectorAll('[data-count]').forEach(countUp);
            seen.unobserve(sheet);
        }
    }, { threshold: 0.12 });
    sheets.forEach((s) => seen.observe(s));
}
else {
    showAll();
}
window.addEventListener('beforeprint', showAll);
document.addEventListener('shagunbook:print', showAll);
