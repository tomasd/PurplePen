# Course review in a web browser

The course setter opens a `.ppen` file and its map, and sends a link to the controller. The controller comments on
controls, legs and courses directly on the map, sees what has changed since the previous version, and approves courses.

- `Core/` is Purple Pen (PurplePenCore, MapModel and the Skia backend) compiled to WebAssembly. It reads the event and draws the map.
  Only the course setter's browser downloads it. It isn't in `PPen.slnx`, because it needs the `wasm-tools` workload.
- `App/src/` is the page, in Svelte.
- `App/worker/` is the server, a Cloudflare Worker with Durable Objects and R2.

## Running it

Needs .NET 10 with `dotnet workload install wasm-tools`, and Node 22 or later.

```bash
cd App
npm install
npm run core     # after a change of Core, PurplePenCore or MapModel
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

## Plan

One table of all courses, with a target time and the pace of the winner in this terrain. Together they give the length to aim for
before anything is drawn. When the course is drawn, its length and the pace give the estimated time, plus and minus 10 %.
Climb isn't known while planning, so the pace has to contain it. The table shows the climb from the `.ppen` file only as a fact.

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
- Drawing of other objects than controls and legs: descriptions, forbidden areas, water, and cuts in circles and legs.
  Crossing points, map exchanges and map issue points are drawn as circles.
- Route choices.
- Other languages than Slovak. Descriptions of controls are in Slovak whatever language the `.ppen` file has.
