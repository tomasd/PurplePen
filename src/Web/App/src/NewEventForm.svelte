<script>
  // Makes a new event from a map: its name, and courses without controls, one for each category.
  import CategoryPicker from './CategoryPicker.svelte';
  import { createEvent, readMap } from './core/core.js';
  import { allCategories, courseNames, eventFileName, GENDERS, MAX_NAME } from './lib/categories.js';
  import { openEventFile } from './lib/upload.js';

  let { submitLabel, onsubmit, uploading = $bindable(false) } = $props();

  let mapFile = $state.raw(null);
  let map = $state.raw(null); // { type, scale, dpi } from the file
  let title = $state('');
  let scale = $state('');
  let dpi = $state('');
  let chosen = $state.raw(allCategories());
  let written = $state('');
  let error = $state('');
  let progress = $state(null);
  let reading = $state(false);

  // Only maps from OCAD and OpenOrienteering Mapper know their scale.
  const asksScale = $derived(map && !map.scale);
  const names = $derived(courseNames(chosen, written));
  const isBetween = (value, min, max) => Number(value) >= min && Number(value) <= max; // the same limits as in Purple Pen
  // What has to be filled in or corrected.
  const missing = $derived(!map ? [] : [
    !title.trim() && 'názov pretekov',
    asksScale && !isBetween(scale, 100, 1000000) && 'mierka od 100 do 1\u00a0000\u00a0000',
    map.type === 'Bitmap' && !isBetween(dpi, 10, 10000) && 'rozlíšenie od 10 do 10\u00a0000 DPI',
    names.length === 0 && 'aspoň jedna kategória',
    names.some(name => name.length > MAX_NAME) && `názvy kategórií do ${MAX_NAME} znakov`,
  ].filter(item => item));

  const sendMap = async () => readMap(mapFile.name, new Uint8Array(await mapFile.arrayBuffer()));

  async function chooseMap(file) {
    error = '';
    map = null;
    mapFile = file ?? null;
    if (!file) return;
    if (/\.pdf$/i.test(file.name)) {
      error = 'Mapa v\u00a0PDF sa v\u00a0prehliadači zatiaľ nedá použiť. Funguje OCAD, OpenOrienteering Mapper a\u00a0obrázok.';
      return;
    }
    reading = true;
    try {
      // A copy, because the file can't be read any more after it has been changed on the disk.
      mapFile = new File([await file.arrayBuffer()], file.name);
      map = await sendMap();
      scale = map.scale || '';
      dpi = map.dpi || '';
    } catch (reason) {
      error = `Mapu sa nepodarilo prečítať. Funguje OCAD, OpenOrienteering Mapper a\u00a0obrázok. Podrobnosti: ${reason.message}`;
    }
    reading = false;
  }

  async function submit() {
    error = '';
    uploading = true;
    progress = { text: 'Zakladám preteky', part: 0 };
    try {
      await sendMap(); // Purple Pen could have been started again since the map was chosen.
      const data = await createEvent({ title: title.trim(), courses: names, scale: Number(scale), dpi: Number(dpi) });
      const file = new File([data], eventFileName(title));
      await onsubmit({ event: await openEventFile(file), file, mapFile, note: '', onProgress: (text, part) => progress = { text, part } });
    } catch (reason) {
      error = `Preteky sa nepodarilo založiť. ${reason.message}`;
    }
    progress = null;
    uploading = false;
  }
</script>

<label class="file-field">
  <span class="text-strong">Súbor mapy</span>
  <span class="text-quiet">OCAD, OpenOrienteering Mapper alebo obrázok</span>
  <input type="file" accept=".ocd,.omap,.xmap,.pdf,.png,.jpg,.jpeg,.gif,.bmp,.webp,.tif,.tiff" disabled={reading || !!progress} onclick={e => e.currentTarget.value = ''} onchange={e => chooseMap(e.currentTarget.files[0])}>
</label>
{#if reading}<p class="text-quiet" role="status">Čítam mapu. Prvýkrát sa sťahuje Purple Pen, asi 15 MB.</p>{/if}

{#if map}
  {#if !asksScale}<p>Mierka mapy 1&nbsp;:&nbsp;{map.scale.toLocaleString('sk')}</p>{/if}
  <wa-input label="Názov pretekov" maxlength="200" value={title} disabled={!!progress} oninput={e => title = e.currentTarget.value}></wa-input>
  {#if asksScale}
    <wa-input label="Mierka mapy, 1 :" type="number" min="100" max="1000000" placeholder="10000" value={scale} disabled={!!progress} oninput={e => scale = e.currentTarget.value}></wa-input>
  {/if}
  {#if map.type === 'Bitmap'}
    <wa-input label="Rozlíšenie obrázka, DPI" type="number" min="10" max="10000" value={dpi} disabled={!!progress} oninput={e => dpi = e.currentTarget.value}></wa-input>
  {/if}

  <section class="stack" aria-labelledby="categories">
    <div class="cluster">
      <h3 id="categories">Kategórie</h3>
      <button type="button" class="text-button push-end" disabled={!!progress} onclick={() => chosen = allCategories()}>Všetky bez písmen</button>
      <button type="button" class="text-button" disabled={!!progress} onclick={() => chosen = {}}>Žiadne</button>
    </div>
    <p class="text-quiet">Každá kategória bude samostatná trať. S&nbsp;písmenami vznikne trať pre každé z&nbsp;nich, napríklad M21A a&nbsp;M21E. Písmeno v&nbsp;prvom riadku platí pre všetky vybrané.</p>
    <div class="category-lists">
      {#each Object.keys(GENDERS) as gender (gender)}<CategoryPicker {gender} bind:chosen disabled={!!progress} />{/each}
    </div>
  </section>
  <wa-textarea label="Ďalšie kategórie, oddelené čiarkou" rows="2" placeholder="Open, Náborová" value={written} disabled={!!progress} oninput={e => written = e.currentTarget.value}></wa-textarea>

  <p><span class="text-strong">Počet tratí: {names.length}</span> <span class="text-quiet">{names.join(', ')}</span></p>
  <div class="cluster">
    <wa-button variant="brand" disabled={missing.length > 0 || !!progress} onclick={submit}>{submitLabel}</wa-button>
    {#if missing.length}<span class="text-quiet">Treba ešte: {missing.join(', ')}</span>{/if}
    {#if progress}
      <div class="progress stack" role="status">
        <span>{progress.text}</span>
        <wa-progress-bar value={progress.part * 100} label={progress.text}></wa-progress-bar>
      </div>
    {/if}
  </div>
{/if}
{#if error}<wa-callout class="error" variant="danger" size="s" role="alert">{error}</wa-callout>{/if}
