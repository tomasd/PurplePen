// Everything is encrypted in the browser. The key is only in the links, after the # character, which browsers don't send.
const encode = bytes => btoa(String.fromCharCode(...bytes)).replaceAll('+', '-').replaceAll('/', '_').replaceAll('=', '');
const decode = text => Uint8Array.from(atob(text.replaceAll('-', '+').replaceAll('_', '/')), char => char.charCodeAt(0));

export const newKey = () => encode(crypto.getRandomValues(new Uint8Array(32)));

export const importKey = text => crypto.subtle.importKey('raw', decode(text), 'AES-GCM', false, ['encrypt', 'decrypt']);

// The context ties the data to its place, so that the server can't pass one thing off as another.
const options = (iv, context) => ({ name: 'AES-GCM', iv, additionalData: new TextEncoder().encode(context) });

export async function encrypt(key, context, data) {
  const iv = crypto.getRandomValues(new Uint8Array(12));
  const encrypted = new Uint8Array(await crypto.subtle.encrypt(options(iv, context), key, data));
  const result = new Uint8Array(iv.length + encrypted.length);
  result.set(iv);
  result.set(encrypted, iv.length);
  return result;
}

export async function decrypt(key, context, data) {
  const bytes = new Uint8Array(data);
  return new Uint8Array(await crypto.subtle.decrypt(options(bytes.subarray(0, 12), context), key, bytes.subarray(12)));
}

export const encryptJson = async (key, context, value) => encrypt(key, context, new TextEncoder().encode(JSON.stringify(value)));

export const decryptJson = async (key, context, data) => JSON.parse(new TextDecoder().decode(await decrypt(key, context, data)));
