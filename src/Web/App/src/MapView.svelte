<script>
  // Shows the map with one course. Positions are in millimeters on the map; "view" says which of them is in the middle.
  import { untrack } from 'svelte';
  import Drawing from './Drawing.svelte';
  import { controlLabel, moveControl } from './lib/courses.js';
  import { chooseLevel, tilesInArea } from './lib/tiles.js';

  // "editing" is there while courses are being changed: { tool, others, handles, onmove, onplace }.
  //   tool: what clicks on the map give, { points: 1, 2 or more } or null when they select. Of more points, a double click ends it.
  //   others: controls that aren't on the course, and can be added to it. handles: points of the selected thing, { x, y }.
  //   onmove(what, dx, dy) is called after something was dragged, with "what" being { control }, { number }, { special } or { handle }.
  //   onplace(points, control) is called after the tool got its points, or after a click on one of the other controls.
  let { map, course: saved, drawings = {}, changes, pins, selected, loadTile, onselect, onpin, editing = null } = $props();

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

  let pending = $state.raw(null); // what to show when the map stops being hidden
  export function show(items) {
    if (!width) {
      pending = items;
      return;
    }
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
    if (!width || !height || (course.id === shownCourse && !pending)) return;
    shownCourse = course.id;
    untrack(() => {
      show(pending ?? course.controls);
      pending = null;
    });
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

  // When the header gets another row, the map stays where it was on the screen.
  let lastHeight;
  $effect(() => {
    if (!height) return;
    untrack(() => {
      if (view && lastHeight && height !== lastHeight) view = { ...view, y: view.y + (height - lastHeight) / 2 / view.scale };
      lastHeight = height;
    });
  });

  // What is being dragged, and how far in millimeters. It stays until the change is made, so that nothing jumps back.
  let drag = $state.raw(null);
  const course = $derived(drag?.what.control ? moveControl(saved, drag.what.control, drag.dx, drag.dy) : saved);
  const moved = (kind, id) => drag?.what[kind] === id ? drag : { dx: 0, dy: 0 };
  let placed = $state.raw([]); // points that the tool already has
  let mouse = $state.raw(null); // its position on the screen
  const cursor = $derived(mouse && view && toMap(mouse));
  const tool = $derived(editing?.tool);
  $effect(() => {
    tool;
    placed = [];
  });

  async function drop() {
    const { what, dx, dy } = drag;
    drag = { ...drag, dropped: true };
    try {
      await editing?.onmove(what, dx, dy);
    } finally {
      drag = null;
    }
  }

  const toMap = ({ x, y }) => ({ x: view.x + (x - width / 2) / view.scale, y: view.y - (y - height / 2) / view.scale });

  function place(event) {
    const point = toMap(position(event));
    if (event.detail > 1) return tool.points > 2 ? finishPlacing() : undefined;
    placed = [...placed, point];
    if (placed.length === tool.points) finishPlacing();
  }
  // Ends a line or an area with the points that it has.
  export function finishPlacing() {
    const points = placed;
    placed = [];
    if (points.length >= (tool.least ?? tool.points)) editing.onplace(points);
  }
  function keydown(event) {
    if (!tool || event.target.closest?.('input, textarea, select, wa-input, wa-textarea')) return;
    if (event.key === 'Enter' && placed.length) finishPlacing();
    else if (event.key === 'Backspace' && placed.length) placed = placed.slice(0, -1);
  }

  let element;
  const pointers = new Map();
  let dragged = $state(false);
  const position = event => {
    const box = element.getBoundingClientRect();
    return { x: event.clientX - box.left, y: event.clientY - box.top };
  };
  function down(event) {
    if (pointers.size === 0) dragged = false;
    const draggable = editing && !tool && !drag && pointers.size === 0 && event.button === 0 && event.target.closest('[data-drag]');
    if (draggable) drag = { what: JSON.parse(draggable.dataset.drag), dx: 0, dy: 0, from: toMap(position(event)) };
    else if (pointers.size && drag && !drag.dropped) drag = null; // two fingers zoom
    pointers.set(event.pointerId, position(event));
  }
  function move(event) {
    const now = position(event);
    if (editing) mouse = now;
    const before = pointers.get(event.pointerId);
    if (!before) return;
    if (!dragged && pointers.size === 1 && Math.hypot(now.x - before.x, now.y - before.y) < 5) return;
    if (!dragged) {
      dragged = true;
      element.setPointerCapture(event.pointerId);
    }
    if (drag && !drag.dropped) {
      const to = toMap(now);
      drag = { ...drag, dx: to.x - drag.from.x, dy: to.y - drag.from.y };
      pointers.set(event.pointerId, now);
      return;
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
  function up(event) {
    if (!pointers.delete(event.pointerId) || !drag || drag.dropped) return;
    if (dragged && event.type === 'pointerup') drop();
    else drag = null;
  }
  const choose = action => event => {
    if (tool) return;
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
  const isSelected = anchor => !!selected && anchor.kind === selected.kind && anchor.control === selected.control
    && anchor.from === selected.from && anchor.to === selected.to && anchor.special === selected.special;
  const controlAnchor = control => ({ kind: 'control', control: control.id, courseControl: control.courseControl });
  const legAnchor = leg => ({ kind: 'leg', from: leg.from, to: leg.to });
  // Only when courses are being changed.
  const dragging = what => editing && !tool ? JSON.stringify(what) : null;
  const shift = ({ dx, dy }) => dx || dy ? `translate(${dx * view.scale} ${-dy * view.scale})` : null;
  const handles = $derived(editing?.handles ?? []);
  // Drawings are in millimeters.
  const toScreen = $derived(view && `translate(${width / 2 - view.x * view.scale} ${height / 2 + view.y * view.scale}) scale(${view.scale})`);
  // A cross shows the exact place of a control that is selected, dragged or being added, as in Purple Pen. There the arms are 1.5 mm, of
  // a circle with the radius of 2.7 mm.
  const crossed = $derived.by(() => {
    if (!editing || !view) return null;
    if (!tool) return course.controls.find(control => control.id === (drag?.what.control ?? selected?.control)) ?? null;
    if (!tool.kind || !cursor) return null;
    const { radius } = [...course.controls, ...editing.others].find(control => control.kind === tool.kind) ?? {};
    return { kind: tool.kind, radius, ...cursor };
  });
  // Lines of one pixel are sharp in the middle of a pixel.
  function crossPath({ x, y, radius }) {
    const [left, top] = [Math.floor(sx(x)) + 0.5, Math.floor(sy(y)) + 0.5];
    const arm = Math.max(Math.round((radius || 2.7) * 0.55 * view.scale), 8);
    return `M${left - arm} ${top}h${2 * arm}M${left} ${top - arm}v${2 * arm}`;
  }
  // A control that is visited twice is drawn once.
  const controls = $derived([...new Map(course.controls.map(control => [control.id, control])).values()]);
</script>

<svelte:window onkeydown={keydown} />
<!-- svelte-ignore a11y_no_noninteractive_element_interactions, a11y_click_events_have_key_events -->
<div class="map" data-tool={!!tool} data-aiming={!!crossed && (!!tool || (dragged && !!drag?.what.control))} bind:this={element} bind:clientWidth={width} bind:clientHeight={height} {@attach wheel} role="group" aria-label="Mapa s traťou {course.name}"
  onpointerdown={down} onpointermove={move} onpointerup={up} onpointercancel={up} onpointerleave={() => mouse = null} onclick={event => { if (dragged) return; if (tool) place(event); else onselect(null); }}>
  {#if view}
    {#each tiles as tile (tile.name)}
      {#if urls.get(tile.name)}
        <img src={urls.get(tile.name)} alt="" draggable="false"
          style="left:{sx(tile.left)}px;top:{sy(tile.top)}px;width:{tile.size * view.scale + 0.5}px;height:{tile.size * view.scale + 0.5}px">
      {/if}
    {/each}
    <svg {width} {height}>
      <g class="drawings" transform={toScreen}>
        {#each course.objects ?? [] as key, index (index)}
          {#if !course.objectIds}<Drawing shapes={drawings[key]} id="object-{index}" />
          {:else}
            {const anchor = $derived({ kind: 'special', special: course.objectIds[index] })}
            {const { dx, dy } = $derived(moved('special', anchor.special))}
            <g class="object" role="button" tabindex="0" aria-label="Značka" data-selected={isSelected(anchor)} data-drag={isSelected(anchor) ? dragging({ special: anchor.special }) : null}
              transform="translate({dx} {-dy})" onclick={choose(() => onselect(anchor))} onkeydown={byKey(() => onselect(anchor))}>
              <Drawing shapes={drawings[key]} id="object-{index}" />
            </g>
          {/if}
        {/each}
      </g>

      {#each changes?.moved ?? [] as { from, control } (control.id)}
        <g class="previous">
          <circle cx={sx(from.x)} cy={sy(from.y)} r={(from.radius ?? 2.7) * view.scale} />
          <polyline points="{point(from.x, from.y)} {point(control.x, control.y)}" />
        </g>
      {/each}
      {#each changes?.removed ?? [] as control (control.id)}
        <g class="previous">
          <circle cx={sx(control.x)} cy={sy(control.y)} r={(control.radius ?? 2.7) * view.scale} />
          <text x={sx(control.x)} y={sy(control.y) + 4} text-anchor="middle" font-size="13">{control.code}</text>
        </g>
      {/each}

      {#each course.legs as leg, index (index)}
        {const anchor = $derived(legAnchor(leg))}
        <g class="course" data-selected={isSelected(anchor)} role="button" tabindex="-1" aria-label="Úsek"
          onclick={choose(() => onselect(anchor))} onkeydown={byKey(() => onselect(anchor))}>
          {#each leg.lines as { flagged, points, hidden }, part (part)}
            <polyline class="hit" points={linePoints(points)} />
            {#if !hidden}
              <polyline points={linePoints(points)} stroke-width={line}
                stroke-dasharray={flagged ? `${2 * view.scale} ${0.5 * view.scale}` : null} />
            {/if}
          {/each}
        </g>
      {/each}

      {#each controls as control (control.id)}
        {const radius = $derived(control.radius ?? 2.7)}
        {const anchor = $derived(controlAnchor(control))}
        <g class="course" data-selected={isSelected(anchor)} data-drag={dragging({ control: control.id })} role="button" tabindex="0" aria-label={controlLabel(control)}
          onclick={choose(() => onselect(anchor))} onkeydown={byKey(() => onselect(anchor))} stroke-width={line}>
          <circle class="area" cx={sx(control.x)} cy={sy(control.y)} r={Math.max(radius * view.scale, 14)} />
          {#if control.drawing}
            {const { dx, dy } = $derived(moved('control', control.id))}
            <g class="drawings" transform="{toScreen} translate({dx} {-dy})"><Drawing shapes={drawings[control.drawing]} id="control-{control.id}" /></g>
          {:else if control.kind === 'Start'}
            <polygon points={triangle(control, radius)} />
          {:else}
            <circle cx={sx(control.x)} cy={sy(control.y)} r={radius * view.scale} />
            {#if control.kind === 'Finish'}<circle cx={sx(control.x)} cy={sy(control.y)} r={radius * 0.7 * view.scale} />{/if}
          {/if}
        </g>
      {/each}

      {#each course.numbers as number, index (index)}
        <text class="number" x={sx(number.x)} y={sy(number.y)} text-anchor="middle" dominant-baseline="central"
          data-drag={dragging({ number: index })} transform={shift(moved('number', index))}
          font-size={Math.max(course.numberHeight * view.scale, 12)}>{number.text}</text>
      {/each}

      {#each editing?.others ?? [] as control (control.id)}
        <g class="course" data-other="true" role="button" tabindex="0" aria-label="Pridať {controlLabel(control)}" stroke-width={line}
          onclick={event => { event.stopPropagation(); if (!dragged) editing.onplace([control], control); }} onkeydown={byKey(() => editing.onplace([control], control))}>
          <circle class="area" cx={sx(control.x)} cy={sy(control.y)} r="14" />
          <circle cx={sx(control.x)} cy={sy(control.y)} r={(control.radius ?? 2.7) * view.scale} />
          <text x={sx(control.x)} y={sy(control.y)} text-anchor="middle" dominant-baseline="central">{control.code}</text>
        </g>
      {/each}
      {#each handles as handle, index (index)}
        <circle class="handle" cx={sx(handle.x)} cy={sy(handle.y)} r="6" data-drag={dragging({ handle: index })} transform={shift(moved('handle', index))} />
      {/each}
      {#if crossed}
        {#if tool}
          <g class="course" data-preview="true" stroke-width={line}>
            {#if tool.kind === 'Start'}<polygon points={triangle(crossed, crossed.radius ?? 3.5)} />
            {:else if tool.kind !== 'CrossingPoint'}<circle cx={sx(crossed.x)} cy={sy(crossed.y)} r={(crossed.radius ?? 2.7) * view.scale} />{/if}
          </g>
        {/if}
        <path class="cross" d={crossPath(crossed)} />
      {/if}
      {#if tool && placed.length}
        <polyline class="sketch" points={[...placed, ...(cursor ? [cursor] : [])].map(({ x, y }) => point(x, y)).join(' ')} />
        {#each placed as { x, y }, index (index)}<circle class="handle" cx={sx(x)} cy={sy(y)} r="4" />{/each}
      {/if}
    </svg>
    {#each pins as pin (pin.id)}
      <button class="pin" data-state={pin.state} data-active={pin.active} style="left:{sx(pin.x) + pin.offset}px;top:{sy(pin.y)}px"
        aria-label="Pripomienka {pin.number}" onclick={choose(() => onpin(pin.id))}>{pin.number}</button>
    {/each}
    <div class="map-tools stack">
      <button aria-label="Priblížiť" onclick={choose(() => zoomAt(width / 2, height / 2, 1.5))}>+</button>
      <button aria-label="Oddialiť" onclick={choose(() => zoomAt(width / 2, height / 2, 1 / 1.5))}>−</button>
      <button aria-label="Celá trať" title="Celá trať" onclick={choose(() => show(course.controls))}>⤢</button>
    </div>
    {#if failed}<wa-callout class="map-notice" variant="danger" appearance="filled-outlined" size="s">Časť mapy sa nepodarilo načítať. Obnov stránku.</wa-callout>{/if}
  {/if}
</div>
