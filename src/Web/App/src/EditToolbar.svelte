<script>
  // What a click on the map does while courses are being changed.
  import { describeKey, nameWithKey, SELECT, TOOLS } from './lib/tools.js';
  import ToolIcon from './ToolIcon.svelte';

  let { tool = $bindable(), hasCourse, onfinish } = $props();

  const controls = $derived(TOOLS.filter(item => item.kind && (hasCourse || !item.onCourse)));
  const objects = TOOLS.filter(item => item.special);
</script>

{#snippet toolButton(item, isPressed, choose)}
  <button title={nameWithKey(item)} aria-label={item.name} aria-keyshortcuts={describeKey(item)} aria-pressed={isPressed} onclick={choose}>
    <ToolIcon tool={item} /> {item.name} <kbd>{describeKey(item)}</kbd>
  </button>
{/snippet}

<div class="toolbar cluster" role="toolbar" aria-label="Nástroje">
  <div class="tool-group">
    {@render toolButton(SELECT, !tool, () => tool = null)}
    {#each controls as item (item.name)}{@render toolButton(item, tool === item, () => tool = item)}{/each}
  </div>
  <wa-dropdown size="s" onwa-select={event => tool = objects.find(item => item.special === event.detail.item.value)}>
    <button slot="trigger" class="tool-menu" aria-pressed={!!tool?.special}>
      {#if tool?.special}<ToolIcon {tool} /> {tool.name}{:else}Pridať značku{/if} <span aria-hidden="true">▾</span>
    </button>
    {#each objects as item (item.special)}
      <wa-dropdown-item value={item.special}><span slot="icon"><ToolIcon tool={item} /></span>{item.name}{#if item.key}<kbd slot="details">{describeKey(item)}</kbd>{/if}</wa-dropdown-item>
    {/each}
  </wa-dropdown>
  {#if tool}
    <span class="text-quiet text-meta">{tool.hint}</span>
    {#if tool.points > 2}<button class="text-button" onclick={onfinish}>Hotovo</button>{/if}
    <button class="text-button" onclick={() => tool = null}>Zrušiť</button>
  {:else}
    <span class="text-quiet text-meta">Kontrolu alebo číslo potiahni. Klávesa Delete vyberie označenú kontrolu z&nbsp;trate.</span>
  {/if}
</div>
