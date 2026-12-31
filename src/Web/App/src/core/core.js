// Calls Purple Pen in the web worker. It is downloaded on the first call.
let worker;
let lastId = 0;
const waiting = new Map();

function call(name, ...args) {
  if (!worker) {
    worker = new Worker(new URL('./worker.js', import.meta.url), { type: 'module' });
    // The next call starts again in a new worker.
    const stop = message => {
      worker.terminate();
      worker = undefined;
      for (const { reject } of waiting.values()) reject(new Error(message));
      waiting.clear();
    };
    worker.onmessage = ({ data: { id, result, error, failedStart } }) => {
      if (failedStart) {
        stop(`Purple Pen sa nepodarilo spustiť. ${error}`);
        return;
      }
      const { resolve, reject } = waiting.get(id);
      waiting.delete(id);
      if (error === undefined) resolve(result);
      else reject(new Error(error));
    };
    worker.onerror = event => stop(event.message || 'Purple Pen sa nepodarilo spustiť.');
  }
  return new Promise((resolve, reject) => {
    const id = ++lastId;
    waiting.set(id, { resolve, reject });
    worker.postMessage({ id, name, args });
  });
}

export const readEvent = (name, data) => call('readEvent', name, data);
export const readMap = (name, data) => call('readMap', name, data);
export const cropMap = (name, data, area) => call('cropMap', name, data, area); // returns the new map file
export const createEvent = options => call('createEvent', JSON.stringify(options)); // from the map that was read last, see EventCreator.cs
export const openEditor = (name, data) => call('openEditor', name, data);
export const edit = change => call('edit', typeof change === 'string' ? change : JSON.stringify(change)); // 'undo', 'redo' or see EventEditor.cs
export const writeVersion = () => call('writeVersion');
export const saveEditor = () => call('saveEditor');
export const loadMap = (name, data, type, dpi) => call('loadMap', name, data, type, dpi);
export const renderTiles = options => call('renderTiles', options);
