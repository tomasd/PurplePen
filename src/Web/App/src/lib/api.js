// Talks to the server, which sees only encrypted data. See worker/index.js.
import { decrypt, decryptJson, encrypt, encryptJson, importKey, newKey } from './crypto.js';

export class ApiError extends Error {
  constructor(status) {
    super(status === 404 || status === 401 ? 'Tento odkaz neplatí. Staviteľ ho mohol zrušiť.' : `Server odpovedal chybou ${status}.`);
    this.status = status;
  }
}

async function send(path, options) {
  const response = await fetch(path, options);
  if (!response.ok) throw new ApiError(response.status);
  return response;
}

export const makeLink = (id, key, token) => `${location.origin}/#/${id}/${key}/${token}`;

export function parseLink(hash) {
  const match = /^#\/([0-9a-f]{32})\/([\w-]{43})\/([0-9a-f]{64})$/.exec(hash);
  return match && { id: match[1], key: match[2], token: match[3] };
}

// Creates an empty review. Returns the parts of the link of the course setter, and the token of the controller.
export async function createReview() {
  const { id, setterToken, controllerToken } = await (await send('/api/create', { method: 'POST' })).json();
  return { id, key: newKey(), token: setterToken, controllerToken };
}

export async function openReview({ id, key: keyText, token }) {
  const key = await importKey(keyText);
  const url = `/api/reviews/${id}`;
  const headers = { Authorization: `Bearer ${token}` };

  return {
    id,
    keyText,

    // Gets the entries after the given one. Returns { role, entries: [{ seq, role, at, ...content }] }.
    // An entry that can't be read has no content, so that one bad entry doesn't make the review unusable.
    async getEntries(after) {
      const { role, entries } = await (await send(`${url}/entries?after=${after}`, { headers })).json();
      const contents = await Promise.all(entries.map(({ data }) =>
        decryptJson(key, `${id}/entry`, Uint8Array.from(atob(data), char => char.charCodeAt(0))).catch(() => null)));
      if (after === 0 && contents.length > 0 && contents.every(content => content === null))
        throw new Error('Odkaz nemá správny kľúč. Skopíruj ho znova celý.');
      return { role, entries: entries.map(({ data, ...rest }, index) => ({ ...contents[index], ...rest })) };
    },

    async addEntry(content) {
      await send(`${url}/entries`, { method: 'POST', headers, body: await encryptJson(key, `${id}/entry`, content) });
    },

    async putBlob(name, data) {
      await send(`${url}/blobs/${name}`, { method: 'PUT', headers, body: await encrypt(key, `${id}/${name}`, data) });
    },

    async getBlob(name) {
      return decrypt(key, `${id}/${name}`, await (await send(`${url}/blobs/${name}`, { headers })).arrayBuffer());
    },

    // Makes the link of the controller invalid, and saves an entry with the token of a new one at the same time.
    async replaceControllerToken(author) {
      const token = [...crypto.getRandomValues(new Uint8Array(32))].map(byte => byte.toString(16).padStart(2, '0')).join('');
      const body = await encryptJson(key, `${id}/entry`, { type: 'link', token, author });
      await send(`${url}/controller-token`, { method: 'POST', headers: { ...headers, 'X-Controller-Token': token }, body });
    },

    async deleteReview() {
      await send(url, { method: 'DELETE', headers });
    },
  };
}
