import test from 'node:test';
import assert from 'node:assert/strict';
const { localDay, dayKey, occursOn } = await import('../src/calendarDates.ts');
test('calendar dates retain their local day, including month and year boundaries', () => {
  for (const value of ['2026-01-01', '2026-12-31', '2028-02-29']) assert.equal(dayKey(localDay(value)), value);
});
test('multi-day calendar events include their start and exclude their end', () => {
  const event = { date: '2026-12-20', endExclusive: '2026-12-23' };
  assert.equal(occursOn(event, '2026-12-19'), false);
  assert.equal(occursOn(event, '2026-12-20'), true);
  assert.equal(occursOn(event, '2026-12-22'), true);
  assert.equal(occursOn(event, '2026-12-23'), false);
  assert.equal(occursOn({ date: '2026-12-20', endExclusive: null }, '2026-12-21'), false);
});
