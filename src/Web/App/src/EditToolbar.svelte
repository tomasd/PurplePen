<script>
  // What a click on the map does while courses are being changed.
  import { TOOLS } from './lib/tools.js';

  let { tool = $bindable(), hasCourse, onfinish } = $props();

  const controls = $derived(TOOLS.filter(item => item.kind && (hasCourse || !item.onCourse)));
  const objects = TOOLS.filter(item => item.special);
</script>

<div class="toolbar cluster" role="toolbar" aria-label="Nástroje">
  <div class="tool-group">
    <button aria-pressed={!tool} onclick={() => tool = null}>Vybrať a&nbsp;posúvať</button>
    {#each controls as item (item.name)}<button aria-pressed={tool === item} onclick={() => tool = item}>{item.name}</button>{/each}
  </div>
  <select aria-label="Pridať značku" data-active={!!tool?.special} value={tool?.special ?? ''} onchange={event => tool = objects.find(item => item.special === event.currentTarget.value) ?? null}>
    <option value="">Pridať značku</option>
    {#each objects as item (item.special)}<option value={item.special}>{item.name}</option>{/each}
  </select>
  {#if tool}
    <span class="text-quiet text-meta">{tool.hint}</span>
    {#if tool.points > 2}<button class="text-button" onclick={onfinish}>Hotovo</button>{/if}
    <button class="text-button" onclick={() => tool = null}>Zrušiť</button>
  {:else}
    <span class="text-quiet text-meta">Kontrolu alebo číslo potiahni. Klávesa Delete vyberie označenú kontrolu z&nbsp;trate.</span>
  {/if}
</div>
