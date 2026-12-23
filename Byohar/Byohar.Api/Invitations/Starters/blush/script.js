"use strict";
var _a, _b;
const data = window.INVITATION;
const date = (_a = data === null || data === void 0 ? void 0 : data.ceremony) === null || _a === void 0 ? void 0 : _a.date;
const daysLeft = document.getElementById('days-left');
if (daysLeft && date) {
    const start = new Date(date + 'T00:00:00+05:30').getTime();
    const days = Math.ceil((start - Date.now()) / 86400000);
    if (days > 1)
        daysLeft.textContent = data.t.daysToGo.replace('{n}', String(days));
    else if (days === 1)
        daysLeft.textContent = data.t.tomorrow;
    else if (days === 0)
        daysLeft.textContent = data.t.todayIsTheDay;
    daysLeft.hidden = days < 0;
}
function calendarDates(day, startTime) {
    const compact = (d) => d.toISOString().slice(0, 19).replace(/[-:]/g, '');
    const start = new Date(`${day}T${startTime || '00:00'}:00Z`);
    const end = new Date(start.getTime() + (startTime ? 3 : 24) * 3600 * 1000);
    const length = startTime ? 15 : 8;
    return `${compact(start).slice(0, length)}/${compact(end).slice(0, length)}`;
}
const calendar = document.getElementById('calendar');
if (calendar && date) {
    const params = new URLSearchParams({
        action: 'TEMPLATE',
        text: `${data.ceremony.title} · ${data.wedding.name}`,
        dates: calendarDates(date, data.ceremony.startTime),
        ctz: 'Asia/Kolkata',
        location: (_b = data.ceremony.location) !== null && _b !== void 0 ? _b : '',
        details: `${data.t.yourInvitation}: ${data.links.invitation}`,
    });
    calendar.href = `https://calendar.google.com/calendar/render?${params}`;
}
else {
    calendar === null || calendar === void 0 ? void 0 : calendar.remove();
}
