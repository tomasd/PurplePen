<script>
  import { onMount, tick } from 'svelte';
  import CommentThread from './CommentThread.svelte';
  import PlanTable from './PlanTable.svelte';
  import ControlDescription from './ControlDescription.svelte';
  import MapView from './MapView.svelte';
  import VersionForm from './VersionForm.svelte';
  import { makeLink, openReview } from './lib/api.js';
  import { anchorLabel, compareCourses, controlLabel, fingerprint, locate, sharedWith } from './lib/courses.js';
  import { formatKm, formatMeters } from './lib/format.js';
  import { approvalState, buildReview, waitsFor } from './lib/review.js';
  import { getAuthor, removeMyReview, setAuthor } from './lib/storage.js';
  import { uploadVersion } from './lib/upload.js';

  let { link } = $props();
  const REFRESH = 10000;

  let review;
  let role = $state('');
  let entries = $state.raw([]);
  let contents = $state.raw([]); // of versions, in the same order
  let loadError = $state('');
  let actionError = $state('');
  let author = $state(getAuthor());
  let view = $state('map');
  let courseId = $state(null);
  let anchor = $state.raw(null);
  let text = $state('');
  let activeComment = $state(null);
  let showClosed = $state(false);
  let showChanges = $state(true);
  let addingVersion = $state(false);
  let uploading = $state(false);
  let copied = $state(false);
  let busy = $state(false);
  let mapView = $state();

  const isSetter = $derived(role === 'setter');
  const log = $derived(buildReview(entries));
  const current = $derived(contents.at(-1));
  const previous = $derived(contents.at(-2));
  const courses = $derived(current?.courses ?? []);
  const course = $derived(courses.find(item => item.id === courseId) ?? courses[0]);
  const changesOf = item => previous ? compareCourses(previous.courses.find(old => old.id === item.id), item, current.mapScale) : null;
  const changes = $derived(course && changesOf(course));
  const removedCourses = $derived(previous ? previous.courses.filter(old => !courses.some(item => item.id === old.id)) : []);
  const courseComments = $derived(log.comments.filter(comment => comment.anchor.course === course?.id));
  const orphans = $derived(log.comments.filter(comment => comment.state !== 'closed' && current && !courses.some(item => item.id === comment.anchor.course)));
  const visibleComments = $derived(courseComments.filter(comment => showClosed || comment.state !== 'closed' || comment.id === activeComment));
  const pins = $derived.by(() => {
    const used = new Map();
    return visibleComments.flatMap(comment => {
      const place = locate(comment.anchor, course);
      if (place.missing || place.x === undefined) return [];
      const key = `${place.x},${place.y}`;
      const count = used.get(key) ?? 0;
      used.set(key, count + 1);
      return [{ id: comment.id, number: comment.number, state: comment.state, active: comment.id === activeComment, ...place, offset: count * 24 }];
    });
  });
  const mine = $derived(log.comments.filter(comment => waitsFor(comment) === role).length);
  const selection = $derived.by(() => {
    if (!anchor || !course) return null;
    if (anchor.kind === 'control') {
      const control = course.controls.find(item => item.id === anchor.control);
      return control && { title: anchorLabel(anchor, course), detail: control.text, control, shared: sharedWith(anchor, course, courses) };
    }
    if (anchor.kind === 'leg') {
      const leg = course.legs.find(item => item.from === anchor.from && item.to === anchor.to);
      return leg && { title: anchorLabel(anchor, course), detail: `Vzdušnou čiarou ${formatMeters(leg.length)}`, shared: sharedWith(anchor, course, courses) };
    }
    return { title: `Celá trať ${course.name}`, detail: '', shared: [] };
  });

  const openCount = item => log.comments.filter(comment => comment.anchor.course === item.id && comment.state !== 'closed').length;

  // What has to be done about a course, in one word.
  function status(item) {
    const approval = approvalState(log.approvals, item);
    if (approval === 'approved') return { text: 'schválená', tone: 'done' };
    if (approval === 'outdated') return { text: 'zmenená po schválení', tone: 'waiting' };
    return changesOf(item) ? { text: 'zmenená', tone: 'waiting' } : { text: '' };
  }
  function planStatus(item) {
    const count = openCount(item);
    return count ? { text: `pripomienky: ${count}`, tone: 'attention' } : status(item);
  }

  let refreshing;
  // Only one refresh runs at a time, so that entries aren't added twice.
  function refresh() {
    return refreshing ??= (async () => {
      const result = await review.getEntries(entries.at(-1)?.seq ?? 0);
      const all = [...entries, ...result.entries];
      const { versions } = buildReview(all);
      const added = await Promise.all(versions.slice(contents.length).map(async version => {
        const content = JSON.parse(new TextDecoder().decode(await review.getBlob(version.blob)));
        return { ...content, courses: content.courses.map(item => ({ ...item, mapHash: content.map.hash })) };
      }));
      role = result.role;
      if (result.entries.length > 0) entries = all;
      if (added.length > 0) contents = [...contents, ...added];
      if (!courses.some(item => item.id === courseId)) {
        if (courseId !== null) actionError = 'Trať, ktorá bola otvorená, v\u00a0novej verzii nie je.';
        chooseCourse(courses[0]?.id ?? null);
      }
    })().finally(() => { refreshing = undefined; });
  }

  // Shows what has just been saved. When it fails, the next regular refresh shows it.
  async function reload() {
    try {
      await refreshing?.catch(() => {});
      await refresh();
    } catch (error) {
      loadError = error.message;
    }
  }

  onMount(() => {
    let timer;
    let stopped = false;
    const run = async () => {
      try {
        if (!document.hidden) {
          review ??= await openReview(link);
          await refresh();
          loadError = '';
        }
      } catch (error) {
        loadError = error.message;
        if (error.status === 401) return;
      }
      if (!stopped) timer = setTimeout(run, REFRESH);
    };
    run();
    return () => { stopped = true; clearTimeout(timer); };
  });

  // Saves an entry and shows it. Returns whether it was saved.
  async function save(entry) {
    actionError = '';
    busy = true;
    try {
      await review.addEntry({ ...entry, author: author.trim() });
      setAuthor(author.trim());
      await reload();
      return true;
    } catch (error) {
      actionError = `Neuložilo sa to. ${error.message}`;
      return false;
    } finally {
      busy = false;
    }
  }

  async function addComment() {
    const id = crypto.randomUUID();
    const control = course.controls.find(item => item.id === anchor.control);
    const label = control ? controlLabel(control)
      : anchor.kind === 'leg' ? anchorLabel(anchor, course).replace('Úsek ', '') : course.name;
    if (await save({ type: 'comment', id, anchor: { ...anchor, course: course.id, label, code: control?.code, x: control?.x, y: control?.y }, version: contents.length, text: text.trim() })) {
      text = '';
      anchor = null;
      activeComment = id;
    }
  }

  function select(newAnchor) {
    anchor = newAnchor;
    activeComment = null;
  }

  async function showComment(id, move) {
    activeComment = id;
    anchor = null;
    await tick();
    document.getElementById(`comment-${id}`)?.scrollIntoView({ block: 'nearest' });
    const place = locate(log.comments.find(comment => comment.id === id).anchor, course);
    if (move && place.x !== undefined) mapView.show([place]);
  }

  function chooseCourse(id) {
    courseId = id;
    anchor = null;
    activeComment = null;
  }

  // A component can have the focus only after it has been drawn for the first time.
  const focus = node => { node.updateComplete.then(() => node.focus()); };

  // Opens a course from the plan, and one of its legs if it is given.
  function showOnMap(id, newAnchor = null) {
    chooseCourse(id);
    anchor = newAnchor;
    if (newAnchor) mapView.show(course.controls.filter(control => control.id === newAnchor.from || control.id === newAnchor.to));
    view = 'map';
  }

  async function loadTile(name) {
    return URL.createObjectURL(new Blob([await review.getBlob(`${current.map.id}_${name}`)], { type: 'image/webp' }));
  }

  async function copyLink() {
    await navigator.clipboard.writeText(makeLink(link.id, link.key, log.controllerToken));
    copied = true;
    setTimeout(() => copied = false, 2500);
  }

  async function replaceLink() {
    if (!confirm('Doterajší odkaz rozhodcu prestane fungovať. Pokračovať?')) return;
    try {
      await review.replaceControllerToken(author.trim());
      await reload();
    } catch (error) {
      actionError = error.message;
    }
  }

  async function removeReview() {
    if (!confirm('Zmazať trate, mapu aj všetky pripomienky zo servera? Nedá sa to vrátiť.')) return;
    try {
      await review.deleteReview();
      removeMyReview(link.id);
      location.hash = '';
    } catch (error) {
      actionError = error.message;
    }
  }

  async function addVersion({ event, mapFile, note, onProgress }) {
    await uploadVersion({ review, event, mapFile, previous: current, note, author: author.trim(), onProgress });
    await reload();
    addingVersion = false;
  }
