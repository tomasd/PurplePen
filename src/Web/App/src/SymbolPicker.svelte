<script>
  // Changes columns C to H of the description of a control.
  import Field from './Field.svelte';

  let { control, allSymbols, edit } = $props();

  const COLUMNS = ['C', 'D', 'E', 'F', 'G', 'H'];
  const TITLES = ['Ktorý z\u00a0viacerých', 'Objekt', 'Vzhľad', 'Rozmery alebo križovanie', 'Poloha kontroly', 'Iné'];
  let column = $state(1);

  // A second object can be in column E, for a crossing or a junction.
  const choices = $derived(allSymbols.filter(symbol => symbol.kind === COLUMNS[column]));
  const objects = $derived(column === 2 ? allSymbols.filter(symbol => symbol.kind === 'D') : []);
  const choose = symbol => edit({ op: 'changeSymbol', control: control.id, index: column, symbol });
</script>

{#snippet symbolButton({ id, name, shapes })}
  <button title={name} aria-label={name} aria-pressed={control.symbols[column] === id} onclick={() => choose(control.symbols[column] === id ? null : id)}>
    <svg viewBox="-100 -100 200 200" aria-hidden="true">
      {#each shapes as { path, width, flat, sharp }, index (index)}
        <path d={path} fill={width ? 'none' : 'currentColor'} fill-rule="evenodd" stroke={width ? 'currentColor' : 'none'} stroke-width={width}
          stroke-linecap={flat ? 'butt' : 'round'} stroke-linejoin={sharp ? 'miter' : 'round'} />
      {/each}
    </svg>
  </button>
{/snippet}

<div class="stack">
  <div class="tool-group" role="group" aria-label="Stĺpec popisu">
    {#each COLUMNS as name, index (name)}<button aria-pressed={column === index} title={TITLES[index]} onclick={() => column = index}>{name}</button>{/each}
  </div>
  <p class="text-quiet text-meta">{TITLES[column]}</p>
  {#if column === 3}
    <Field label="Rozmer, m" maxlength="9" placeholder="1,5 alebo 3x4" value={control.size ?? ''}
      save={text => edit({ op: 'changeSize', control: control.id, text: text.replaceAll(',', '.') })} />
  {/if}
  <div class="symbol-grid">{#each choices as symbol (symbol.id)}{@render symbolButton(symbol)}{/each}</div>
  {#if objects.length}
    <p class="text-quiet text-meta">Druhý objekt, ak sa dva križujú alebo spájajú</p>
    <div class="symbol-grid">{#each objects as symbol (symbol.id)}{@render symbolButton(symbol)}{/each}</div>
  {/if}
</div>
