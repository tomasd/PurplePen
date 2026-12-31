// Tools of the map while courses are being changed. "points" is how many clicks they need, and "least" how many are enough when it is open.
// "kind" is a control and "special" another object, both by their names in Purple Pen. The others work on what is selected.
const area = 'Klikaj na rohy, dvojklik ukončí.';
const line = 'Klikaj na body, dvojklik ukončí.';

export const TOOLS = [
  { kind: 'Normal', name: 'Kontrola', points: 1, hint: 'Klikni na miesto. Klik na bledú kontrolu pridá tú, ktorá už v lese je.' },
  { kind: 'Start', name: 'Štart', points: 1, hint: 'Klikni na miesto štartu alebo na iný štart.' },
  { kind: 'Finish', name: 'Cieľ', points: 1, hint: 'Klikni na miesto cieľa alebo na iný cieľ.' },
  { kind: 'CrossingPoint', name: 'Povinný priechod', points: 1, hint: 'Klikni na miesto priechodu.' },
  { kind: 'MapExchange', name: 'Výmena mapy', points: 1, onCourse: true, hint: 'Klikni na miesto výmeny mimo kontroly.' },
  { special: 'OOB', name: 'Zakázaná oblasť', points: Infinity, least: 3, hint: area },
  { special: 'Dangerous', name: 'Nebezpečná oblasť', points: Infinity, least: 3, hint: area },
  { special: 'Construction', name: 'Dočasná stavba', points: Infinity, least: 3, hint: area },
  { special: 'Boundary', name: 'Neprekročiteľná hranica', points: Infinity, least: 2, hint: line },
  { special: 'Forbidden', name: 'Zakázaná cesta', points: 1, hint: 'Klikni na cestu.' },
  { special: 'OptCrossing', name: 'Priechod', points: 1, hint: 'Klikni na miesto priechodu.' },
  { special: 'Water', name: 'Občerstvenie', points: 1, hint: 'Klikni na miesto.' },
  { special: 'FirstAid', name: 'Prvá pomoc', points: 1, hint: 'Klikni na miesto.' },
  { special: 'Text', name: 'Text', points: 2, hint: 'Klikni na dva protiľahlé rohy textu.' },
  { special: 'Line', name: 'Čiara', points: Infinity, least: 2, hint: line },
  { special: 'WhiteOut', name: 'Biela plocha', points: Infinity, least: 3, hint: area },
];

export const SPECIAL_NAMES = {
  ...Object.fromEntries(TOOLS.filter(tool => tool.special).map(tool => [tool.special, tool.name])),
  RegMark: 'Registračná značka', Rectangle: 'Obdĺžnik', Ellipse: 'Elipsa',
};

export const GAP = { op: 'gap', name: 'Prerušiť', points: 1, hint: 'Klikni na miesto, kde má byť medzera.' };
export const CLOSE_GAP = { op: 'closeGap', name: 'Zavrieť medzeru', points: 1, hint: 'Klikni na medzeru.' };
export const BEND = { op: 'bend', name: 'Pridať bod', points: 1, hint: 'Klikni na miesto, kadiaľ má čiara ísť.' };
export const REMOVE_BEND = { op: 'removeBend', name: 'Odstrániť bod', points: 1, hint: 'Klikni na bod.' };

const pairs = points => Array.from({ length: points.length / 2 }, (_, index) => ({ x: points[index * 2], y: points[index * 2 + 1] }));
const flat = points => points.flatMap(({ x, y }) => [x, y]);
const isClosed = special => ['OOB', 'Dangerous', 'Construction', 'WhiteOut'].includes(special.kind);
const isPoint = special => special.points.length === 2;
// Rectangles have only two corners.
export const hasFreePoints = special => isClosed(special) || special.kind === 'Boundary' || special.kind === 'Line';

