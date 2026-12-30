<script>
  import { anchorLabel, locate } from './lib/courses.js';
  import { allowedStates } from './lib/review.js';

  let { comment, course, role, busy, hasAuthor, active, save, onshow } = $props();
  let text = $state('');
  let replying = $state(false);

  const STATE = { open: 'Otvorená', fixed: 'Upravená, čaká na rozhodcu', closed: 'Uzavretá' };
  const EVENT = { open: 'znova otvorené', fixed: 'označené ako upravené', closed: 'uzavreté' };
  const ACTION = { open: 'Znova otvoriť', fixed: 'Označiť ako upravené', closed: 'Uzavrieť' };
  const ROLE = { setter: 'staviteľ', controller: 'rozhodca' };
  const place = $derived(locate(comment.anchor, course));

  async function reply() {
    if (await save({ type: 'reply', comment: comment.id, text: text.trim() })) {
      text = '';
      replying = false;
    }
  }
</script>

<article id="comment-{comment.id}" class={{ active }}>
  <div class="head">
    <span class="number {comment.state}">{comment.number}</span>
    {#if onshow && place.x !== undefined}
      <button class="link title" onclick={onshow}>{anchorLabel(comment.anchor, course)}</button>
    {:else}
      <b class="title">{anchorLabel(comment.anchor, course)}</b>
    {/if}
    <span class="muted">verzia {comment.version}</span>
  </div>
  {#if place.missing}<p class="fixed">{course ? 'V aktuálnej verzii už na trati nie je.' : 'Trať už neexistuje.'}</p>{/if}
  {#each comment.history as item, index (index)}
    <p class="item">
      <b>{item.author}</b> <span class="muted">({ROLE[item.role]}, {new Date(item.at).toLocaleString('sk', { day: 'numeric', month: 'numeric', hour: 'numeric', minute: '2-digit' })})</span><br>
      {#if item.kind === 'text'}<span class="text">{item.text}</span>{:else}<span class="muted">{EVENT[item.state]}</span>{/if}
    </p>
  {/each}
  <p class={comment.state}>{STATE[comment.state]}</p>
  {#if replying}
    <textarea aria-label="Odpoveď" maxlength="4000" bind:value={text}></textarea>
    <div class="actions">
      <button class="primary" disabled={!text.trim() || !hasAuthor || busy} onclick={reply}>Odoslať</button>
      <button onclick={() => replying = false}>Zrušiť</button>
    </div>
  {:else}
    <div class="actions">
      <button class="link" onclick={() => replying = true}>Odpovedať</button>
      {#each allowedStates(comment.state, role) as next (next)}
        <button class="link" disabled={busy || !hasAuthor} onclick={() => save({ type: 'state', comment: comment.id, state: next })}>{ACTION[next]}</button>
      {/each}
    </div>
  {/if}
</article>

<style>
  article { padding: 9px 10px; border-bottom: 1px solid #e4e4e4; border-left: 3px solid transparent; }
  article.active { border-left-color: #0b5cad; background: #f5f9fd; }
  .head { display: flex; gap: 7px; align-items: baseline; }
  .title { font-weight: 600; flex: 1; text-align: left; }
  .number { font-weight: 700; }
  p { margin: 4px 0; }
  .text { white-space: pre-wrap; overflow-wrap: anywhere; }
  textarea { margin-bottom: 6px; }
</style>
