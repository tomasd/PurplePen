<script>
  // Shows the map with one course. Positions are in millimeters on the map; "view" says which of them is in the middle.
  import { untrack } from 'svelte';
  import { controlLabel } from './lib/courses.js';
  import { chooseLevel, tilesInArea } from './lib/tiles.js';

  let { map, course, changes, pins, selected, loadTile, onselect, onpin } = $props();

  const PURPLE = '#a626a4';
  const MAX_SCALE = 40;
  let width = $state(0);
  let height = $state(0);
  let view = $state.raw(null); // { x, y, scale } with scale in screen pixels per millimeter
  let urls = $state.raw(new Map());
  let failed = $state(false);

  const minScale = $derived(Math.min(width / (map.bounds.right - map.bounds.left), height / (map.bounds.top - map.bounds.bottom)) * 0.8);
  const sx = $derived(x => (x - view.x) * view.scale + width / 2);
  const sy = $derived(y => (view.y - y) * view.scale + height / 2);
  const point = (x, y) => `${sx(x).toFixed(1)},${sy(y).toFixed(1)}`;

  const area = $derived(view && {
    left: view.x - width / 2 / view.scale, right: view.x + width / 2 / view.scale,
    bottom: view.y - height / 2 / view.scale, top: view.y + height / 2 / view.scale,
  });
  // The coarsest level is always under the sharp one, so that there is something to see while tiles are loading.
  const tiles = $derived.by(() => {
    if (!view) return [];
    const last = map.levels.length - 1;
    const level = chooseLevel(map.levels, view.scale * devicePixelRatio);
    return [...tilesInArea(map, last, area), ...(level === last ? [] : tilesInArea(map, level, area))];
  });

  export function show(items) {
    if (!width) return;
    if (items.length === 0) items = [{ x: map.bounds.left, y: map.bounds.top }, { x: map.bounds.right, y: map.bounds.bottom }];
    const xs = items.map(item => item.x);
    const ys = items.map(item => item.y);
    const [left, right, bottom, top] = [Math.min(...xs), Math.max(...xs), Math.min(...ys), Math.max(...ys)];
    const fit = Math.min(width / (right - left + 20), height / (top - bottom + 20));
    view = { x: (left + right) / 2, y: (top + bottom) / 2, scale: items.length === 1 ? Math.max(view?.scale ?? 0, 5) : Math.min(fit, MAX_SCALE) };
  }

  // Show the whole course when it is chosen.
  let shownCourse;
  $effect(() => {
    if (course.id === shownCourse || !width || !height) return;
    shownCourse = course.id;
    untrack(() => show(course.controls));
  });

  $effect(() => {
    for (const { name } of tiles) {
      if (untrack(() => urls.has(name))) continue;
      untrack(() => { urls = new Map(urls).set(name, null); });
      loadTile(name).then(
        url => { urls = new Map(urls).set(name, url); },
        () => { failed = true; const rest = new Map(urls); rest.delete(name); urls = rest; });
    }
  });
  $effect(() => () => { for (const url of untrack(() => urls).values()) if (url) URL.revokeObjectURL(url); });

  function zoomAt(x, y, factor) {
    const scale = Math.min(Math.max(view.scale * factor, minScale), MAX_SCALE);
    const mapX = view.x + (x - width / 2) / view.scale;
    const mapY = view.y - (y - height / 2) / view.scale;
    view = { x: mapX - (x - width / 2) / scale, y: mapY + (y - height / 2) / scale, scale };
  }

  let element;
  const pointers = new Map();
  let dragged = false;
  const position = event => {
    const box = element.getBoundingClientRect();
    return { x: event.clientX - box.left, y: event.clientY - box.top };
  };
  function down(event) {
    if (pointers.size === 0) dragged = false;
    pointers.set(event.pointerId, position(event));
  }
  function move(event) {
    const before = pointers.get(event.pointerId);
    if (!before) return;
    const now = position(event);
    if (!dragged && pointers.size === 1 && Math.hypot(now.x - before.x, now.y - before.y) < 5) return;
    if (!dragged) {
      dragged = true;
      element.setPointerCapture(event.pointerId);
    }
    const other = [...pointers].find(([id]) => id !== event.pointerId)?.[1];
    if (other) {
      const distance = p => Math.max(Math.hypot(p.x - other.x, p.y - other.y), 1);
      zoomAt((now.x + other.x) / 2, (now.y + other.y) / 2, distance(now) / distance(before));
    } else {
      view = { ...view, x: view.x - (now.x - before.x) / view.scale, y: view.y + (now.y - before.y) / view.scale };
    }
    pointers.set(event.pointerId, now);
  }
  const up = event => pointers.delete(event.pointerId);
  const choose = action => event => {
    event.stopPropagation();
    if (!dragged) action();
  };
  const byKey = action => event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); action(); } };

  function wheel(node) {
    const listener = event => {
      event.preventDefault();
      const { x, y } = position(event);
      zoomAt(x, y, Math.exp(-event.deltaY * (event.deltaMode ? 0.05 : 0.0015)));
    };
    node.addEventListener('wheel', listener, { passive: false });
    return () => node.removeEventListener('wheel', listener);
  }

  const linePoints = points => {
    const result = [];
    for (let i = 0; i < points.length; i += 2) result.push(point(points[i], points[i + 1]));
    return result.join(' ');
  };
  const triangle = (control, radius) => [90, -30, -150].map(degrees => {
    const angle = (degrees + (control.angle ?? 0)) * Math.PI / 180;
    return point(control.x + radius * Math.cos(angle), control.y + radius * Math.sin(angle));
  }).join(' ');
  const line = $derived(view ? Math.max(course.lineWidth * view.scale, 1.5) : 1);
  const isSelected = anchor => selected && anchor.kind === selected.kind && anchor.control === selected.control
    && anchor.from === selected.from && anchor.to === selected.to;
  const controlAnchor = control => ({ kind: 'control', control: control.id });
  const legAnchor = leg => ({ kind: 'leg', from: leg.from, to: leg.to });
  // A control that is visited twice is drawn once.
  const controls = $derived([...new Map(course.controls.map(control => [control.id, control])).values()]);
