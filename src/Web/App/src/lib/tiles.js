// The map is stored as pictures (tiles) in several resolutions.
export const TILE = 512;
const RESOLUTIONS = [16, 8, 4, 2, 1]; // pixels per millimeter of the map
const BLOCK = 4; // tiles drawn at once in each direction

// Plans the drawing of a map. Coordinates of tiles start at the top left corner of the bounds.
export function planLevels(bounds) {
  return RESOLUTIONS.map(pixelsPerMm => ({
    pixelsPerMm,
    columns: Math.ceil((bounds.right - bounds.left) * pixelsPerMm / TILE),
    rows: Math.ceil((bounds.top - bounds.bottom) * pixelsPerMm / TILE),
  })).filter((level, index, all) => index === 0 || all[index - 1].columns * all[index - 1].rows > 4);
}

export function planBlocks(bounds, levels) {
  const blocks = [];
  levels.forEach(({ pixelsPerMm, columns, rows }, level) => {
    for (let row = 0; row < rows; row += BLOCK) {
      for (let column = 0; column < columns; column += BLOCK) {
        blocks.push({
          level, row, column, pixelsPerMm, tile: TILE, count: BLOCK,
          left: bounds.left + column * TILE / pixelsPerMm,
          top: bounds.top - row * TILE / pixelsPerMm,
        });
      }
    }
  });
  return blocks;
}

export const tileName = (level, column, row) => `${level}-${column}-${row}`;

// Chooses the coarsest level that is still sharp.
export function chooseLevel(levels, pixelsPerMm) {
  let best = 0;
  levels.forEach((level, index) => { if (level.pixelsPerMm >= pixelsPerMm * 0.8) best = index; });
  return best;
}

// Lists the tiles of a level that lie in an area given in millimeters.
export function tilesInArea(map, level, area) {
  const { pixelsPerMm, columns, rows } = map.levels[level];
  const size = TILE / pixelsPerMm;
  const first = (value, limit) => Math.min(Math.max(Math.floor(value), 0), limit);
  const result = [];
  for (let row = first((map.bounds.top - area.top) / size, rows); row < rows && map.bounds.top - row * size > area.bottom; row++) {
    for (let column = first((area.left - map.bounds.left) / size, columns); column < columns && map.bounds.left + column * size < area.right; column++) {
      const name = tileName(level, column, row);
      if (map.tiles.includes(name))
        result.push({ name, size, left: map.bounds.left + column * size, top: map.bounds.top - row * size });
    }
  }
  return result;
}
