// Runs Purple Pen in a web worker, so that long calculations don't block the page.
// Receives { id, name, args } and answers { id, result } or { id, error, failedStart }.
let starting;

async function start() {
  const base = new URL('/core/', self.location.origin);
  const { dotnet } = await import(/* @vite-ignore */ `${base}_framework/dotnet.js`);
  const { getAssemblyExports, getConfig } = await dotnet.create();
  const core = (await getAssemblyExports(getConfig().mainAssemblyName)).PurplePen.Web.Program;

  const files = await (await fetch(`${base}data/files.json`)).json();
  await Promise.all(files.map(async file => {
    const response = await fetch(`${base}data/${file}`);
    if (!response.ok) throw new Error(`${file}: ${response.status}`);
    core.WriteFile(file, new Uint8Array(await response.arrayBuffer()));
  }));
  core.Initialize();
  return core;
}

// Draws a block of the map and cuts it into tiles. Returns [{ x, y, blob }] without the tiles that are blank.
async function renderTiles(core, { left, top, pixelsPerMm, tile, count }) {
  const pixels = core.RenderMap(left, top, tile * count, pixelsPerMm);
  const block = new OffscreenCanvas(tile * count, tile * count);
  block.getContext('2d').putImageData(new ImageData(new Uint8ClampedArray(pixels), tile * count), 0, 0);

  const tiles = [];
  for (let y = 0; y < count; y++) {
    for (let x = 0; x < count; x++) {
      const canvas = new OffscreenCanvas(tile, tile);
      const context = canvas.getContext('2d');
      context.drawImage(block, -x * tile, -y * tile);
      const data = new Uint32Array(context.getImageData(0, 0, tile, tile).data.buffer);
      if (data.some(pixel => pixel !== 0xffffffff))
        tiles.push({ x, y, blob: await canvas.convertToBlob({ type: 'image/webp', quality: 0.85 }) });
    }
  }
  return tiles;
}

const functions = {
  readEvent: (core, name, data) => {
    core.WriteFile(`event/${name}`, data);
    return JSON.parse(core.ReadEvent(`event/${name}`));
  },
  readMap: (core, name, data) => {
    core.WriteFile(`event/${name}`, data);
    return JSON.parse(core.ReadMap(`event/${name}`));
  },
  cropMap: (core, name, data, { left, bottom, right, top }) => {
    core.WriteFile(`event/${name}`, data);
    return core.CropMap(`event/${name}`, left, bottom, right, top);
  },
  createEvent: (core, options) => core.CreateEvent(options),
  openEditor: (core, name, data) => {
    core.WriteFile(`event/${name}`, data);
    return { event: JSON.parse(core.OpenEditor(`event/${name}`)), allSymbols: JSON.parse(core.GetSymbols()) };
  },
  edit: (core, change) => JSON.parse(core.Edit(change)),
  writeVersion: core => JSON.parse(core.WriteVersion()),
  saveEditor: core => core.SaveEditor(),
  loadMap: (core, name, data, type, dpi) => {
    core.WriteFile(`event/${name}`, data);
    const [left, bottom, right, top] = core.LoadMap(`event/${name}`, type, dpi);
    return { left, bottom, right, top };
  },
  renderTiles,
};

// Not self.onmessage, because then .NET takes this for one of its own threads and waits forever.
self.addEventListener('message', async ({ data: { id, name, args } }) => {
  let core;
  try {
    core = await (starting ??= start());
    self.postMessage({ id, result: await functions[name](core, ...args) });
  } catch (error) {
    self.postMessage({ id, error: String(error.message ?? error), failedStart: !core });
  }
});
