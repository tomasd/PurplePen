<script>
  import { anchorLabel, locate } from './lib/courses.js';
  import { allowedStates } from './lib/review.js';

  let { comment, course, role, busy, hasAuthor, active, save, onshow } = $props();
  let text = $state('');
  let replying = $state(false);

  const STATE = { open: 'Otvorená', fixed: 'Upravená, čaká na rozhodcu', closed: 'Uzavretá' };
  const EVENT = { open: 'znova otvorené', fixed: 'označené ako upravené', closed: 'uzavreté' };
  const ACTION = { open: 'Znova otvoriť', fixed: 'Označiť ako upravené', closed: 'Uzavrieť' };
  const TONE = { open: 'attention', fixed: 'waiting', closed: 'done' };
  const ROLE = { setter: 'staviteľ', controller: 'rozhodca' };
  const place = $derived(locate(comment.anchor, course));

  async function reply() {
    if (await save({ type: 'reply', comment: comment.id, text: text.trim() })) {
      text = '';
      replying = false;
    }
  }
</script>

<article id="comment-{comment.id}" class="comment stack" style="--gap: var(--wa-space-2xs)" data-active={active}>
  <div class="cluster">
    <span class="text-strong" data-tone={TONE[comment.state]}>{comment.number}</span>
    {#if onshow && place.x !== undefined}
      <button class="text-button text-strong" onclick={onshow}>{anchorLabel(comment.anchor, course)}</button>
    {:else}
      <b>{anchorLabel(comment.anchor, course)}</b>
    {/if}
    <span class="text-quiet text-meta push-end">verzia {comment.version}</span>
  </div>
  {#if place.missing}<p data-tone="waiting">{course ? 'V\u00a0aktuálnej verzii už na trati nie je.' : 'Trať už neexistuje.'}</p>{/if}
  {#each comment.history as item, index (index)}
    <div>
      <b>{item.author}</b> <span class="text-quiet text-meta">({ROLE[item.role]}, {new Date(item.at).toLocaleString('sk', { day: 'numeric', month: 'numeric', hour: 'numeric', minute: '2-digit' })})</span>
      {#if item.kind === 'text'}<p class="pre-wrap">{item.text}</p>{:else}<p class="text-quiet text-meta">{EVENT[item.state]}</p>{/if}
    </div>
  {/each}
  <p class="text-meta" data-tone={TONE[comment.state]}>{STATE[comment.state]}</p>
  {#if replying}
    <wa-textarea class="label-hidden" label="Odpoveď" rows="3" maxlength="4000" value={text} oninput={e => text = e.currentTarget.value}></wa-textarea>
    <div class="cluster">
      <wa-button variant="brand" size="s" disabled={!text.trim() || !hasAuthor || busy} onclick={reply}>Odoslať</wa-button>
      <wa-button appearance="outlined" size="s" onclick={() => replying = false}>Zrušiť</wa-button>
    </div>
  {:else}
    <div class="cluster">
      <button class="text-button" onclick={() => replying = true}>Odpovedať</button>
      {#each allowedStates(comment.state, role) as next (next)}
        <button class="text-button" disabled={busy || !hasAuthor} onclick={() => save({ type: 'state', comment: comment.id, state: next })}>{ACTION[next]}</button>
      {/each}
    </div>
  {/if}
</article>
