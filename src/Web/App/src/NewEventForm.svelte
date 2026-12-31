<script>
  // Makes a new event from a map: its name, and courses without controls, one for each category.
  import CategoryPicker from './CategoryPicker.svelte';
  import MapCrop from './MapCrop.svelte';
  import { createEvent, cropMap, readMap } from './core/core.js';
  import { allCategories, courseNames, eventFileName, GENDERS, MAX_NAME } from './lib/categories.js';
  import { croppedName } from './lib/crop.js';
  import { openEventFile } from './lib/upload.js';

  let { submitLabel, onsubmit, uploading = $bindable(false) } = $props();

  let mapFile = $state.raw(null);
  let map = $state.raw(null); // { type, scale, dpi } from the file
  let wholeMap = $state.raw(null); // the file that was chosen, when mapFile is only a part of it
  let area = $state.raw(null); // that the map is cropped to
  let isCropping = $state(false); // while the rectangle is being chosen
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
    isCropping && 'potvrdiť alebo zrušiť výrez',
    names.length === 0 && 'aspoň jedna kategória',
    names.some(name => name.length > MAX_NAME) && `názvy kategórií do ${MAX_NAME} znakov`,
  ].filter(item => item));

  const sendMap = async () => readMap(mapFile.name, new Uint8Array(await mapFile.arrayBuffer()));

  async function chooseMap(file) {
    error = '';
    map = null;
    mapFile = file ?? null;
    wholeMap = null;
    area = null;
    isCropping = false;
    if (!file) return;
    if (/\.pdf$/i.test(file.name)) {
      error = 'Mapa v\u00a0PDF sa v\u00a0prehliadači zatiaľ nedá použiť. Funguje OCAD, OpenOrienteering Mapper a\u00a0obrázok.';
      return;
    }
    reading = true;
    try {
      // A copy, because the file can't be read any more after it has been changed on the disk.
      mapFile = new File([await file.arrayBuffer()], file.name);
      if (await mapFile.slice(0, 4).text() === 'EMOC') {
        error = 'Táto mapa je zašifrovaná a\u00a0v\u00a0prehliadači sa nedá použiť.';
        reading = false;
        return;
      }
      map = await sendMap();
      scale = map.scale || '';
      dpi = map.dpi || '';
    } catch (reason) {
      error = `Mapu sa nepodarilo prečítať. Funguje OCAD, OpenOrienteering Mapper a\u00a0obrázok. Podrobnosti: ${reason.message}`;
    }
    reading = false;
  }

  let areaBefore; // to return to when cropping is cancelled

  function startCrop() {
    error = '';
    areaBefore = area;
    isCropping = true;
  }

  function cancelCrop() {
    error = '';
    area = areaBefore;
    isCropping = false;
  }

  // Always cuts the original file, so that the rectangle can be enlarged later.
  async function crop() {
    error = '';
    reading = true;
    const original = wholeMap ?? mapFile;
    try {
      const data = await cropMap(original.name, new Uint8Array(await original.arrayBuffer()), area);
      mapFile = new File([data], croppedName(original.name));
      wholeMap = original;
      isCropping = false;
    } catch (reason) {
      error = reason.message.includes('crop:empty') ? 'Vo výreze nič nie je.' : `Mapu sa nepodarilo orezať. ${reason.message}`;
    }
    reading = false;
  }

  function useWholeMap() {
    mapFile = wholeMap;
    wholeMap = null;
    area = null;
  }

  function downloadMap() {
    const url = URL.createObjectURL(mapFile);
    Object.assign(document.createElement('a'), { href: url, download: mapFile.name }).click();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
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
      // The .ppen file refers to it, and nobody else has it.
      if (wholeMap) downloadMap();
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
{#if reading && !map}<p class="text-quiet" role="status">Čítam mapu. Prvýkrát sa sťahuje Purple Pen, asi 15 MB.</p>{/if}

{#if map}
  {#if !asksScale}<p>Mierka mapy 1&nbsp;:&nbsp;{map.scale.toLocaleString('sk')}</p>{/if}
  {#if isCropping}
    <section class="stack" aria-label="Orezanie mapy">
      <MapCrop file={wholeMap ?? mapFile} scale={map.scale} bind:area disabled={reading} onerror={reason => { cancelCrop(); error = `Mapu sa nepodarilo nakresliť. ${reason.message}`; }} />
      <div class="cluster">
        <wa-button variant="brand" size="s" disabled={!area || reading} onclick={crop}>{reading ? 'Orezáva sa' : 'Orezať mapu'}</wa-button>
        <wa-button appearance="outlined" size="s" disabled={reading} onclick={cancelCrop}>Zrušiť</wa-button>
      </div>
    </section>
  {:else if map.type === 'OCAD'}
    <div class="cluster">
      {#if wholeMap}
        <span role="status" tabindex="-1" {@attach node => node.focus()}>Použije sa výrez {mapFile.name}. Po založení sa stiahne, .ppen ho v&nbsp;Purple Pene potrebuje.</span>
        <button type="button" class="text-button" disabled={!!progress} onclick={downloadMap}>Stiahnuť</button>
        <button type="button" class="text-button" disabled={!!progress} onclick={startCrop}>Zmeniť</button>
        <button type="button" class="text-button" disabled={!!progress} onclick={useWholeMap}>Použiť celú mapu</button>
      {:else}
        <wa-button appearance="outlined" size="s" disabled={!!progress} onclick={startCrop}>Orezať mapu na výrez</wa-button>
      {/if}
    </div>
  {/if}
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
