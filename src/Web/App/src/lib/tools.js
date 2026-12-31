// Tools of the map while courses are being changed. "points" is how many clicks they need, and "least" how many are enough when it is open.
// "key" chooses the tool from the keyboard, and "icon" is a path in a square of 16.
// "kind" is a control and "special" another object, both by their names in Purple Pen. The others work on what is selected.
const area = 'Klikaj na rohy, dvojklik ukončí.';
const line = 'Klikaj na body, dvojklik ukončí.';

export const TOOLS = [
  { kind: 'Normal', name: 'Kontrola', key: 'k', icon: 'M8 2.5a5.5 5.5 0 1 0 0 11a5.5 5.5 0 1 0 0-11z', points: 1, hint: 'Klikni na miesto. Klik na bledú kontrolu pridá tú, ktorá už v lese je.' },
  { kind: 'Start', name: 'Štart', key: 's', icon: 'M8 2.5L14 13H2z', points: 1, hint: 'Klikni na miesto štartu alebo na iný štart.' },
  { kind: 'Finish', name: 'Cieľ', key: 'c', icon: 'M8 2.5a5.5 5.5 0 1 0 0 11a5.5 5.5 0 1 0 0-11zM8 5.5a2.5 2.5 0 1 0 0 5a2.5 2.5 0 1 0 0-5z', points: 1, hint: 'Klikni na miesto cieľa alebo na iný cieľ.' },
  { kind: 'CrossingPoint', name: 'Povinný priechod', key: 'p', icon: 'M4 2q5 6 0 12M12 2q-5 6 0 12', points: 1, hint: 'Klikni na miesto priechodu.' },
  { kind: 'MapExchange', name: 'Výmena mapy', key: 'm', icon: 'M2 5h11l-2.5-2.5M14 11H3l2.5 2.5', points: 1, onCourse: true, hint: 'Klikni na miesto výmeny mimo kontroly.' },
  { special: 'OOB', name: 'Zakázaná oblasť', key: 'z', icon: 'M4 2v12M8 2v12M12 2v12', points: Infinity, least: 3, hint: area },
  { special: 'Dangerous', name: 'Nebezpečná oblasť', icon: 'M2 6l8 8M6 2l8 8M14 6l-8 8M10 2L2 10', points: Infinity, least: 3, hint: area },
  { special: 'Construction', name: 'Dočasná stavba', icon: 'M2.5 3.5h11v9h-11z', points: Infinity, least: 3, hint: area },
  { special: 'Boundary', name: 'Neprekročiteľná hranica', icon: 'M11 2L5 14', points: Infinity, least: 2, hint: line },
  { special: 'Forbidden', name: 'Zakázaná cesta', icon: 'M3 3l10 10M13 3L3 13', points: 1, hint: 'Klikni na cestu.' },
  { special: 'OptCrossing', name: 'Priechod', icon: 'M4 2q5 6 0 12M12 2q-5 6 0 12', points: 1, hint: 'Klikni na miesto priechodu.' },
  { special: 'Water', name: 'Občerstvenie', key: 'o', icon: 'M4 4a4 1.5 0 1 0 8 0a4 1.5 0 1 0-8 0l1 9.5h6L12 4', points: 1, hint: 'Klikni na miesto.' },
  { special: 'FirstAid', name: 'Prvá pomoc', icon: 'M6 2h4v4h4v4h-4v4H6v-4H2V6h4z', filled: true, points: 1, hint: 'Klikni na miesto.' },
  { special: 'Text', name: 'Text', key: 't', icon: 'M3 4.5v-2h10v2M8 2.5v11M6 13.5h4', points: 2, hint: 'Klikni na dva protiľahlé rohy textu.' },
  { special: 'Line', name: 'Čiara', icon: 'M2 12l4-7 4 5 4-7', points: Infinity, least: 2, hint: line },
  { special: 'WhiteOut', name: 'Biela plocha', icon: 'M5 2.5H2.5V5M11 2.5h2.5V5M5 13.5H2.5V11M11 13.5h2.5V11', points: Infinity, least: 3, hint: area },
];

export const SPECIAL_NAMES = {
  ...Object.fromEntries(TOOLS.filter(tool => tool.special).map(tool => [tool.special, tool.name])),
  RegMark: 'Registračná značka', Rectangle: 'Obdĺžnik', Ellipse: 'Elipsa',
};

export const GAP = { op: 'gap', name: 'Prerušiť', key: 'g', icon: 'M1 10.5l5-1.8M10 7.3l5-1.8', points: 1, hint: 'Klikni na miesto, kde má byť medzera.' };
export const CLOSE_GAP = { op: 'closeGap', name: 'Zavrieť medzeru', key: 'shift+g', icon: 'M1 10.5l14-5', points: 1, hint: 'Klikni na medzeru.' };
export const BEND = { op: 'bend', name: 'Pridať bod', key: 'b', icon: 'M2 11.5l6-7 6 7', points: 1, hint: 'Klikni na miesto, kadiaľ má čiara ísť.' };
export const REMOVE_BEND = { op: 'removeBend', name: 'Odstrániť bod', key: 'shift+b', icon: 'M1 13h14M5.5 3l5 5M10.5 3l-5 5', points: 1, hint: 'Klikni na bod.' };

export const SELECT = { name: 'Vybrať a\u00a0posúvať', key: 'v', icon: 'M4 2v11l3-3 2 4 1.6-.8-2-3.9H13z', filled: true };
export const describeKey = tool => tool.key?.replace('shift+', 'Shift+').replace(/.$/, letter => letter.toUpperCase());
export const nameWithKey = tool => tool.key ? `${tool.name} (${describeKey(tool)})` : tool.name;

// The tools that can change what is selected.
export function toolsFor(control, leg, special) {
  if (control) return control.kind === 'Normal' || control.kind === 'Finish' ? [GAP, CLOSE_GAP] : [];
  if (leg) return [BEND, ...(leg.bends.length ? [REMOVE_BEND] : []), GAP, ...(leg.hasGaps ? [CLOSE_GAP] : [])];
  return special && hasFreePoints(special) ? [BEND, REMOVE_BEND] : [];
}

// Purple Pen chooses these with Ctrl. A letter alone is enough here.
const WITH_CTRL = { a: 'k', b: 'b', 'shift+b': 'shift+b', g: 'g', 'shift+g': 'shift+g' };

// Finds the tool for a pressed key, of these tools.
export function findTool(event, tools) {
  if (event.altKey) return undefined;
  const pressed = (event.shiftKey ? 'shift+' : '') + event.key.toLowerCase();
  const key = event.ctrlKey || event.metaKey ? WITH_CTRL[pressed] : pressed;
  return tools.find(tool => tool.key && tool.key === key);
}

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