</script>

<svelte:head><title>{current ? `${current.title}, review` : 'Review tratí'}</title></svelte:head>

{#if !current}
  <main class="center">
    {#if loadError}<wa-callout class="error" variant="danger" size="s" role="alert">{loadError}</wa-callout>{:else}<p role="status">Načítavam trate</p>{/if}
  </main>
{:else}
  <div class="app">
    <header class="toolbar cluster">
      <b class="text-title">{current.title}</b>
      <span class="text-quiet text-meta">{isSetter ? 'Staviteľ' : 'Rozhodca'}, verzia {contents.length}</span>
      <nav class="tabs" aria-label="Zobrazenie">
        <button aria-current={view === 'map' ? 'page' : null} onclick={() => view = 'map'}>Mapa</button>
        <button aria-current={view === 'plan' ? 'page' : null} onclick={() => view = 'plan'}>Plán</button>
      </nav>
      {#if loadError}<span class="error" data-tone="attention" role="alert">{loadError}</span>
      {:else}<span data-tone={mine ? 'attention' : 'done'}>{mine ? `Čaká na teba: ${mine}` : 'Nič na teba nečaká'}</span>{/if}
      <div class="cluster push-end"><span aria-hidden="true">Meno</span><wa-input class="author label-hidden" size="s" maxlength="60" label="Meno" value={author} oninput={e => author = e.currentTarget.value}></wa-input></div>
      {#if isSetter}
        <wa-button appearance="outlined" size="s" onclick={() => addingVersion = true}>Nahrať novú verziu</wa-button>
        <wa-button variant="brand" size="s" disabled={!log.controllerToken} onclick={copyLink}>{copied ? 'Odkaz je skopírovaný' : 'Kopírovať odkaz pre rozhodcu'}</wa-button>
      {/if}
    </header>
    {#if actionError}<wa-callout class="error" variant="danger" size="s" role="alert">{actionError}</wa-callout>{/if}

    <main class="fill-last" hidden={view !== 'plan'}>
      {#if view === 'plan'}<PlanTable {courses} plan={log.plan} {isSetter} status={planStatus} {save} onshow={showOnMap} />{/if}
    </main>

    <main class="workspace" hidden={view !== 'map'}>
      <aside class="rail">
        <h2 class="wide-only">Trate</h2>
        <div class="course-list">
          {#each courses as item (item.id)}
            {const { text: statusText, tone } = $derived(status(item))}
            <button aria-current={item.id === course.id} onclick={() => chooseCourse(item.id)}>
              <b>{item.name}</b><span data-tone="attention">{openCount(item) || ''}</span>
              <small class="text-quiet">{formatKm(item.length)}&nbsp;km{item.climb ? `, ${formatMeters(item.climb)}` : ''}</small>
              <small data-tone={tone}>{statusText}</small>
            </button>
          {/each}
        </div>
        {#if removedCourses.length}<section class="wide-only text-quiet">Zrušené trate: {removedCourses.map(item => item.name).join(', ')}</section>{/if}

        <h2 class="wide-only">Verzie</h2>
        <section class="wide-only stack">
          {#each log.versions.toReversed() as version (version.number)}
            <div><b>{version.number}.</b> <span class="numeric">{new Date(version.at).toLocaleString('sk', { dateStyle: 'short', timeStyle: 'short' })}</span>
              {#if version.note}<p class="text-quiet text-meta">{version.note}</p>{/if}</div>
          {/each}
        </section>
        {#if isSetter}
          <section class="wide-only stack">
            <button class="text-button" onclick={replaceLink}>Zrušiť odkaz rozhodcu a&nbsp;vytvoriť nový</button>
            <button class="text-button" onclick={removeReview}>Zmazať zo servera</button>
          </section>
        {/if}
      </aside>

      {#key current.map.id}
        <MapView bind:this={mapView} map={current.map} {course} drawings={current.drawings} changes={showChanges ? changes : null} {pins} selected={anchor} {loadTile} onselect={select} onpin={id => showComment(id, false)} />
      {/key}

      <aside class="rail">
        {#if selection}
          <h2>{selection.title}</h2>
          <section class="stack">
            {#if selection.control?.symbols}<ControlDescription control={selection.control} symbols={current.symbols} />{/if}
            {#if selection.detail}<p>{selection.detail}</p>{/if}
            {#if selection.shared.length}<p class="text-quiet text-meta">Rovnako aj: {selection.shared.join(', ')}</p>{/if}
            <wa-textarea class="label-hidden" label="Nová pripomienka" placeholder="Pripomienka" rows="3" maxlength="4000" {@attach focus} value={text} oninput={e => text = e.currentTarget.value}></wa-textarea>
            <div class="cluster">
              <wa-button variant="brand" size="s" disabled={!text.trim() || !author.trim() || busy} onclick={addComment}>Pridať pripomienku</wa-button>
              <wa-button appearance="outlined" size="s" onclick={() => anchor = null}>Zrušiť</wa-button>
            </div>
            {#if !author.trim()}<p data-tone="attention">Najprv vyplň hore svoje meno.</p>{/if}
          </section>
        {/if}

        {#if changes}
          <h2>Zmeny od verzie {contents.length - 1}</h2>
          <section class="changes stack">
            {#if changes.newMap}<p>Zmenila sa mapa.</p>{/if}
            {#if changes.isNew}<p>Nová trať.</p>{/if}
            {#each changes.moved as { control, meters } (control.id)}<p>{controlLabel(control)} posunutá o&nbsp;{formatMeters(meters)}</p>{/each}
            {#each changes.added as control (control.id)}<p>{controlLabel(control)} pridaná</p>{/each}
            {#each changes.removed as control (control.id)}<p>{controlLabel(control)} odstránená</p>{/each}
            {#if changes.newObjects}<p>Zmenené zakázané oblasti, priechody alebo iné značky</p>{/if}
            {#if changes.reordered}<p>Zmenené poradie kontrol</p>{/if}
            {#if !changes.isNew && !changes.moved.length && !changes.added.length && !changes.removed.length && !changes.reordered && !changes.newObjects && !changes.newMap}<p>Zmenený kód, popis, prevýšenie alebo kreslenie úsekov.</p>{/if}
            {#if !changes.isNew}<wa-checkbox size="s" checked={showChanges} onchange={e => showChanges = e.currentTarget.checked}>Ukázať pôvodné miesta na mape</wa-checkbox>{/if}
          </section>
        {/if}

        <h2>Pripomienky na {course.name} ({courseComments.length})</h2>
        {#if !visibleComments.length}<section class="text-quiet">{courseComments.length ? 'Všetky sú uzavreté.' : 'Klikni na kontrolu alebo úsek na mape a\u00a0napíš, čo treba zmeniť.'}</section>{/if}
        {#each visibleComments as comment (comment.id)}
          <CommentThread {comment} {course} {role} {busy} hasAuthor={!!author.trim()} active={comment.id === activeComment} {save} onshow={() => showComment(comment.id, true)} />
        {/each}
        <section class="cluster">
          <button class="text-button" onclick={() => select({ kind: 'course' })}>Pripomienka k&nbsp;celej trati</button>
          {#if courseComments.some(comment => comment.state === 'closed')}
            <wa-checkbox size="s" checked={showClosed} onchange={e => showClosed = e.currentTarget.checked}>Ukázať uzavreté</wa-checkbox>
          {/if}
        </section>

        {#if orphans.length}
          <h2>Na zrušených tratiach</h2>
          {#each orphans as comment (comment.id)}
            <CommentThread {comment} course={undefined} {role} {busy} hasAuthor={!!author.trim()} active={false} {save} />
          {/each}
        {/if}

        {#if role === 'controller'}
          {const approval = $derived(approvalState(log.approvals, course))}
          <section class="stack">
            {#if approval === 'approved'}
              <p data-tone="done">Trať {course.name} je schválená.</p>
              <button class="text-button" disabled={busy} onclick={() => save({ type: 'approval', course: course.id, fingerprint: null })}>Zrušiť schválenie</button>
            {:else}
              {#if approval === 'outdated'}<p data-tone="waiting">Trať sa po schválení zmenila.</p>{/if}
              <wa-button appearance="outlined" size="s" disabled={busy || !author.trim()} onclick={() => save({ type: 'approval', course: course.id, fingerprint: fingerprint(course) })}>Schváliť trať {course.name}</wa-button>
            {/if}
          </section>
        {/if}
      </aside>
    </main>
  </div>

  <wa-dialog label="Nová verzia tratí" open={addingVersion}
    onwa-hide={event => { if (uploading) event.preventDefault(); else addingVersion = false; }}>
    {#if addingVersion}
      <div class="stack" style="--gap: var(--wa-space-m)">
        <p class="text-quiet">Pripomienky zostanú na svojich kontrolách. Použi ten istý súbor .ppen, v&nbsp;ktorom si trate upravil.</p>
        <VersionForm askNote previous={current} submitLabel="Nahrať verziu {contents.length + 1}" onsubmit={addVersion} bind:uploading />
      </div>
    {/if}
  </wa-dialog>
{/if}
