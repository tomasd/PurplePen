<script>
  // Chooses a Purple Pen file and its map, for the first or the next version.
  import { openEventFile } from './lib/upload.js';

  let { previous = null, askNote = false, submitLabel, onsubmit, uploading = $bindable(false) } = $props();

  let event = $state.raw(null);
  let file = $state.raw(null); // the .ppen file
  let mapFile = $state.raw(null);
  let note = $state('');
  let error = $state('');
  let progress = $state(null);
  let reading = $state(false);

  async function chooseEvent(chosen) {
    if (!chosen) return;
    error = '';
    event = null;
    mapFile = null;
    reading = true;
    try {
      event = await openEventFile(chosen);
      file = chosen;
      if (event.mapType === 'PDF' || event.mapType === 'None') {
        error = event.mapType === 'PDF' ? 'Mapa v\u00a0PDF sa v\u00a0prehliadači zatiaľ nedá použiť. Funguje OCAD, OpenOrienteering Mapper a\u00a0obrázok.'
          : 'Preteky nemajú mapu.';
        event = null;
      }
    } catch (reason) {
      error = `Súbor sa nepodarilo prečítať. ${reason.message}`;
    }
    reading = false;
  }

  async function submit() {
    error = '';
    uploading = true;
    progress = { text: 'Pripravujem', part: 0 };
    try {
      await onsubmit({ event, file, mapFile, note: note.trim(), onProgress: (text, part) => progress = { text, part } });
    } catch (reason) {
      error = `Nepodarilo sa to uložiť. ${reason.message}`;
    }
    progress = null;
    uploading = false;
  }
</script>

<label class="file-field">
  <span class="text-strong">Súbor Purple Pen (.ppen)</span>
  <input type="file" accept=".ppen" disabled={!!progress} onchange={e => chooseEvent(e.currentTarget.files[0])}>
</label>
{#if reading}<p class="text-quiet" role="status">Čítam súbor. Prvýkrát sa sťahuje Purple Pen, asi 12 MB.</p>{/if}

{#if event}
  <p class="summary">{event.title}, počet tratí: {event.courses.length}</p>
  <label class="file-field">
    <span class="text-strong">Súbor mapy</span>
    <span class="text-quiet">Vyber {event.mapFile}. Súbor .ppen obsahuje len názov mapy.</span>
    <input type="file" disabled={!!progress} onchange={e => mapFile = e.currentTarget.files[0] ?? null}>
  </label>
  {#if mapFile && mapFile.name.toLowerCase() !== event.mapFile.toLowerCase()}
    <p data-tone="waiting">Trate boli nakreslené na mape {event.mapFile}. Skontroluj, či je to tá istá mapa.</p>
  {/if}
  {#if previous}<p class="text-quiet">Ak sa mapa nezmenila, nenahráva sa znova.</p>{/if}
  {#if askNote}
    <wa-input label="Čo sa zmenilo (nepovinné)" maxlength="300" value={note} disabled={!!progress} oninput={e => note = e.currentTarget.value}></wa-input>
  {/if}
  <div class="cluster">
    <wa-button variant="brand" disabled={!mapFile || !!progress} onclick={submit}>{submitLabel}</wa-button>
    {#if progress}
      <div class="progress stack" role="status">
        <span>{progress.text}</span>
        <wa-progress-bar value={progress.part * 100} label={progress.text}></wa-progress-bar>
      </div>
    {/if}
  </div>
{/if}
{#if error}<wa-callout class="error" variant="danger" size="s" role="alert">{error}</wa-callout>{/if}
