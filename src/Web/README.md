# Course review in a web browser

The course setter opens a `.ppen` file and its map, and sends a link to the controller. The controller comments on
controls, legs and courses directly on the map, sees what has changed since the previous version, looks at older versions, and approves courses.

- `Core/` is Purple Pen (PurplePenCore, MapModel and the Skia backend) compiled to WebAssembly. It reads the event and draws the map.
  Only the course setter's browser downloads it. It isn't in `PPen.slnx`, because it needs the `wasm-tools` workload.
- `App/src/` is the page, in Svelte.
- `App/worker/` is the server, a Cloudflare Worker with Durable Objects and R2.

## Running it

Needs .NET 10 with `dotnet workload install wasm-tools`, and Node 22 or later.

```bash
cd App
npm install
npm run core     # after a change of Core, PurplePenCore or MapModel, takes some minutes
npm start        # http://localhost:8787, data are kept in App/.wrangler
npm test
```

## Design

The page uses [Web Awesome](https://webawesome.com) components, [CUBE CSS](https://cube.fyi) and design tokens. Change the look here, in this order:

1. `css/tokens.css`: colors, sizes and density, for Web Awesome and our CSS together. No other file has a color of its own.
2. `css/composition.css`: layout without looks, such as `stack` and `cluster`. `css/utilities.css`: classes with one job.
3. `css/blocks/`: the few things that Web Awesome doesn't have, one file each. Svelte components have no styles of their own.
4. Exceptions are attributes, not classes: `data-tone`, `data-state`, `data-active`, `aria-current`.

A component of Web Awesome is imported in `ui.js` before it is used. `wa-icon` needs an icon library of our own, because the page may not
load anything from other servers.

### Typography

The font is Roboto, the one that Purple Pen uses on maps and in descriptions. It is served with the page (`css/fonts.css`, Latin letters
with those of Central Europe). `css/tokens.css` has a scale of five sizes and three weights, and Web Awesome uses the same ones.
Our CSS doesn't use them directly. It uses a role, which sets size, weight and line height together:

| Role | Size / line, weight | Used for |
| --- | --- | --- |
| `--type-page-title` | 24 / 28, 600 | `h1` |
| `--type-title` | 16 / 20, 600 | name of the race (`.text-title`) |
| `--type-heading` | 14 / 20, 600 | `h2`, headings of panels |
| `--type-body` | 14 / 20, 400 | everything else |
| `--type-table` | 13 / 20, 400 | cells of tables |
| `--type-column` | 12 / 16, 600 | headings of columns |
| `--type-meta` | 12 / 16, 400 | dates, versions, facts next to a name (`small`, `.text-meta`) |

On a touch screen the same roles are larger, except the page title, and body text is 16px. Sizes are in `rem`, so they follow the setting of the browser.
Paragraphs are at most `--size-line` wide. Numbers in tables are aligned to the end with `.numeric`. Numbers with units are written by
`lib/format.js`, and one-letter Slovak words are followed by a non-breaking space.

## Plan

One table of all courses, with a target time and the pace of the winner in this terrain. Together they give the length to aim for
before anything is drawn. When the course is drawn, its length and the pace give the estimated time, plus and minus 10 %.
Climb isn't known while planning, so the pace has to contain it. The table shows the climb from the `.ppen` file only as a fact.

## Changing courses

The course setter can change the courses on the map. Purple Pen runs in the browser with its own event data and undo; the page only
sends it small changes such as `{ op: 'moveControl', control, x, y }` (`Core/EventEditor.cs`), and draws what comes back.

- Tools have keys (`App/src/lib/tools.js`): a letter, or Ctrl with a letter as in Purple Pen.
- After each change the whole `.ppen` file is saved into IndexedDB of this browser (`App/src/lib/drafts.js`). It isn't on any other
  computer, and the browser can delete it with other data of the page, so the file can be downloaded too.
- The controller sees nothing until the course setter sends the changes as a new version.
- The file of each version made here is kept in the browser too. An older version can be restored, which adds it again as a new version,
  and unsent changes can be thrown away.
- Only one tab can change a review at a time. `.ppen` is a file for one person: it is written whole and two copies can't be merged.
  Work of more people at once would have to share the small changes, and use `.ppen` only to open, save and export.

## How data are protected

- The map and courses are encrypted in the browser. The `.ppen` file and the map file never leave the computer, only courses and
  pictures of the map do.
- The encryption key and an access token are in the link, after `#`. Browsers don't send that part to the server.
- The server knows two tokens for each review, one for the course setter and one for the controller, and keeps only their hashes.
  It adds the role to every entry, and pages ignore entries that the role may not make.
- The course setter can replace the controller's link, and delete the review.

A person who has had the link could have saved everything. Replacing the link stops only later access.

## Deployment

Only signed-in people may create a review. Controllers don't sign in, the link is enough for them.
[Cloudflare Access](https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/self-hosted-public-app/) signs people in
with Google or a code sent by e-mail, and the server verifies its token (`App/worker/access.js`). Until Access is set up, nobody can create a review.
A review doesn't know who created it, access to it is only by its links. So another way of signing in can replace Access without changing reviews.

1. In Cloudflare, add the domain, and an Access application for the paths `/api/create` and `/core/*` of the host name, with the e-mail addresses of course setters in its policy.
2. In `App/wrangler.jsonc`, fill in `ACCESS_TEAM_DOMAIN` (`team.cloudflareaccess.com`) and `ACCESS_AUD` of the application, and add
   `"routes": [{ "pattern": "review.example.com", "custom_domain": true }]`.
3. `npx wrangler r2 bucket create purple-pen-review --jurisdiction eu`. The jurisdiction can't be changed later. Reviews themselves are in the EU too.
4. `npm run core`, `npm run build`, `npx wrangler deploy`. A file can have at most 25 MiB, and `dotnet.native.wasm` has 23.2.
5. Add a rate limiting rule for `/api/`, because every request with a made-up link reaches a Durable Object.

`App/.dev.vars` turns signing in and the EU off for the server on a computer. It is never deployed.

A review is deleted a year after its last change. The course setter is warned a month before that and can keep it for another year.
Reviews from before this was added are kept. At most 500 MB of maps and courses can be uploaded to one review,
and the course setter and the controller can each write 8 MB of comments and other entries.

## Not supported yet

- Maps in PDF, and template files that an OCAD map refers to.
- Changing the map, the order on courses with variations, relays, images, description sheets and print areas, and making an event
  without a `.ppen` file. Purple Pen can do these with the downloaded file, and what they made is kept.
- Description sheets and images on the course. Descriptions of controls are in the panel.
- Route choices.
- Other languages than Slovak. Descriptions of controls are in Slovak whatever language the `.ppen` file has.
