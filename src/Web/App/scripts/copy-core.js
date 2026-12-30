// Copies the published Purple Pen core, and the files it reads, to where the web application loads them from.
import { cpSync, mkdirSync, readdirSync, rmSync, writeFileSync } from 'node:fs';

const root = new URL('..', import.meta.url).pathname;
const source = `${root}../../PurplePenCore/`;
const target = `${root}public/core/`;

rmSync(target, { recursive: true, force: true });
mkdirSync(`${target}data/fonts`, { recursive: true });
cpSync(`${root}build/core/wwwroot/_framework`, `${target}_framework`, { recursive: true });
cpSync(`${source}symbols.xml`, `${target}data/symbols.xml`);
const fonts = readdirSync(`${source}fonts`).filter(name => /\.(ttf|otf)$/.test(name));
for (const name of fonts)
  cpSync(`${source}fonts/${name}`, `${target}data/fonts/${name}`);
writeFileSync(`${target}data/files.json`, JSON.stringify(['symbols.xml', ...fonts.map(name => `fonts/${name}`)]));
