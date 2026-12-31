<script>
  // A control in the way it is printed in control descriptions: number, code and columns C to H.
  // With "onchoose", the code and the columns are buttons, called with the index in "titles", and "chosen" is the one that is used now.
  let { control, symbols, titles = [], chosen = null, onchoose = null } = $props();

  // "a|b" are the sizes of two features, and "a/b" are the heights on both sides of one feature.
  const sizes = $derived((control.size ?? '').replaceAll('x', '×').split(/[|/]/));
</script>

{#snippet box(index, content)}
  {#if onchoose}<button title={titles[index]} aria-label={titles[index]} aria-pressed={chosen === index} onclick={() => onchoose(index)}>{@render content()}</button>
  {:else}<span>{@render content()}</span>{/if}
{/snippet}

<div class="control-description" role={onchoose ? 'group' : 'img'} aria-label={control.text}>
  <b>{control.number ?? control.points ?? ''}</b>
  {#snippet code()}{control.code}{/snippet}
  {@render box(0, code)}
  {#each control.symbols as id, column (column)}
    {#snippet symbol()}
      {#if column === 3 && sizes.length > 1}
        <span class="control-description__sizes" data-sloping={control.size.includes('/')}>{#each sizes as size, index (index)}<span>{size}</span>{/each}</span>
      {:else if column === 3 && control.size}{sizes[0]}
      {:else if symbols[id]}
        <svg viewBox="-100 -100 200 200" aria-hidden="true">
          {#each symbols[id] as { path, width, flat, sharp }, index (index)}
            <path d={path} fill={width ? 'none' : 'currentColor'} fill-rule="evenodd" stroke={width ? 'currentColor' : 'none'} stroke-width={width}
              stroke-linecap={flat ? 'butt' : 'round'} stroke-linejoin={sharp ? 'miter' : 'round'} />
          {/each}
        </svg>
      {/if}
    {/snippet}
    {@render box(column + 1, symbol)}
  {/each}
</div>
