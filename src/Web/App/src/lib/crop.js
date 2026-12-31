// Changes the rectangle that a map is cropped to: { left, right, bottom, top } in millimeters, with the Y axis pointing up.
const MIN_SIZE = 10;

const clamp = (value, min, max) => Math.min(Math.max(value, min), max);

// A rectangle in the middle, to start with.
export function startArea({ left, right, bottom, top }) {
  const x = (right - left) / 10;
  const y = (top - bottom) / 10;
  return { left: left + x, right: right - x, bottom: bottom + y, top: top - y };
}

// The rectangle between two corners, inside of the bounds and not too small. The first corner stays where it is if there is space.
function between(fixed, corner, bounds) {
  const side = (from, to, min, max) => {
    const size = Math.min(MIN_SIZE, max - min);
    const start = clamp(from, min, max);
    let end = clamp(to, min, max);
    if (Math.abs(end - start) < size) end = (to >= from && start + size <= max) || start - size < min ? start + size : start - size;
    return start < end ? [start, Math.min(end, max)] : [end, start];
  };
  const [left, right] = side(fixed.x, corner.x, bounds.left, bounds.right);
  const [bottom, top] = side(fixed.y, corner.y, bounds.bottom, bounds.top);
  return { left, right, bottom, top };
}

// Moves the rectangle, or only its right bottom corner.
export function moveArea(area, x, y, bounds, isResizing = false) {
  if (isResizing) return between({ x: area.left, y: area.top }, { x: Math.max(area.right + x, area.left), y: Math.min(area.bottom + y, area.top - 0.01) }, bounds);
  const dx = clamp(x, bounds.left - area.left, bounds.right - area.right);
  const dy = clamp(y, bounds.bottom - area.bottom, bounds.top - area.top);
  return { left: area.left + dx, right: area.right + dx, bottom: area.bottom + dy, top: area.top + dy };
}

const nearer = (value, a, b) => Math.abs(value - a) <= Math.abs(value - b) ? a : b;

// Starts dragging at a point: of the corner that is within "reach", of the whole rectangle, or of a new one, which isn't made
// before the point is farther than "reach". The middle of a small rectangle still moves it.
// Returns a function that gets the current point and the bounds, and returns the new rectangle.
export function dragArea(area, from, reach) {
  const { left, right, bottom, top } = area;
  const x = nearer(from.x, left, right);
  const y = nearer(from.y, bottom, top);
  const isInside = from.x > left && from.x < right && from.y > bottom && from.y < top;
  const isNear = (distance, size) => distance <= (isInside ? Math.min(reach, size / 3) : reach);
  if (isNear(Math.abs(x - from.x), right - left) && isNear(Math.abs(y - from.y), top - bottom)) {
    const opposite = { x: left + right - x, y: bottom + top - y };
    return (to, bounds) => between(opposite, to, bounds);
  }
  if (isInside)
    return (to, bounds) => moveArea(area, to.x - from.x, to.y - from.y, bounds);
  let isStarted = false;
  return (to, bounds) => {
    isStarted ||= Math.hypot(to.x - from.x, to.y - from.y) > reach;
    return isStarted ? between(from, to, bounds) : area;
  };
}

// The name of the file with the cropped map.
export const croppedName = name => name.replace(/(\.[^.]*)?$/, '-vyrez$1');
