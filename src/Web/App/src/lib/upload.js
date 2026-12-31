// Reads the files that the course setter has chosen and stores a new version of the courses.
import { loadMap, readEvent, renderTiles } from '../core/core.js';
import { planBlocks, planLevels, tileName } from './tiles.js';

const PARALLEL_UPLOADS = 6;

const randomName = () => crypto.randomUUID();

async function digest(data) {
  const bytes = new Uint8Array(await crypto.subtle.digest('SHA-256', data));
  return [...bytes].map(byte => byte.toString(16).padStart(2, '0')).join('');
}

export async function openEventFile(file) {
  const event = await readEvent(file.name, new Uint8Array(await file.arrayBuffer()));
  if (event.courses.length === 0) throw new Error('V súbore nie sú žiadne trate.');
  return event;
}

// Draws the map and uploads it in pieces. Only pictures leave the computer, not the map file.
async function uploadMap(review, event, mapFile, data, onProgress) {
  onProgress('Čítam mapu', 0);
  const bounds = await loadMap(mapFile.name, data, event.mapType, event.mapDpi);
  const id = randomName();
  const levels = planLevels(bounds);
  const blocks = planBlocks(bounds, levels);
  const tiles = [];
  const uploads = new Set();
  let failure;

  try {
    for (const [index, block] of blocks.entries()) {
      onProgress('Kreslím a šifrujem mapu', index / blocks.length);
      for (const { x, y, blob } of await renderTiles(block)) {
        const name = tileName(block.level, block.column + x, block.row + y);
        tiles.push(name);
        if (uploads.size >= PARALLEL_UPLOADS) await Promise.race(uploads);
        if (failure) throw failure;
        const upload = blob.arrayBuffer()
          .then(buffer => review.putBlob(`${id}_${name}`, new Uint8Array(buffer)))
          .catch(error => { failure ??= error; })
          .finally(() => uploads.delete(upload));
        uploads.add(upload);
      }
    }
  } finally {
    // Also after an error, so that nothing is stored after the review has been deleted.
    await Promise.all(uploads);
  }
  if (failure) throw failure;
  return { id, bounds, levels, tiles };
}

let uploading = false;

// Uploads one version at a time, because Purple Pen in the worker has only one map loaded. Returns the name of its blob.
export async function uploadVersion(options) {
  if (uploading) throw new Error('Ešte sa nahráva predchádzajúca verzia.');
  uploading = true;
  try {
    return await upload(options);
  } finally {
    uploading = false;
  }
}

// "previous" is the content of the previous version, if there is one. Its map is used again when the file is the same, or when there is no file.
async function upload({ review, event, mapFile, previous, note, author, onProgress }) {
  let map = previous?.map;
  if (mapFile) {
    const data = new Uint8Array(await mapFile.arrayBuffer());
    const hash = `${await digest(data)} ${event.mapType} ${event.mapDpi}`;
    if (map?.hash !== hash) map = { hash, ...await uploadMap(review, event, mapFile, data, onProgress) };
  }

  onProgress('Ukladám trate', 1);
  const blob = randomName();
  await review.putBlob(blob, new TextEncoder().encode(JSON.stringify({ ...event, map })));
  await review.addEntry({ type: 'version', blob, note, author });
  return blob;
}
