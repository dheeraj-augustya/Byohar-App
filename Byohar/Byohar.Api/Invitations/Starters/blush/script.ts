// Blush Floral: days-left line and a "Save to calendar" link.

interface Ceremony { title: string; date: string; startTime?: string | null; location?: string | null }
const data = (window as any).INVITATION as { ceremony: Ceremony; wedding: { name: string }; links: { invitation: string }; t: Record<string, string> };

const date = data?.ceremony?.date;
const daysLeft = document.getElementById('days-left');
if (daysLeft && date) {
  const start = new Date(date + 'T00:00:00+05:30').getTime();
  const days = Math.ceil((start - Date.now()) / 86_400_000);
  if (days > 1) daysLeft.textContent = data.t.daysToGo.replace('{n}', String(days));
  else if (days === 1) daysLeft.textContent = data.t.tomorrow;
  else if (days === 0) daysLeft.textContent = data.t.todayIsTheDay;
  daysLeft.hidden = days < 0;
}

/** A 3-hour event when the start time is known, otherwise an all-day one (Google's date format). */
function calendarDates(day: string, startTime?: string | null): string {
  const compact = (d: Date) => d.toISOString().slice(0, 19).replace(/[-:]/g, '');
  const start = new Date(`${day}T${startTime || '00:00'}:00Z`);
  const end = new Date(start.getTime() + (startTime ? 3 : 24) * 3600 * 1000);
  const length = startTime ? 15 : 8;
  return `${compact(start).slice(0, length)}/${compact(end).slice(0, length)}`;
}

const calendar = document.getElementById('calendar') as HTMLAnchorElement | null;
if (calendar && date) {
  const params = new URLSearchParams({
    action: 'TEMPLATE',
    text: `${data.ceremony.title} · ${data.wedding.name}`,
    dates: calendarDates(date, data.ceremony.startTime),
    ctz: 'Asia/Kolkata',
    location: data.ceremony.location ?? '',
    details: `${data.t.yourInvitation}: ${data.links.invitation}`,
  });
  calendar.href = `https://calendar.google.com/calendar/render?${params}`;
} else {
  calendar?.remove();
}
