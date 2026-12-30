<script>
  // Chooses a Purple Pen file and its map, for the first or the next version.
  import { openEventFile } from './lib/upload.js';

  let { previous = null, askNote = false, submitLabel, onsubmit, uploading = $bindable(false) } = $props();

  let event = $state.raw(null);
  let mapFile = $state.raw(null);
  let note = $state('');
  let error = $state('');
  let progress = $state(null);
  let reading = $state(false);

  async function chooseEvent(file) {
    if (!file) return;
    error = '';
    event = null;
    mapFile = null;
    reading = true;
    try {
      event = await openEventFile(file);
      if (event.mapType === 'PDF' || event.mapType === 'None') {
        error = event.mapType === 'PDF' ? 'Mapa v PDF sa v prehliadači zatiaľ nedá použiť. Funguje OCAD, OpenOrienteering Mapper a obrázok.'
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
      await onsubmit({ event, mapFile, note: note.trim(), onProgress: (text, part) => progress = { text, part } });
    } catch (reason) {
      error = `Nepodarilo sa to uložiť. ${reason.message}`;
    }
    progress = null;
    uploading = false;
  }
</script>

<label>
  <b>Súbor Purple Pen (.ppen)</b><br>
  <input type="file" accept=".ppen" disabled={!!progress} onchange={e => chooseEvent(e.currentTarget.files[0])}>
</label>
{#if reading}<p class="muted">Čítam súbor. Prvýkrát sa sťahuje Purple Pen, asi 12 MB.</p>{/if}

{#if event}
  <p class="summary">{event.title}, počet tratí: {event.courses.length}</p>
  <label>
    <b>Súbor mapy</b><br>
    <span class="muted">Vyber {event.mapFile}. Súbor .ppen obsahuje len názov mapy.</span><br>
    <input type="file" disabled={!!progress} onchange={e => mapFile = e.currentTarget.files[0] ?? null}>
  </label>
  {#if mapFile && mapFile.name.toLowerCase() !== event.mapFile.toLowerCase()}
    <p class="fixed">Trate boli nakreslené na mape {event.mapFile}. Skontroluj, či je to tá istá mapa.</p>
  {/if}
  {#if previous}<p class="muted">Ak sa mapa nezmenila, nenahráva sa znova.</p>{/if}
  {#if askNote}
    <label class="note"><b>Čo sa zmenilo</b> (nepovinné)<br><input type="text" maxlength="300" bind:value={note} disabled={!!progress}></label>
  {/if}
  <div class="actions">
    <button class="primary" disabled={!mapFile || !!progress} onclick={submit}>{submitLabel}</button>
    {#if progress}
      <span role="status">{progress.text} <progress value={progress.part}></progress></span>
    {/if}
  </div>
{/if}
{#if error}<p class="error" role="alert">{error}</p>{/if}

<style>
  label { display: block; margin-bottom: 12px; }
  input[type="file"] { margin-top: 5px; max-width: 100%; }
  input[type="text"] { margin-top: 5px; }
  progress { vertical-align: middle; margin-left: 6px; }
</style>
