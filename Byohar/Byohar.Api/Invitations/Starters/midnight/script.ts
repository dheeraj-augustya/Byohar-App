// Midnight Art Deco: a twinkling star field and a live countdown line.

type InvitationData = { ceremony: { date: string }; t: Record<string, string> };
const invite = (window as any).INVITATION as InvitationData;

const sky = document.getElementById('stars');
if (sky && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
  for (let i = 0; i < 90; i++) {
    const star = document.createElement('i');
    star.style.left = `${Math.random() * 100}%`;
    star.style.top = `${Math.random() * 100}%`;
    star.style.animationDelay = `${(Math.random() * 4).toFixed(2)}s`;
    star.style.transform = `scale(${(0.5 + Math.random()).toFixed(2)})`;
    sky.appendChild(star);
  }
}

const ticker = document.getElementById('ticker');
const when = invite?.ceremony?.date;
if (ticker && when) {
  const start = new Date(when + 'T00:00:00+05:30').getTime();
  const render = (): void => {
    const ms = start - Date.now();
    if (ms <= 0) {
      ticker.textContent = ms > -86_400_000 ? invite.t.todaySeeYou : '';
      return;
    }
    const d = Math.floor(ms / 86_400_000);
    const h = Math.floor((ms % 86_400_000) / 3_600_000);
    const m = Math.floor((ms % 3_600_000) / 60_000);
    ticker.textContent = invite.t.timeToGo.replace('{d}', String(d)).replace('{h}', String(h)).replace('{m}', String(m));
  };
  render();
  setInterval(render, 30_000);
}
