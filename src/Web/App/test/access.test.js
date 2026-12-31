import { generateKeyPair, SignJWT } from 'jose';
import { beforeAll, describe, expect, test } from 'vitest';
import { getEmail } from '../worker/access.js';

const env = { ACCESS_TEAM_DOMAIN: 'club.cloudflareaccess.com', ACCESS_AUD: 'app' };
let ours, other;
beforeAll(async () => { [ours, other] = await Promise.all([generateKeyPair('RS256'), generateKeyPair('RS256')]); });

async function check({ key = ours, issuer = 'https://club.cloudflareaccess.com', audience = 'app', expires = '1h', settings = env } = {}) {
  const token = await new SignJWT({ email: 'setter@example.com' }).setProtectedHeader({ alg: 'RS256' })
    .setIssuer(issuer).setAudience(audience).setExpirationTime(expires).sign(key.privateKey);
  return getEmail(new Request('https://x/', { headers: { 'Cf-Access-Jwt-Assertion': token } }), settings, ours.publicKey);
}

describe('Cloudflare Access', () => {
  test('a signed-in person is let in', async () => expect(await check()).toBe('setter@example.com'));
  test('a request without a token is refused', async () => expect(await getEmail(new Request('https://x/'), env, ours.publicKey)).toBeNull());
  test('a token of someone else is refused', async () => expect(await check({ key: other })).toBeNull());
  test('a token for another team or application is refused', async () => {
    expect(await check({ issuer: 'https://other.cloudflareaccess.com' })).toBeNull();
    expect(await check({ audience: 'other' })).toBeNull();
  });
  test('an expired token is refused', async () => expect(await check({ expires: '-1h' })).toBeNull());
  test('nobody is let in when Access is not set up', async () => {
    expect(await check({ settings: { ACCESS_TEAM_DOMAIN: '', ACCESS_AUD: '' } })).toBeNull();
    expect(await check({ settings: {} })).toBeNull();
  });
});
