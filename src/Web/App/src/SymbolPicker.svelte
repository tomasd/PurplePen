<script>
  // The description of a control, in which a click chooses what to change: the code or one of columns C to H.
  import ControlDescription from './ControlDescription.svelte';
  import Field from './Field.svelte';

  let { control, symbols, allSymbols, edit } = $props();

  const COLUMNS = ['C', 'D', 'E', 'F', 'G', 'H'];
  const TITLES = ['Kód', 'Ktorý z\u00a0viacerých', 'Objekt', 'Vzhľad', 'Rozmery alebo križovanie', 'Poloha kontroly', 'Iné'];
  let box = $state(2); // index in TITLES
  const column = $derived(box - 1); // index in the symbols of the control
  const select = input => { input.focus(); input.select(); };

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
  <ControlDescription {control} {symbols} titles={TITLES} chosen={box} onchoose={index => box = index} />
  <p>{control.text}</p>
  {#if box === 0}
    <Field label="Kód" maxlength="3" value={control.code} save={code => edit({ op: 'changeCode', control: control.id, code })} {@attach select} />
  {:else}
    <p class="text-quiet text-meta">{TITLES[box]}</p>
  {/if}
  {#if column === 3}
    <Field label="Rozmer, m" maxlength="9" placeholder="1,5 alebo 3x4" value={control.size ?? ''}
      save={text => edit({ op: 'changeSize', control: control.id, text: text.replaceAll(',', '.') })} />
  {/if}
  {#if choices.length}<div class="symbol-grid">{#each choices as symbol (symbol.id)}{@render symbolButton(symbol)}{/each}</div>{/if}
  {#if objects.length}
    <p class="text-quiet text-meta">Druhý objekt, ak sa dva križujú alebo spájajú</p>
    <div class="symbol-grid">{#each objects as symbol (symbol.id)}{@render symbolButton(symbol)}{/each}</div>
  {/if}
</div>
