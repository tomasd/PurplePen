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
- Route choices and target times.
