// Calculations for the plan of courses. Times are in minutes and paces in seconds per kilometer.
// The pace is the one in the terrain. It already contains usual climb, which isn't known before the course is drawn.

// An estimate isn't more accurate than this, so it is shown as a range.
const UNCERTAINTY = 0.1;

export const FORMATS = { long: 'Long', middle: 'Middle', sprint: 'Šprint' };

// Returns { low, high } in minutes, or null when it can't be estimated.
export function estimate(course, pace) {
  if (!pace || !course.length) return null;
  const minutes = course.length / 1000 * pace / 60;
  return { low: Math.round(minutes * (1 - UNCERTAINTY)), high: Math.round(minutes * (1 + UNCERTAINTY)) };
}

// The length that a course should have, in meters, or null.
export const plannedLength = (target, pace) => target && pace ? target * 60 / pace * 1000 : null;

// The pace that the winner needs for the target time, or null.
export const neededPace = (course, target) => target && course.length ? target * 60 / (course.length / 1000) : null;

// 'short' when the winner will be faster than the target, 'long' when slower, or null.
export function missesTarget(range, target) {
  if (!range || !target) return null;
  return range.high < target ? 'short' : range.low > target ? 'long' : null;
}

// What to look at on a course. Values are null when the course has no legs, such as a score course.
export function courseFacts(course) {
  const places = new Map(course.controls.map(control => [control.id, control]));
  const controls = new Set(course.controls.filter(control => control.kind === 'Normal').map(control => control.id)).size;
  const { legs } = course;
  if (legs.length === 0) return { controls, longest: null, averageLeg: null, averageTurn: null };

  const turns = legs.slice(1).flatMap((leg, index) => {
    const before = legs[index];
    const [a, b, c] = [before.from, leg.from, leg.to].map(id => places.get(id));
    if (before.to !== leg.from || !a || !b || !c) return [];
    const angle = Math.atan2(c.y - b.y, c.x - b.x) - Math.atan2(b.y - a.y, b.x - a.x);
    return [Math.abs(Math.atan2(Math.sin(angle), Math.cos(angle))) * 180 / Math.PI];
  });
  const average = numbers => numbers.length ? Math.round(numbers.reduce((sum, number) => sum + number, 0) / numbers.length) : null;
  return {
    controls,
    longest: legs.reduce((longest, leg) => leg.length > longest.length ? leg : longest),
    averageLeg: average(legs.map(leg => leg.length)),
    averageTurn: average(turns),
  };
}

// Reads "95" or "1:35" (hours and minutes). Returns null for an empty text, and undefined when it isn't a time.
export function parseTarget(text) {
  return parse(text, /^(\d{1,3})$/, 1, 600);
}

// Reads "5:15" or "5" (minutes per kilometer) as seconds.
export function parsePace(text) {
  const minutes = /^\d{1,2}$/.test(text.trim()) ? `${text.trim()}:00` : text;
  return parse(minutes, null, 120, 1800);
}

function parse(text, plain, min, max) {
  const trimmed = text.trim();
  if (!trimmed) return null;
  const pair = /^(\d{1,2}):([0-5]\d)$/.exec(trimmed);
  const value = pair ? pair[1] * 60 + Number(pair[2]) : plain?.test(trimmed) ? Number(trimmed) : NaN;
  return value >= min && value <= max ? value : undefined;
}

export const formatPace = seconds => {
  const whole = Math.round(seconds);
  return `${Math.floor(whole / 60)}:${String(whole % 60).padStart(2, '0')}`;
};
