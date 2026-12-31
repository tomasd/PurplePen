<script>
  // Shows a map and chooses a rectangle of it. Coordinates are in millimeters on the map, with the Y axis pointing up.
  import { onMount } from 'svelte';
  import { loadMap, renderTiles } from './core/core.js';
  import { dragArea, moveArea, startArea } from './lib/crop.js';
  import { formatKm } from './lib/format.js';

  let { file, scale, area = $bindable(), disabled, onerror } = $props();

  const PIXELS = 1400; // of the picture, in the longer direction
  const HANDLE = 14; // how far from a corner it can be dragged, in pixels of the screen

  let svg = $state();
  let bounds = $state.raw(null);
  let picture = $state('');
  let drag; // see dragArea

  const width = $derived(bounds && bounds.right - bounds.left);
  const height = $derived(bounds && bounds.top - bounds.bottom);
  const line = $derived(Math.max(width, height) / 300);
  const shown = $derived(area && { x: area.left - bounds.left, y: bounds.top - area.top, width: area.right - area.left, height: area.top - area.bottom });
  const centimeters = value => (value / 10).toLocaleString('sk', { maximumFractionDigits: 1 });

  onMount(() => {
    let isOpen = true;
    (async () => {
      try {
        const loaded = await loadMap(file.name, new Uint8Array(await file.arrayBuffer()), 'OCAD', 0);
        const size = Math.max(loaded.right - loaded.left, loaded.top - loaded.bottom);
        if (!(size > 0)) throw new Error('Mapa je prázdna.');
        const [tile] = await renderTiles({ left: loaded.left, top: loaded.top, pixelsPerMm: PIXELS / size, tile: PIXELS, count: 1 });
        if (!isOpen) return;
        if (tile) picture = URL.createObjectURL(tile.blob);
        bounds = loaded;
        area ??= startArea(loaded);
      } catch (error) {
        if (isOpen) onerror(error);
      }
    })();
    return () => { isOpen = false; URL.revokeObjectURL(picture); };
  });

  function toMap(event) {
    const point = new DOMPoint(event.clientX, event.clientY).matrixTransform(svg.getScreenCTM().inverse());
    return { x: bounds.left + point.x, y: bounds.top - point.y };
  }

  function start(event) {
    if (disabled || !event.isPrimary || event.button !== 0) return;
    svg.setPointerCapture(event.pointerId);
    drag = dragArea(area, toMap(event), HANDLE / svg.getScreenCTM().a);
  }

  function move(event) {
    if (drag && event.isPrimary) area = drag(toMap(event), bounds);
  }

  function moveByKey(event) {
    const step = Math.max(width, height) / 100;
    const [x, y] = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, step], ArrowDown: [0, -step] }[event.key] ?? [];
    if (x === undefined || disabled || event.altKey || event.ctrlKey || event.metaKey) return;
    event.preventDefault();
    area = moveArea(area, x, y, bounds, event.shiftKey);
  }
</script>

{#if bounds}
  <p class="text-quiet" id="crop-help">Potiahni rohy výrezu, posuň ho alebo vedľa neho nakresli nový. Šípky ho posúvajú a&nbsp;so Shiftom menia jeho veľkosť.</p>
  <!-- svelte-ignore a11y_no_noninteractive_tabindex, a11y_no_noninteractive_element_interactions -->
  <svg class="map-crop" bind:this={svg} {@attach node => node.focus({ preventScroll: true })} viewBox="0 0 {width} {height}" tabindex="0" role="application" aria-label="Výrez mapy" aria-describedby="crop-help crop-size"
    onpointerdown={start} onpointermove={move} onpointerup={() => drag = null} onpointercancel={() => drag = null} onkeydown={moveByKey}>
    <image href={picture} width={Math.max(width, height)} height={Math.max(width, height)} />
    <path class="map-crop__outside" d="M0 0H{width}V{height}H0ZM{shown.x} {shown.y}v{shown.height}h{shown.width}v{-shown.height}Z" />
    <rect class="map-crop__area" {...shown} />
    {#each [0, 1] as x (x)}{#each [0, 1] as y (y)}
      <circle class="map-crop__corner" cx={shown.x + x * shown.width} cy={shown.y + y * shown.height} r={line * 2} />
    {/each}{/each}
  </svg>
  <p id="crop-size" role="status">Výrez {centimeters(shown.width)}&nbsp;×&nbsp;{centimeters(shown.height)}&nbsp;cm, v&nbsp;teréne {formatKm(shown.width * scale / 1000)}&nbsp;×&nbsp;{formatKm(shown.height * scale / 1000)}&nbsp;km</p>
{:else}
  <p class="text-quiet" role="status">Kreslím mapu</p>
{/if}