</script>

<!-- svelte-ignore a11y_no_noninteractive_element_interactions, a11y_click_events_have_key_events -->
<div class="map" bind:this={element} bind:clientWidth={width} bind:clientHeight={height} {@attach wheel} role="group" aria-label="Mapa s traťou {course.name}"
  onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up} onclick={() => { if (!dragged) onselect(null); }}>
  {#if view}
    {#each tiles as tile (tile.name)}
      {#if urls.get(tile.name)}
        <img src={urls.get(tile.name)} alt="" draggable="false"
          style="left:{sx(tile.left)}px;top:{sy(tile.top)}px;width:{tile.size * view.scale + 0.5}px;height:{tile.size * view.scale + 0.5}px">
      {/if}
    {/each}
    <svg {width} {height}>
      {#each changes?.moved ?? [] as { from, control } (control.id)}
        <g fill="none" stroke="#555" stroke-width="2" stroke-dasharray="5 4">
          <circle cx={sx(from.x)} cy={sy(from.y)} r={(from.radius ?? 2.7) * view.scale} />
          <polyline points="{point(from.x, from.y)} {point(control.x, control.y)}" />
        </g>
      {/each}
      {#each changes?.removed ?? [] as control (control.id)}
        <g fill="none" stroke="#555" stroke-width="2">
          <circle cx={sx(control.x)} cy={sy(control.y)} r={(control.radius ?? 2.7) * view.scale} stroke-dasharray="5 4" />
          <text x={sx(control.x)} y={sy(control.y) + 4} text-anchor="middle" font-size="13" fill="#555" stroke="none">{control.code}</text>
        </g>
      {/each}

      {#each course.legs as leg, index (index)}
        {const anchor = $derived(legAnchor(leg))}
        <g class={['target', { selected: isSelected(anchor) }]} role="button" tabindex="-1" aria-label="Úsek"
          onclick={choose(() => onselect(anchor))} onkeydown={byKey(() => onselect(anchor))}>
          {#each leg.lines as { flagged, points }, part (part)}
            <polyline class="hit" points={linePoints(points)} />
            <polyline points={linePoints(points)} fill="none" stroke={PURPLE} stroke-width={line}
              stroke-dasharray={flagged ? `${2 * view.scale} ${0.5 * view.scale}` : null} />
          {/each}
        </g>
      {/each}

      {#each controls as control (control.id)}
        {const radius = $derived(control.radius ?? 2.7)}
        {const anchor = $derived(controlAnchor(control))}
        <g class={['target', { selected: isSelected(anchor) }]} role="button" tabindex="0" aria-label={controlLabel(control)}
          onclick={choose(() => onselect(anchor))} onkeydown={byKey(() => onselect(anchor))} fill="none" stroke={PURPLE} stroke-width={line}>
          <circle class="hit area" cx={sx(control.x)} cy={sy(control.y)} r={Math.max(radius * view.scale, 14)} />
          {#if control.kind === 'Start'}
            <polygon points={triangle(control, radius)} />
          {:else}
            <circle cx={sx(control.x)} cy={sy(control.y)} r={radius * view.scale} />
            {#if control.kind === 'Finish'}<circle cx={sx(control.x)} cy={sy(control.y)} r={radius * 0.7 * view.scale} />{/if}
          {/if}
        </g>
      {/each}

      {#each course.numbers as number, index (index)}
        <text x={sx(number.x)} y={sy(number.y)} text-anchor="middle" dominant-baseline="central" fill={PURPLE} stroke="#fff" paint-order="stroke"
          stroke-width="3" font-size={Math.max(course.numberHeight * view.scale, 12)}>{number.text}</text>
      {/each}
    </svg>
    {#each pins as pin (pin.id)}
      <button class={['pin', pin.state, { active: pin.active }]} style="left:{sx(pin.x) + pin.offset}px;top:{sy(pin.y)}px"
        aria-label="Pripomienka {pin.number}" onclick={choose(() => onpin(pin.id))}>{pin.number}</button>
    {/each}
    <div class="zoom">
      <button aria-label="Priblížiť" onclick={choose(() => zoomAt(width / 2, height / 2, 1.5))}>+</button>
      <button aria-label="Oddialiť" onclick={choose(() => zoomAt(width / 2, height / 2, 1 / 1.5))}>−</button>
      <button aria-label="Celá trať" title="Celá trať" onclick={choose(() => show(course.controls))}>⤢</button>
    </div>
    {#if failed}<div class="failed error">Časť mapy sa nepodarilo načítať. Obnov stránku.</div>{/if}
  {/if}
</div>

<style>
  .map { position: relative; overflow: hidden; background: #fff; touch-action: none; user-select: none; cursor: grab; height: 100%; }
  .map:active { cursor: grabbing; }
  img { position: absolute; pointer-events: none; }
  svg { position: absolute; inset: 0; pointer-events: none; }
  text { font-family: Roboto, Arial, sans-serif; }
  .target { pointer-events: all; cursor: pointer; outline: none; }
  .hit { fill: none; stroke: transparent; stroke-width: 16; }
  .area { fill: transparent; stroke: none; }
  .target:hover .hit:not(.area), .target.selected .hit:not(.area) { stroke: rgb(11 92 173 / 0.3); }
  .target:hover .area, .target.selected .area, .target:focus-visible .area { fill: rgb(11 92 173 / 0.25); }
  .pin { position: absolute; width: 26px; height: 26px; margin: -34px 0 0 4px; padding: 0; border: 2px solid #fff; border-radius: 13px 13px 13px 2px;
    color: #fff; font-weight: 700; box-shadow: 0 0 3px #333; }
  .pin.open, .pin.open:hover { background: #a0381d; border-color: #fff; }
  .pin.fixed, .pin.fixed:hover { background: #8a6100; border-color: #fff; }
  .pin.closed, .pin.closed:hover { background: #28762f; border-color: #fff; }
  .pin.active { box-shadow: 0 0 0 3px #0b5cad; z-index: 1; }
  .zoom { position: absolute; right: 10px; top: 10px; display: grid; gap: 4px; }
  .zoom button { width: 32px; height: 32px; padding: 0; font-size: 17px; }
  .failed { position: absolute; left: 10px; bottom: 10px; background: #fff; border: 1px solid #c4c4c4; padding: 5px 9px; }
</style>
