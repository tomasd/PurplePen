// The server of reviews. It keeps encrypted data and knows only who may read and write it.
// Every review has a log of entries in its own Durable Object, and larger files (blobs) in R2.
import { DurableObject } from 'cloudflare:workers';

const MAX_ENTRY = 64 * 1024;
const MAX_BLOB = 10 * 1024 * 1024;

const randomHex = bytes => [...crypto.getRandomValues(new Uint8Array(bytes))].map(byte => byte.toString(16).padStart(2, '0')).join('');

async function hash(text) {
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text));
  return [...new Uint8Array(digest)].map(byte => byte.toString(16).padStart(2, '0')).join('');
}

const base64 = bytes => {
  let text = '';
  for (let i = 0; i < bytes.length; i += 8192) text += String.fromCharCode(...bytes.subarray(i, i + 8192));
  return btoa(text);
};

export class Review extends DurableObject {
  constructor(state, env) {
    super(state, env);
    this.sql = state.storage.sql;
  }

  // An object exists for every ID that anyone asks for, so tables are created only for a real review.
  exists() {
    return this.sql.exec("SELECT 1 FROM sqlite_master WHERE name = 'tokens'").toArray().length > 0;
  }

  async create(setterToken, controllerToken) {
    this.sql.exec('CREATE TABLE tokens (role TEXT PRIMARY KEY, hash TEXT NOT NULL)');
    this.sql.exec('CREATE TABLE entries (seq INTEGER PRIMARY KEY AUTOINCREMENT, role TEXT NOT NULL, at TEXT NOT NULL, data TEXT NOT NULL)');
    await this.setToken('setter', setterToken);
    await this.setToken('controller', controllerToken);
  }

  // Replaces the token of the controller and adds the entry with the new one, both or neither.
  async replaceControllerToken(token, data) {
    const tokenHash = await hash(token);
    this.ctx.storage.transactionSync(() => {
      this.sql.exec("UPDATE tokens SET hash = ? WHERE role = 'controller'", tokenHash);
      this.addEntry('setter', data);
    });
  }

  async setToken(role, token) {
    this.sql.exec('INSERT OR REPLACE INTO tokens (role, hash) VALUES (?, ?)', role, await hash(token));
  }

  // Returns the role that a token gives, or null.
  async getRole(token) {
    const tokenHash = await hash(token);
    if (!this.exists()) return null;
    return this.sql.exec('SELECT role FROM tokens WHERE hash = ?', tokenHash).toArray()[0]?.role ?? null;
  }

  addEntry(role, data) {
    this.sql.exec('INSERT INTO entries (role, at, data) VALUES (?, ?, ?)', role, new Date().toISOString(), data);
  }

  getEntries(after) {
    return this.sql.exec('SELECT seq, role, at, data FROM entries WHERE seq > ? ORDER BY seq', after).toArray();
  }

  async deleteAll() {
    await this.ctx.storage.deleteAll();
  }
}

async function handle(request, env) {
  const url = new URL(request.url);
  const [, , collection, id, resource, name, ...rest] = url.pathname.split('/');
  const status = code => new Response(null, { status: code });
  const route = `${request.method} ${resource ?? ''}`;
  const getReview = reviewId => env.REVIEWS.get(env.REVIEWS.idFromName(reviewId));

  // A path of its own, so that access to it can be restricted when the application is deployed.
  if (url.pathname === '/api/create') {
    if (request.method !== 'POST') return status(405);
    const review = { id: randomHex(16), setterToken: randomHex(32), controllerToken: randomHex(32) };
    await getReview(review.id).create(review.setterToken, review.controllerToken);
    return Response.json(review, { status: 201 });
  }
  if (collection !== 'reviews' || !/^[0-9a-f]{32}$/.test(id ?? '') || rest.length > 0) return status(404);

  const review = getReview(id);
  const role = await review.getRole(request.headers.get('Authorization')?.replace(/^Bearer /, '') ?? '');
  if (!role) return status(401);
  const isSetter = role === 'setter';

  // Reads a body of limited size. Returns null if it is too long.
  const readBody = async limit => {
    if (Number(request.headers.get('Content-Length')) > limit) return null;
    const body = new Uint8Array(await request.arrayBuffer());
    return body.length > limit ? null : body;
  };

  if (name !== undefined && resource !== 'blobs') return status(404);
  if (resource === 'blobs' && !/^[\w-]{1,80}$/.test(name ?? '')) return status(404);

  switch (route) {
    case 'GET entries':
      return Response.json({ role, entries: await review.getEntries(Number(url.searchParams.get('after')) || 0) });

    case 'POST entries': {
      const body = await readBody(MAX_ENTRY);
      if (!body) return status(413);
      await review.addEntry(role, base64(body));
      return status(204);
    }

    case 'GET blobs': {
      const blob = await env.BLOBS.get(`${id}/${name}`);
      return blob ? new Response(blob.body, { headers: { 'Content-Type': 'application/octet-stream' } }) : status(404);
    }

    case 'PUT blobs': {
      if (!isSetter) return status(403);
      const body = await readBody(MAX_BLOB);
      if (!body) return status(413);
      // Never replace a blob, because an approval belongs to what the controller has seen.
      const stored = await env.BLOBS.put(`${id}/${name}`, body, { onlyIf: new Headers({ 'If-None-Match': '*' }) });
      return status(stored ? 204 : 409);
    }

    case 'POST controller-token': {
      if (!isSetter) return status(403);
      const token = request.headers.get('X-Controller-Token') ?? '';
      if (!/^[0-9a-f]{64}$/.test(token)) return status(400);
      const body = await readBody(MAX_ENTRY);
      if (!body) return status(413);
      await review.replaceControllerToken(token, base64(body));
      return status(204);
    }

    case 'DELETE ': {
      if (!isSetter) return status(403);
      let list;
      do {
        list = await env.BLOBS.list({ prefix: `${id}/` });
        if (list.objects.length > 0) await env.BLOBS.delete(list.objects.map(object => object.key));
      } while (list.truncated);
      await review.deleteAll();
      return status(204);
    }

    default:
      return status(405);
  }
}

export default {
  async fetch(request, env) {
    const response = await handle(request, env);
    response.headers.set('Cache-Control', 'no-store');
    return response;
  },
};
