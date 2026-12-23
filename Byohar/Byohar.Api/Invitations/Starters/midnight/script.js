"use strict";
var _a;
const invite = window.INVITATION;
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
const when = (_a = invite === null || invite === void 0 ? void 0 : invite.ceremony) === null || _a === void 0 ? void 0 : _a.date;
if (ticker && when) {
    const start = new Date(when + 'T00:00:00+05:30').getTime();
    const render = () => {
        const ms = start - Date.now();
        if (ms <= 0) {
            ticker.textContent = ms > -86400000 ? invite.t.todaySeeYou : '';
            return;
        }
        const d = Math.floor(ms / 86400000);
        const h = Math.floor((ms % 86400000) / 3600000);
        const m = Math.floor((ms % 3600000) / 60000);
        ticker.textContent = invite.t.timeToGo.replace('{d}', String(d)).replace('{h}', String(h)).replace('{m}', String(m));
    };
    render();
    setInterval(render, 30000);
}
