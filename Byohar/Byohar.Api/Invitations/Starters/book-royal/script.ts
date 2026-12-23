// Royal Bahi-Khata: fits the A4 pages to the screen, writes the couple's monogram,
// counts up the grand total and reveals pages as you scroll. Printing always shows everything.

interface ShagunBook {
  wedding: { name: string };
  totals: { cash: number; cashText: string };
}

const book = (window as unknown as { SHAGUN_BOOK?: ShagunBook }).SHAGUN_BOOK;
const root = document.documentElement;
root.classList.add('js');

/** A4 width in CSS pixels. */
const SHEET_WIDTH = (210 * 96) / 25.4;

function fit(): void {
  const room = Math.min(window.innerWidth, root.clientWidth) - 24;
  root.style.setProperty('--fit', String(Math.max(0.3, Math.min(1, room / SHEET_WIDTH))));
}
fit();
window.addEventListener('resize', fit);

/** "Aarav & Ananya" → A & A; "Sharma Wedding" → S. */
function monogram(name: string): string[] {
  return name
    .split(/\s*(?:&|\+|\band\b|\bweds\b|और|संग|,|\/)\s*/i)
    .map((part) => part.trim())
    .filter((part) => part.length > 0)
    .slice(0, 2)
    .map((part) => part.charAt(0).toUpperCase());
}

if (book) {
  const letters = monogram(book.wedding.name);
  document.querySelectorAll<HTMLElement>('[data-m1]').forEach((el) => (el.textContent = letters[0] ?? ''));
  document.querySelectorAll<HTMLElement>('[data-m2]').forEach((el) => (el.textContent = letters[1] ?? ''));
  if (letters.length < 2) document.querySelectorAll<HTMLElement>('[data-amp]').forEach((el) => (el.hidden = true));
}

const rupees = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 0 });
const counters = Array.from(document.querySelectorAll<HTMLElement>('[data-count]'));
const finals = new Map<HTMLElement, string>(counters.map((el) => [el, el.textContent ?? '']));

function countUp(el: HTMLElement): void {
  const target = Number(el.dataset.count);
  if (!isFinite(target) || target <= 0 || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const start = performance.now();
  const duration = 1800;
  const step = (now: number): void => {
    const t = Math.min(1, (now - start) / duration);
    const eased = 1 - Math.pow(1 - t, 4);
    el.textContent = t < 1 ? '₹' + rupees.format(Math.round(target * eased)) : finals.get(el) ?? '';
    if (t < 1) requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}

const sheets = Array.from(document.querySelectorAll<HTMLElement>('.sheet'));
function showAll(): void {
  sheets.forEach((s) => s.classList.add('is-in'));
  finals.forEach((text, el) => (el.textContent = text));
}

if ('IntersectionObserver' in window) {
  const seen = new IntersectionObserver(
    (items) => {
      for (const item of items) {
        if (!item.isIntersecting) continue;
        const sheet = item.target as HTMLElement;
        sheet.classList.add('is-in');
        sheet.querySelectorAll<HTMLElement>('[data-count]').forEach(countUp);
        seen.unobserve(sheet);
      }
    },
    { threshold: 0.12 },
  );
  sheets.forEach((s) => seen.observe(s));
} else {
  showAll();
}

window.addEventListener('beforeprint', showAll);
document.addEventListener('shagunbook:print', showAll);