// The points of the selected leg or object that can be dragged.
export function getHandles(leg, special) {
  if (leg) return pairs(leg.bends ?? []);
  return special && !isPoint(special) ? pairs(special.points) : [];
}

const nearest = (points, { x, y }) => points.reduce((best, point, index) =>
  Math.hypot(point.x - x, point.y - y) < Math.hypot(points[best].x - x, points[best].y - y) ? index : best, 0);

function distanceToSegment(point, a, b) {
  const [dx, dy] = [b.x - a.x, b.y - a.y];
  const part = Math.min(Math.max(((point.x - a.x) * dx + (point.y - a.y) * dy) / (dx * dx + dy * dy || 1), 0), 1);
  return Math.hypot(point.x - a.x - part * dx, point.y - a.y - part * dy);
}

// Adds a point into the closest side of an object.
function insertPoint(special, point) {
  const points = pairs(special.points);
  const sides = isClosed(special) ? points.length : points.length - 1;
  const distances = Array.from({ length: sides }, (_, index) => distanceToSegment(point, points[index], points[(index + 1) % points.length]));
  return points.toSpliced(distances.indexOf(Math.min(...distances)) + 1, 0, point);
}

// The change for Core/EventEditor.cs after clicks on the map with a tool. "target" is { course, control, courseControl, leg, special }, of
// which all but the course are what is selected. "existing" is a control that was clicked instead of a place. Null means that nothing changes.
export function makeChange(tool, points, target, existing) {
  const [point] = points;
  const { course, courseControl, control, leg, special } = target;
  if (tool.kind) {
    const place = leg ? { after: leg.fromCourseControl, before: leg.toCourseControl } : courseControl ? { after: courseControl } : {};
    return { op: 'addControl', kind: tool.kind, course: course || null, ...(existing ? { control: existing.id } : { x: point.x, y: point.y }), ...place };
  }
  if (tool.special) return { op: 'addSpecial', kind: tool.special, points: flat(points), text: tool.special === 'Text' ? 'Text' : undefined };

  const { x, y } = point;
  const ends = leg && { from: leg.from, to: leg.to };
  if (tool === GAP) return leg ? { op: 'addLegGap', ...ends, x, y } : { op: 'addControlGap', control: control.id, course: course || null, x, y };
  if (tool === CLOSE_GAP) return leg ? { op: 'removeLegGap', ...ends, x, y } : { op: 'removeControlGap', control: control.id, course: course || null, x, y };
  if (tool === BEND) return leg ? { op: 'addBend', ...ends, x, y } : { op: 'changeSpecial', special: special.id, points: flat(insertPoint(special, point)) };
  if (leg) return leg.bends.length ? { op: 'removeBend', ...ends, index: nearest(pairs(leg.bends), point) } : null;
  const corners = pairs(special.points);
  return corners.length > (isClosed(special) ? 3 : 2) ? { op: 'changeSpecial', special: special.id, points: flat(corners.toSpliced(nearest(corners, point), 1)) } : null;
}

// The change after something was dragged on the map, see MapView.svelte.
export function makeMove(what, dx, dy, { course, leg, special }) {
  const shift = ({ x, y }) => ({ x: x + dx, y: y + dy });
  if (what.control) return { op: 'moveControl', control: what.control, ...shift(course.controls.find(item => item.id === what.control)) };
  if (what.number !== undefined) {
    const number = course.numbers[what.number];
    return { op: 'moveNumber', control: number.control, courseControl: number.courseControl || null, course: course.id || null, ...shift(number) };
  }
  if (what.special) return { op: 'changeSpecial', special: special.id, points: flat(pairs(special.points).map(shift)) };
  if (leg) return { op: 'moveBend', from: leg.from, to: leg.to, index: what.handle, ...shift(pairs(leg.bends)[what.handle]) };
  const points = pairs(special.points);
  return { op: 'changeSpecial', special: special.id, points: flat(points.with(what.handle, shift(points[what.handle]))) };
}
