// The .ppen files of the course setter, kept in this browser. They aren't sent anywhere.
// A draft is { name, data, base, changed }: the file, the blob of the version that it was made from, and whether it has changes that no version has.
let opening;

const promise = request => new Promise((resolve, reject) => {
  request.onsuccess = () => resolve(request.result);
  request.onerror = () => reject(request.error);
});

async function store(mode, action) {
  opening ??= (() => {
    const request = indexedDB.open('drafts', 1);
    request.onupgradeneeded = () => request.result.createObjectStore('drafts');
    return promise(request);
  })();
  opening.catch(() => { opening = undefined; });
  const transaction = (await opening).transaction('drafts', mode);
  const done = new Promise((resolve, reject) => {
    transaction.oncomplete = resolve;
    transaction.onabort = () => reject(transaction.error);
  });
  const result = await promise(action(transaction.objectStore('drafts')));
  await done;
  return result;
}

export const getDraft = id => store('readonly', drafts => drafts.get(id));
export const removeDraft = id => store('readwrite', drafts => drafts.delete(id));
// The files of versions are kept too, as drafts without changes, so that changes can be thrown away and older versions restored.
const versionKey = (id, blob) => `${id} ${blob}`;
export const getVersionFile = (id, blob) => getDraft(versionKey(id, blob));
export const putVersionFile = (id, draft) => putDraft(versionKey(id, draft.base), draft);
// Everything of a review.
export const removeFiles = id => store('readwrite', drafts => drafts.delete(IDBKeyRange.bound(id, `${id} \uffff`)));
export async function putDraft(id, draft) {
  await store('readwrite', drafts => drafts.put(draft, id));
  // Without this, a browser that is short of space may delete it.
  navigator.storage?.persist?.().catch(() => {});
}

// Keeps the file that a version was made from, so that its courses can be changed. Without it, the file has to be chosen again.
export async function keepFile(id, file, base) {
  try {
    const draft = { name: file.name, data: new Uint8Array(await file.arrayBuffer()), base, changed: false };
    await putDraft(id, draft);
    await putVersionFile(id, draft);
  } catch {
    // The version is stored, so this isn't a failure.
  }
}
