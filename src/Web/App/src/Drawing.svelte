<script>
  // Something that Purple Pen has drawn, see Core/SvgGraphicsTarget.cs. Coordinates are millimeters on the map, with Y pointing down.
  let { shapes, id } = $props();
</script>

{#each shapes as shape, index (index)}
  {#if shape.text !== undefined}
    <text class="drawing-text" transform="matrix({shape.matrix})" font-family="{shape.font}, Roboto Variable, Roboto, Arial, sans-serif" font-size={shape.size} textLength={shape.length} lengthAdjust="spacingAndGlyphs"
      font-weight={shape.bold ? 'bold' : null} font-style={shape.italic ? 'italic' : null} fill={shape.color ?? 'currentColor'}>{shape.text}</text>
  {:else}
    {const color = $derived(shape.color ?? 'currentColor')}
    {#if shape.clip}<clipPath id="{id}-{index}"><path d={shape.clip} clip-rule="evenodd" /></clipPath>{/if}
    <path d={shape.path} clip-path={shape.clip ? `url(#${id}-${index})` : null} opacity={shape.opacity}
      fill={shape.width ? 'none' : color} fill-rule={shape.alternate ? 'evenodd' : null}
      stroke={shape.width ? color : 'none'} stroke-width={shape.width}
      stroke-linecap={shape.flat ? 'butt' : 'round'} stroke-linejoin={shape.sharp ? 'miter' : 'round'} />
  {/if}
{/each}
