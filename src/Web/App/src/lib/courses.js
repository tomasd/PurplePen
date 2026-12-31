// Questions about the courses that Purple Pen has written, see Core/EventWriter.cs.
export function controlLabel(control) {
  if (control.kind === 'Start') return 'Štart';
  if (control.kind === 'Finish') return 'Cieľ';
  if (control.kind === 'MapExchange') return 'Výmena mapy';
  if (control.kind === 'MapIssue') return 'Výdaj mapy';
  if (control.kind !== 'Normal') return 'Povinný priechod';
  return control.number ? `${control.number} (${control.code})` : control.code;
}

const optional = value => value === undefined ? [] : [value];

// The text that changes when anything important on the course changes, including its map. Approvals keep it, so what was added to it
// later is there only when a course has it.
export const fingerprint = course => JSON.stringify([
  course.mapHash, course.kind, course.climb,
  course.controls.map(control => [control.id, control.kind, control.code, control.x, control.y, control.text, control.symbols, control.size, control.points, ...optional(control.drawing)]),
  course.legs.map(leg => leg.lines.map(line => [line.flagged, line.points, ...optional(line.hidden)])),
  ...optional(course.objects),
]);

// Purple Pen can give the ID of a deleted control to a new one. Then both the code and the place are different.
const isSameControl = (a, b) => a.id === b.id && (a.code === b.code || (a.x === b.x && a.y === b.y));

const distance = (a, b, mapScale) => Math.round(Math.hypot(a.x - b.x, a.y - b.y) * mapScale / 1000);

// Compares two versions of a course. Returns null when they are the same.
export function compareCourses(before, after, mapScale) {
  if (!before) return { isNew: true, added: [], removed: [], moved: [], reordered: false, newObjects: false, newMap: false };
  if (fingerprint(before) === fingerprint(after)) return null;

  const old = new Map(before.controls.map(control => [control.id, control]));
  const current = new Map(after.controls.map(control => [control.id, control]));
  const isIn = (control, other) => other.has(control.id) && isSameControl(control, other.get(control.id));
  const kept = (list, other) => list.controls.filter(control => isIn(control, other)).map(control => control.id).join();
  return {
    isNew: false,
    added: [...current.values()].filter(control => !isIn(control, old)),
    removed: [...old.values()].filter(control => !isIn(control, current)),
    moved: [...current.values()].filter(control => isIn(control, old))
      .map(control => ({ control, from: old.get(control.id), meters: distance(old.get(control.id), control, mapScale) }))
      .filter(({ control, from }) => control.x !== from.x || control.y !== from.y),
    reordered: kept(before, current) !== kept(after, old),
    newObjects: String(before.objects) !== String(after.objects),
    newMap: before.mapHash !== after.mapHash,
  };
}

// Shows a course as if one of its controls was moved by a distance, before Purple Pen has drawn it.
export function moveControl(course, id, dx, dy) {
  const shift = item => ({ ...item, x: item.x + dx, y: item.y + dy });
  const shiftPoint = (line, index) => ({ ...line, points: line.points.with(index, line.points[index] + dx).with(index + 1, line.points[index + 1] + dy) });
  const shiftLeg = leg => {
    const lines = [...leg.lines];
    if (leg.from === id) lines[0] = shiftPoint(lines[0], 0);
    if (leg.to === id) lines[lines.length - 1] = shiftPoint(lines.at(-1), lines.at(-1).points.length - 2);
    return { ...leg, lines };
  };
  return {
    ...course,
    controls: course.controls.map(control => control.id === id ? shift(control) : control),
    numbers: course.numbers.map(number => number.control === id ? shift(number) : number),
    legs: course.legs.map(leg => leg.from === id || leg.to === id ? shiftLeg(leg) : leg),
  };
}

// Finds where a comment belongs on the current version. "missing" means that its control or leg is gone.
export function locate(anchor, course) {
  if (!course) return { missing: true };
  if (anchor.kind === 'course') return {};
  if (anchor.kind === 'control') {
    const control = course.controls.find(item =>
      item.id === anchor.control && (anchor.code === undefined || isSameControl(item, { ...anchor, id: item.id })));
    return control ? { x: control.x, y: control.y } : { missing: true };
  }
  const leg = course.legs.find(item => item.from === anchor.from && item.to === anchor.to);
  return leg ? legMiddle(leg) : { missing: true };
}

export function legMiddle(leg) {
  const line = leg.lines.reduce((longest, item) => item.points.length > longest.points.length ? item : longest);
  const count = line.points.length / 2;
  if (count === 2)
    return { x: (line.points[0] + line.points[2]) / 2, y: (line.points[1] + line.points[3]) / 2 };
  const middle = Math.floor(count / 2);
  return { x: line.points[middle * 2], y: line.points[middle * 2 + 1] };
}

export function anchorLabel(anchor, course) {
  if (anchor.kind === 'course') return 'Celá trať';
  const label = id => {
    const control = course?.controls.find(item => item.id === id);
    return control ? controlLabel(control) : null;
  };
  if (anchor.kind === 'control') {
    const text = locate(anchor, course).missing ? anchor.label : label(anchor.control);
    return /^(Štart|Cieľ|Výmena|Výdaj|Povinný)/.test(text) ? text : `Kontrola ${text}`;
  }
  const [from, to] = [label(anchor.from), label(anchor.to)];
  return `Úsek ${from && to ? `${from} → ${to}` : anchor.label}`;
}

// Names of the other courses that use the same control or leg.
export function sharedWith(anchor, course, courses) {
  const uses = anchor.kind === 'control'
    ? item => item.controls.some(control => control.id === anchor.control)
    : item => item.legs.some(leg => leg.from === anchor.from && leg.to === anchor.to);
  return courses.filter(item => item.id !== course.id && uses(item)).map(item => item.name);
}
