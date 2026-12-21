// Calendar dates are date-only values, not UTC timestamps.
export function localDay(value: string): Date {
  const [year, month, day] = value.split("-").map(Number);
  return new Date(year!, month! - 1, day!);
}
export function dayKey(date: Date): string {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
}
export interface CalendarEvent { title: string; date: string; endExclusive: string | null; kind: string; url: string }
export function occursOn(event: CalendarEvent, date: string): boolean {
  return event.date <= date && (event.endExclusive ? date < event.endExclusive : date === event.date);
}
