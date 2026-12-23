"use strict";
var _a, _b, _c, _d, _e, _f, _g;
const invitation = window.INVITATION || {};
const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
const doors = document.getElementById('doors');
const seal = document.getElementById('seal');
function openDoors() {
    if (!doors || doors.classList.contains('open'))
        return;
    doors.classList.add('open');
    document.body.classList.add('is-open');
    showPetals(6500);
    setTimeout(() => { doors.style.display = 'none'; }, 1700);
}
seal === null || seal === void 0 ? void 0 : seal.addEventListener('click', openDoors);
if (location.hash === '#open' || window.name === 'open')
    openDoors();
window.addEventListener('invitation:capture', () => {
    if (doors && !doors.classList.contains('open')) {
        doors.classList.add('open');
        doors.style.display = 'none';
    }
    document.body.classList.add('is-open');
    document.querySelectorAll('.reveal').forEach((el) => el.classList.add('shown'));
});
const countdown = document.getElementById('countdown');
const todayNote = document.getElementById('today');
const ceremonyDate = ((_a = invitation.ceremony) === null || _a === void 0 ? void 0 : _a.date) || '';
if (countdown && ceremonyDate) {
    const start = new Date(ceremonyDate + 'T00:00:00+05:30').getTime();
    const end = start + 24 * 3600 * 1000;
    const units = {};
    countdown.querySelectorAll('[data-unit]').forEach((el) => { units[el.dataset.unit] = el; });
    const pad = (n) => String(n).padStart(2, '0');
    const tick = () => {
        const now = Date.now();
        if (now >= start) {
            countdown.hidden = true;
            if (todayNote)
                todayNote.hidden = now >= end;
            return;
        }
        countdown.hidden = false;
        let s = Math.floor((start - now) / 1000);
        const d = Math.floor(s / 86400);
        s -= d * 86400;
        const h = Math.floor(s / 3600);
        s -= h * 3600;
        const m = Math.floor(s / 60);
        s -= m * 60;
        if (units.days)
            units.days.textContent = pad(d);
        if (units.hours)
            units.hours.textContent = pad(h);
        if (units.minutes)
            units.minutes.textContent = pad(m);
        if (units.seconds)
            units.seconds.textContent = pad(s);
    };
    tick();
    setInterval(tick, 1000);
}
function calendarDates(day, startTime) {
    const compact = (d) => d.toISOString().slice(0, 19).replace(/[-:]/g, '');
    const start = new Date(`${day}T${startTime || '00:00'}:00Z`);
    const end = new Date(start.getTime() + (startTime ? 3 : 24) * 3600 * 1000);
    const length = startTime ? 15 : 8;
    return `${compact(start).slice(0, length)}/${compact(end).slice(0, length)}`;
}
const calendar = document.getElementById('calendar');
if (calendar && ceremonyDate) {
    const params = new URLSearchParams({
        action: 'TEMPLATE',
        text: `${invitation.ceremony.title} · ${(_c = (_b = invitation.wedding) === null || _b === void 0 ? void 0 : _b.name) !== null && _c !== void 0 ? _c : ''}`,
        dates: calendarDates(ceremonyDate, invitation.ceremony.startTime),
        ctz: 'Asia/Kolkata',
        location: invitation.ceremony.location || '',
        details: `${(_e = (_d = invitation.t) === null || _d === void 0 ? void 0 : _d.yourInvitation) !== null && _e !== void 0 ? _e : ''}: ${(_g = (_f = invitation.links) === null || _f === void 0 ? void 0 : _f.invitation) !== null && _g !== void 0 ? _g : ''}`,
    });
    calendar.href = `https://calendar.google.com/calendar/render?${params}`;
}
else if (calendar) {
    calendar.remove();
}
const observer = new IntersectionObserver((entries) => {
    entries.forEach((e) => { if (e.isIntersecting) {
        e.target.classList.add('shown');
        observer.unobserve(e.target);
    } });
}, { threshold: 0.15 });
document.querySelectorAll('.reveal').forEach((el) => observer.observe(el));
function showPetals(duration) {
    const canvas = document.getElementById('petals');
    const ctx = canvas === null || canvas === void 0 ? void 0 : canvas.getContext('2d');
    if (!canvas || !ctx || reduceMotion)
        return;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const resize = () => { canvas.width = innerWidth * dpr; canvas.height = innerHeight * dpr; };
    resize();
    addEventListener('resize', resize);
    const colors = ['#e8536b', '#f08a5d', '#f4c04e', '#c2185b', '#ffb3c1'];
    const petals = Array.from({ length: 70 }, () => ({
        x: Math.random() * canvas.width,
        y: -Math.random() * canvas.height,
        r: (6 + Math.random() * 8) * dpr,
        vy: (1 + Math.random() * 1.6) * dpr,
        sway: Math.random() * Math.PI * 2,
        spin: Math.random() * Math.PI,
        color: colors[Math.floor(Math.random() * colors.length)],
    }));
    const stopAt = performance.now() + duration;
    const frame = (now) => {
        ctx.clearRect(0, 0, canvas.width, canvas.height);
        let alive = 0;
        for (const p of petals) {
            p.y += p.vy;
            p.sway += 0.02;
            p.spin += 0.03;
            p.x += Math.sin(p.sway) * 0.8 * dpr;
            if (p.y > canvas.height + 20) {
                if (now > stopAt)
                    continue;
                p.y = -20;
                p.x = Math.random() * canvas.width;
            }
            alive++;
            ctx.save();
            ctx.translate(p.x, p.y);
            ctx.rotate(p.spin);
            ctx.fillStyle = p.color;
            ctx.globalAlpha = 0.85;
            ctx.beginPath();
            ctx.ellipse(0, 0, p.r, p.r * 0.55, 0, 0, Math.PI * 2);
            ctx.fill();
            ctx.restore();
        }
        if (alive > 0)
            requestAnimationFrame(frame);
        else
            ctx.clearRect(0, 0, canvas.width, canvas.height);
    };
    requestAnimationFrame(frame);
}
