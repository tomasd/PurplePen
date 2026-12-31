<script>
  // Chooses categories of one gender and their letters. The first row changes all of them.
  import { categoriesOf, GENDERS, LETTERS, setChosen, setLetter } from './lib/categories.js';

  let { gender, chosen = $bindable(), disabled } = $props();

  const names = $derived(categoriesOf(gender));
  const used = $derived(names.filter(name => chosen[name]));
</script>

{#snippet row(label, title, items, on, some)}
  <div class="category" data-all={title !== label || null}>
    <label class="check"><input type="checkbox" checked={on} indeterminate={some} {disabled} onchange={e => chosen = setChosen(chosen, items, e.currentTarget.checked)}>{label}</label>
    <div class="tool-group" role="group" aria-label="Písmená, {title}">
      {#each LETTERS as letter (letter)}
        {const targets = $derived(items.length > 1 ? used : items)}
        {const pressed = $derived(targets.length > 0 && targets.every(name => chosen[name]?.includes(letter)))}
        <button type="button" aria-pressed={pressed} disabled={disabled || !targets.length} onclick={() => chosen = setLetter(chosen, targets, letter, !pressed)}>{letter}</button>
      {/each}
    </div>
  </div>
{/snippet}

<div>
  {@render row(GENDERS[gender], `${GENDERS[gender]}, všetky vybrané`, names, used.length === names.length, used.length > 0 && used.length < names.length)}
  {#each names as name (name)}
    {@render row(name, name, [name], !!chosen[name], false)}
  {/each}
</div>
