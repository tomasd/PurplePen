// Who may create reviews. Cloudflare Access signs people in before a request gets here and adds a token with their e-mail address.
import { createRemoteJWKSet, jwtVerify } from 'jose';

let keys;

// Whether a path belongs to Purple Pen compiled to WebAssembly, which only course setters may download. A path can be
// written in several ways that lead to the same file, so anything that looks like it counts.
export function isCore(path) {
  try {
    for (let decoded; (decoded = decodeURIComponent(path)) !== path;) path = decoded;
  } catch {
    return true;
  }
  return /(^|[\\/])core([\\/]|$)/i.test(path);
}

// Returns the e-mail address of the signed-in person, or null. The token is verified, because a request could come around Access.
export async function getEmail(request, { ACCESS_TEAM_DOMAIN: domain, ACCESS_AUD: audience }, getKey) {
  const token = request.headers.get('Cf-Access-Jwt-Assertion');
  if (!domain || !audience || !token) return null;
  const issuer = `https://${domain}`;
  getKey ??= keys ??= createRemoteJWKSet(new URL(`${issuer}/cdn-cgi/access/certs`));
  try {
    const { payload } = await jwtVerify(token, getKey, { issuer, audience, algorithms: ['RS256'], requiredClaims: ['exp'] });
    return payload.email || null;
  } catch (error) {
    console.warn('Cloudflare Access:', error.code ?? error.message); // It may also be a wrong setting.
    return null;
  }
}
