<script>
  import { onMount, tick } from 'svelte';
  import CommentThread from './CommentThread.svelte';
  import MapView from './MapView.svelte';
  import VersionForm from './VersionForm.svelte';
  import { makeLink, openReview } from './lib/api.js';
  import { anchorLabel, compareCourses, controlLabel, fingerprint, locate, sharedWith } from './lib/courses.js';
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
      return control && { title: anchorLabel(anchor, course), detail: control.text, shared: sharedWith(anchor, course, courses) };
    }
    if (anchor.kind === 'leg') {
      const leg = course.legs.find(item => item.from === anchor.from && item.to === anchor.to);
      return leg && { title: anchorLabel(anchor, course), detail: `Vzdušnou čiarou ${leg.length} m`, shared: sharedWith(anchor, course, courses) };
    }
    return { title: `Celá trať ${course.name}`, detail: '', shared: [] };
  });

  const km = meters => (meters / 1000).toLocaleString('sk', { minimumFractionDigits: 1, maximumFractionDigits: 1 });
  const openCount = item => log.comments.filter(comment => comment.anchor.course === item.id && comment.state !== 'closed').length;
  const approvalText = { approved: 'schválená', outdated: 'zmenená po schválení', none: '' };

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
        if (courseId !== null) actionError = 'Trať, ktorá bola otvorená, v novej verzii nie je.';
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
  <main class="page">
    {#if loadError}<p class="error" role="alert">{loadError}</p>{:else}<p role="status">Načítavam trate</p>{/if}
  </main>
{:else}
  <div class="layout">
    <header>
      <b>{current.title}</b>
      <span class="muted">{isSetter ? 'Staviteľ' : 'Rozhodca'}, verzia {contents.length}</span>
      {#if loadError}<span class="error" role="alert">{loadError}</span>
      {:else}<span class={mine ? 'open' : 'ok'}>{mine ? `Čaká na teba: ${mine}` : 'Nič na teba nečaká'}</span>{/if}
      <span class="space"></span>
      <label class="author">Meno <input type="text" maxlength="60" bind:value={author}></label>
      {#if isSetter}
        <button onclick={() => addingVersion = true}>Nahrať novú verziu</button>
        <button class="primary" disabled={!log.controllerToken} onclick={copyLink}>{copied ? 'Odkaz je skopírovaný' : 'Kopírovať odkaz pre rozhodcu'}</button>
      {/if}
    </header>

    <aside class="left">
      <h2>Trate</h2>
      {#each courses as item (item.id)}
        {const approval = $derived(approvalState(log.approvals, item))}
        {const count = $derived(openCount(item))}
        <button class={['course', { on: item.id === course.id }]} onclick={() => chooseCourse(item.id)}>
          <b>{item.name}</b><span class="open">{count || ''}</span>
          <small>{km(item.length)} km{item.climb ? `, ${item.climb} m` : ''}</small>
          <small class={approval === 'approved' ? 'ok' : 'fixed'}>{approvalText[approval] || (changesOf(item) ? 'zmenená' : '')}</small>
        </button>
      {/each}
      {#if removedCourses.length}<p class="pad muted">Zrušené trate: {removedCourses.map(item => item.name).join(', ')}</p>{/if}

      <h2>Verzie</h2>
      {#each log.versions.toReversed() as version (version.number)}
        <div class="pad"><b>{version.number}.</b> {new Date(version.at).toLocaleString('sk', { dateStyle: 'short', timeStyle: 'short' })}
          {#if version.note}<br><span class="muted">{version.note}</span>{/if}</div>
      {/each}
      {#if isSetter}
        <div class="pad manage">
          <button class="link" onclick={replaceLink}>Zrušiť odkaz rozhodcu a vytvoriť nový</button>
          <button class="link" onclick={removeReview}>Zmazať zo servera</button>
        </div>
      {/if}
    </aside>

    {#key current.map.id}
      <MapView bind:this={mapView} map={current.map} {course} changes={showChanges ? changes : null} {pins} selected={anchor} {loadTile} onselect={select} onpin={id => showComment(id, false)} />
    {/key}

    <aside class="right">
      {#if actionError}<p class="pad error" role="alert">{actionError}</p>{/if}
      {#if selection}
        <h2>{selection.title}</h2>
        <div class="pad">
          {#if selection.detail}<p>{selection.detail}</p>{/if}
          {#if selection.shared.length}<p class="muted">Rovnako aj: {selection.shared.join(', ')}</p>{/if}
          <!-- svelte-ignore a11y_autofocus -->
          <textarea aria-label="Nová pripomienka" placeholder="Pripomienka" maxlength="4000" autofocus bind:value={text}></textarea>
          <div class="actions">
            <button class="primary" disabled={!text.trim() || !author.trim() || busy} onclick={addComment}>Pridať pripomienku</button>
            <button onclick={() => anchor = null}>Zrušiť</button>
          </div>
          {#if !author.trim()}<p class="open hint">Najprv vyplň hore svoje meno.</p>{/if}
        </div>
      {/if}

      {#if changes}
        <h2>Zmeny od verzie {contents.length - 1}</h2>
        <div class="pad">
          {#if changes.newMap}<p>Zmenila sa mapa.</p>{/if}
          {#if changes.isNew}<p>Nová trať.</p>{/if}
          {#each changes.moved as { control, meters } (control.id)}<p>{controlLabel(control)} posunutá o {meters} m</p>{/each}
          {#each changes.added as control (control.id)}<p>{controlLabel(control)} pridaná</p>{/each}
          {#each changes.removed as control (control.id)}<p>{controlLabel(control)} odstránená</p>{/each}
          {#if changes.reordered}<p>Zmenené poradie kontrol</p>{/if}
          {#if !changes.isNew && !changes.moved.length && !changes.added.length && !changes.removed.length && !changes.reordered && !changes.newMap}<p>Zmenený kód, popis, prevýšenie alebo kreslenie úsekov.</p>{/if}
          {#if !changes.isNew}<label><input type="checkbox" bind:checked={showChanges}> Ukázať pôvodné miesta na mape</label>{/if}
        </div>
      {/if}

      <h2>Pripomienky na {course.name} ({courseComments.length})</h2>
      {#if !visibleComments.length}<p class="pad muted">{courseComments.length ? 'Všetky sú uzavreté.' : 'Klikni na kontrolu alebo úsek na mape a napíš, čo treba zmeniť.'}</p>{/if}
      {#each visibleComments as comment (comment.id)}
        <CommentThread {comment} {course} {role} {busy} hasAuthor={!!author.trim()} active={comment.id === activeComment} {save} onshow={() => showComment(comment.id, true)} />
      {/each}
      <div class="pad actions">
        <button class="link" onclick={() => select({ kind: 'course' })}>Pripomienka k celej trati</button>
        {#if courseComments.some(comment => comment.state === 'closed')}
          <label><input type="checkbox" bind:checked={showClosed}> Ukázať uzavreté</label>
        {/if}
      </div>

      {#if orphans.length}
        <h2>Na zrušených tratiach</h2>
        {#each orphans as comment (comment.id)}
          <CommentThread {comment} course={undefined} {role} {busy} hasAuthor={!!author.trim()} active={false} {save} />
        {/each}
      {/if}

      {#if role === 'controller'}
        {const approval = $derived(approvalState(log.approvals, course))}
        <div class="pad approval">
          {#if approval === 'approved'}
            <span class="ok">Trať {course.name} je schválená.</span>
            <button class="link" disabled={busy} onclick={() => save({ type: 'approval', course: course.id, fingerprint: null })}>Zrušiť schválenie</button>
          {:else}
            {#if approval === 'outdated'}<p class="fixed">Trať sa po schválení zmenila.</p>{/if}
            <button disabled={busy || !author.trim()} onclick={() => save({ type: 'approval', course: course.id, fingerprint: fingerprint(course) })}>Schváliť trať {course.name}</button>
          {/if}
        </div>
      {/if}
    </aside>
  </div>

  {#if addingVersion}
    <div class="overlay">
      <div class="dialog" role="dialog" aria-modal="true" aria-label="Nová verzia tratí">
        <h1>Nová verzia tratí</h1>
        <p class="muted">Pripomienky zostanú na svojich kontrolách. Použi ten istý súbor .ppen, v ktorom si trate upravil.</p>
        <VersionForm askNote previous={current} submitLabel="Nahrať verziu {contents.length + 1}" onsubmit={addVersion} bind:uploading />
        <p><button class="link" disabled={uploading} onclick={() => addingVersion = false}>Zavrieť</button></p>
      </div>
    </div>
  {/if}
{/if}

<style>
  .layout { height: 100%; display: grid; grid-template: auto minmax(0, 1fr) / 220px minmax(0, 1fr) 300px; }
  header { grid-column: 1 / 4; display: flex; gap: 12px; align-items: center; flex-wrap: wrap; padding: 7px 10px; background: #f7f7f7; border-bottom: 1px solid #c4c4c4; }
  .space { flex: 1; }
  .author input { width: 130px; margin-left: 4px; }
  aside { background: #fff; overflow: auto; }
  .left { border-right: 1px solid #c4c4c4; }
  .right { border-left: 1px solid #c4c4c4; }
  .course { width: 100%; display: grid; grid-template-columns: 1fr auto; gap: 0 6px; text-align: left; border: 0; border-bottom: 1px solid #eee; border-radius: 0; padding: 6px 10px; }
  .course.on { background: #d7e6f7; }
  .course small { font-size: 12px; white-space: nowrap; }
  .course > :nth-child(even) { text-align: right; }
  .course small:first-of-type { color: #555; }
  .pad { padding: 9px 10px; margin: 0; }
  .pad p { margin: 0 0 6px; }
  .manage { display: grid; gap: 8px; justify-items: start; border-top: 1px solid #e4e4e4; }
  .approval { border-top: 1px solid #d4d4d4; }
  .hint { margin-top: 6px !important; }
  textarea { margin-bottom: 6px; }
  .overlay { position: fixed; inset: 0; background: rgb(0 0 0 / 0.35); display: grid; place-items: center; padding: 16px; z-index: 5; }
  .dialog { background: #fff; padding: 20px; max-width: 520px; width: 100%; max-height: 100%; overflow: auto; border: 1px solid #888; }
  @media (max-width: 800px) {
    .layout { height: auto; min-height: 100%; grid-template: auto auto 60vh auto / minmax(0, 1fr); }
    header { grid-column: 1; }
    .left { display: flex; overflow-x: auto; border-right: 0; border-bottom: 1px solid #c4c4c4; }
    .left h2, .left .pad { display: none; }
    .course { width: auto; flex: none; min-width: 104px; border-right: 1px solid #eee; }
    .right { border-left: 0; border-top: 1px solid #c4c4c4; }
    .space { display: none; }
  }
</style>
