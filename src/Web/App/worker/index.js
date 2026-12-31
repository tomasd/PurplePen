// The server of reviews. It keeps encrypted data and knows only who may read and write it.
// Every review has a log of entries in its own Durable Object, and larger files (blobs) in R2.
import { DurableObject } from 'cloudflare:workers';
import { getEmail, isCore } from './access.js';

const MAX_ENTRY = 64 * 1024;
const MAX_BLOB = 10 * 1024 * 1024;
const MAX_BLOBS = 500 * 1024 * 1024; // of everything ever uploaded to one review
const MAX_ENTRIES = 8 * 1024 * 1024; // of each role, so that a controller can't use up the space of the course setter. All entries are read at once, up to 32 MiB.
const ENTRY_OVERHEAD = 200;
const DAY = 24 * 60 * 60 * 1000;
const KEPT_DAYS = 365; // after the last change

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

  async create(id, setterToken, controllerToken) {
    this.sql.exec('CREATE TABLE tokens (role TEXT PRIMARY KEY, hash TEXT NOT NULL)');
    this.sql.exec('CREATE TABLE entries (seq INTEGER PRIMARY KEY AUTOINCREMENT, role TEXT NOT NULL, at TEXT NOT NULL, data TEXT NOT NULL)');
    await this.setToken('setter', setterToken);
    await this.setToken('controller', controllerToken);
    await this.ctx.storage.put('id', id);
    await this.postponeDeletion();
  }

  // Reviews made before reviews were deleted by themselves have no ID here, and are kept.
  async postponeDeletion() {
    if (await this.ctx.storage.get('id')) await this.ctx.storage.setAlarm(Date.now() + KEPT_DAYS * DAY);
  }

  // Nobody has changed the review for a long time, or an earlier deletion has failed.
  async alarm() {
    await this.remove(await this.ctx.storage.get('id'));
  }

  // Counts a blob that is going to be stored. Returns the HTTP status.
  async reserve(bytes) {
    if (!this.exists()) return 401;
    const used = (await this.ctx.storage.get('bytes') ?? 0) + bytes;
    if (used > MAX_BLOBS) return 413;
    await this.ctx.storage.put('bytes', used);
    await this.postponeDeletion();
    return 204;
  }

  // Replaces the token of the controller and adds the entry with the new one, both or neither.
  async replaceControllerToken(token, data) {
    const tokenHash = await hash(token);
    if (!this.exists()) return 401;
    this.ctx.storage.transactionSync(() => {
      this.sql.exec("UPDATE tokens SET hash = ? WHERE role = 'controller'", tokenHash);
      this.insertEntry('setter', data);
    });
    await this.postponeDeletion();
    return 204;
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

  // Returns the HTTP status. The review may have been deleted since the role was checked.
  async addEntry(role, data) {
    if (!this.exists()) return 401;
    await this.postponeDeletion();
    const { size } = this.sql.exec('SELECT total(length(data) + ?) AS size FROM entries WHERE role = ?', ENTRY_OVERHEAD, role).one();
    if (size + data.length + ENTRY_OVERHEAD > MAX_ENTRIES) return 413;
    this.insertEntry(role, data);
    return 204;
  }

  insertEntry(role, data) {
    this.sql.exec('INSERT INTO entries (role, at, data) VALUES (?, ?, ?)', role, new Date().toISOString(), data);
  }

  getEntries(after) {
    return this.sql.exec('SELECT seq, role, at, data FROM entries WHERE seq > ? ORDER BY seq', after).toArray();
  }

  // Returns when the review will be deleted, in milliseconds, or null.
  getDeletion() {
    return this.ctx.storage.getAlarm();
  }

  async remove(id) {
    // If the deletion fails, it is tried again the next day. Without tokens nobody can open or change the review meanwhile.
    await this.ctx.storage.put('id', id);
    await this.ctx.storage.setAlarm(Date.now() + DAY);
    this.sql.exec('DROP TABLE IF EXISTS tokens');
    let list;
    do {
      list = await this.env.BLOBS.list({ prefix: `${id}/` });
      if (list.objects.length > 0) await this.env.BLOBS.delete(list.objects.map(object => object.key));
    } while (list.truncated);
    await this.ctx.storage.deleteAlarm();
    await this.ctx.storage.deleteAll();
  }
}

async function handle(request, env) {
  const url = new URL(request.url);
  const [, , collection, id, resource, name, ...rest] = url.pathname.split('/');
  const status = code => new Response(null, { status: code });
  const route = `${request.method} ${resource ?? ''}`;
  // Data are stored in the EU, which a server on a computer can't do.
  const getReview = reviewId => {
    const reviews = env.LOCAL ? env.REVIEWS : env.REVIEWS.jurisdiction('eu');
    return reviews.get(reviews.idFromName(reviewId));
  };

  // Only this path is behind Cloudflare Access. The page asks with GET whether the person is signed in, and with ?login
  // it is opened as a page, so that Access can show its own page first.
  if (url.pathname === '/api/create') {
    if (!env.LOCAL && !await getEmail(request, env)) return status(403);
    if (request.method === 'GET') return url.searchParams.has('login') ? new Response(null, { status: 303, headers: { Location: '/' } }) : status(204);
    if (request.method !== 'POST') return status(405);
    const review = { id: randomHex(16), setterToken: randomHex(32), controllerToken: randomHex(32) };
    await getReview(review.id).create(review.id, review.setterToken, review.controllerToken);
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
      return Response.json({
        role,
        deletion: isSetter ? await review.getDeletion() : null,
        entries: await review.getEntries(Number(url.searchParams.get('after')) || 0),
      });

    case 'POST entries': {
      const body = await readBody(MAX_ENTRY);
      if (!body) return status(413);
      return status(await review.addEntry(role, base64(body)));
    }

    case 'GET blobs': {
      const blob = await env.BLOBS.get(`${id}/${name}`);
      return blob ? new Response(blob.body, { headers: { 'Content-Type': 'application/octet-stream' } }) : status(404);
    }

    case 'PUT blobs': {
      if (!isSetter) return status(403);
      const body = await readBody(MAX_BLOB);
      if (!body) return status(413);
      const reserved = await review.reserve(body.length);
      if (reserved !== 204) return status(reserved);
      // Never replace a blob, because an approval belongs to what the controller has seen.
      const stored = await env.BLOBS.put(`${id}/${name}`, body, { onlyIf: new Headers({ 'If-None-Match': '*' }) });
      if (stored && !await review.exists()) {
        // The review was deleted meanwhile.
        await env.BLOBS.delete(`${id}/${name}`);
        return status(401);
      }
      return status(stored ? 204 : 409);
    }

    case 'POST controller-token': {
      if (!isSetter) return status(403);
      const token = request.headers.get('X-Controller-Token') ?? '';
      if (!/^[0-9a-f]{64}$/.test(token)) return status(400);
      const body = await readBody(MAX_ENTRY);
      if (!body) return status(413);
      return status(await review.replaceControllerToken(token, base64(body)));
    }

    case 'DELETE ': {
      if (!isSetter) return status(403);
      await review.remove(id);
      return status(204);
    }

    default:
      return status(405);
  }
}

export default {
  async fetch(request, env) {
    const { pathname } = new URL(request.url);
    if (!pathname.startsWith('/api/')) {
      // Cloudflare Access protects these files too, but it compares only the path as it was written.
      if (isCore(pathname) && !env.LOCAL && !await getEmail(request, env)) return new Response(null, { status: 403 });
      return env.ASSETS.fetch(request);
    }
    const response = await handle(request, env);
    response.headers.set('Cache-Control', 'no-store');
    return response;
  },
};
