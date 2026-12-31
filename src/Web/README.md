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

## New event

A new event needs only a map: OCAD, OpenOrienteering Mapper or a picture. `Core/EventCreator.cs` makes a `.ppen` file from it, with the
settings that the wizard of Purple Pen has, and one course without controls for each category (`App/src/lib/categories.js`). Maps up to
1:5000 get the sprint standard. An OCAD or OpenOrienteering Mapper map can be cropped first (`PurplePenCore/MapCropper.cs`): the event then uses
a new map file, which can be downloaded, and the original one stays as it was. Coordinates are the same in both. From there on it is the same as when an existing `.ppen` file is uploaded.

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

## Before it is deployed

Anyone who can open the page can create a review and upload files. Restrict that first, for example with Cloudflare Access on
the path `/api/create`, which controllers don't need, and set a rule that deletes old reviews.

## Not supported yet

- Maps in PDF, and template files that an OCAD map refers to.
- Changing the map, the order on courses with variations, relays, images, description sheets and print areas.
  Purple Pen can do these with the downloaded file, and what they made is kept.
- Description sheets and images on the course. Descriptions of controls are in the panel.
- Route choices.
- Other languages than Slovak. Descriptions of controls are in Slovak whatever language the `.ppen` file has.
