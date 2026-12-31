// Who may create reviews. Cloudflare Access signs people in before a request gets here and adds a token with their e-mail address.
import { createRemoteJWKSet, jwtVerify } from 'jose';

let keys;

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
