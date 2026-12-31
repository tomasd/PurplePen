<script>
  import { onMount, tick } from 'svelte';
  import CommentThread from './CommentThread.svelte';
  import PlanTable from './PlanTable.svelte';
  import ControlDescription from './ControlDescription.svelte';
  import EditPanel from './EditPanel.svelte';
  import EditToolbar from './EditToolbar.svelte';
  import MapView from './MapView.svelte';
  import VersionForm from './VersionForm.svelte';
  import { makeLink, openReview } from './lib/api.js';
  import { anchorLabel, compareCourses, controlLabel, fingerprint, locate, sharedWith } from './lib/courses.js';
  import { getDraft, getVersionFile, keepFile, putVersionFile, removeDraft, removeFiles } from './lib/drafts.js';
  import { Editor } from './lib/editor.svelte.js';
  import { formatKm, formatMeters } from './lib/format.js';
  import { approvalState, buildReview, waitsFor } from './lib/review.js';
  import { getAuthor, removeMyReview, setAuthor } from './lib/storage.js';
  import { findTool, getHandles, makeChange, makeMove, SELECT, SPECIAL_NAMES, TOOLS, toolsFor } from './lib/tools.js';
  import { uploadVersion } from './lib/upload.js';
  import { reorder } from './lib/reorder.js';

  let { link } = $props();
  const REFRESH = 10000;

  let review;
  let role = $state('');
  let deletion = $state(null); // when the server deletes the review, if nobody changes it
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
  let oldVersion = $state(null); // the number of an older version that is shown instead of the last one
  let addingVersion = $state(false);
  let uploading = $state(false);
  let copied = $state(false);
  let busy = $state(false);
  let mapView = $state();

  // While courses are being changed, everything below shows them instead of the last version.
  let editor = $state.raw(null);
  let tool = $state.raw(null);
  let openingEditor = $state(false);
  let askingFile = $state(false); // for the .ppen file, when this browser doesn't have it
  let sending = $state(false);
  let releaseLock;
  let editedVersion; // number of the version that is being changed

  const isSetter = $derived(role === 'setter');
  const log = $derived(buildReview(entries));
  const withHash = (content, map) => ({ ...content, map, courses: content.courses.map(item => ({ ...item, mapHash: map.hash })) });
  // The number of the version that is shown. Older ones can only be looked at.
  const shown = $derived(editor ? contents.length + 1 : oldVersion ?? contents.length);
  const isOld = $derived(shown < contents.length);
  const current = $derived(editor ? withHash(editor.event, contents.at(-1).map) : contents[shown - 1]);
  const previous = $derived(contents[shown - 2]);
  const courses = $derived(current?.courses ?? []);
  const course = $derived(courses.find(item => item.id === courseId) ?? courses[0]);
  const changesOf = item => previous && item.kind !== 'All' ? compareCourses(previous.courses.find(old => old.id === item.id), item, current.mapScale) : null;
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
    if (anchor.kind === 'special') {
      const special = current.specials?.find(item => item.id === anchor.special);
      return special && { title: SPECIAL_NAMES[special.kind] ?? 'Značka', special, shared: [] };
    }
    return { title: `Celá trať ${course.name}`, detail: '', shared: [] };
  });
  const selectedLeg = $derived(editor && anchor?.kind === 'leg' ? course?.legs.find(item => item.from === anchor.from && item.to === anchor.to) : undefined);
  const selectedControl = $derived(editor && anchor?.kind === 'control'
    ? course?.controls.find(item => item.id === anchor.control && item.courseControl === anchor.courseControl) ?? selection?.control : undefined);
  // A course that is only in the draft has no comments and no plan, because the controller would see them.
  const isSent = id => contents.at(-1).courses.some(item => item.id === id);
  const editing = $derived(editor && {
    tool,
    others: tool?.kind && course.id ? courses[0].controls.filter(item => item.kind === tool.kind && !course.controls.some(control => control.id === item.id)) : [],
    handles: getHandles(selectedLeg, selection?.special),
    onmove: (what, dx, dy) => {
      const control = course.controls.find(item => item.id === what.control);
      if (what.control && !control) return; // It was deleted while being dragged.
      const change = makeMove(what, dx, dy, { course, leg: selectedLeg, special: selection?.special });
      if (control) select({ kind: 'control', control: control.id, courseControl: control.courseControl });
      return edit(change);
    },
    onplace: place,
  });

  const openCount = item => log.comments.filter(comment => comment.anchor.course === item.id && comment.state !== 'closed').length;

  // What has to be done about a course, in one word.
  function status(item) {
    if (item.kind === 'All') return { text: '' };
    const approval = isOld ? null : approvalState(log.approvals, item);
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
        return withHash(content, content.map);
      }));
      role = result.role;
      deletion = result.deletion;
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

  // "from" and "to" are indexes without all controls, which are always the first.
  const moveCourse = (from, to) => edit({ op: 'sortCourse', course: courses.filter(item => item.id)[from].id, offset: to - from });

  function changeCourse({ id, name }, action) {
    if (action === 'copy') return edit({ op: 'duplicateCourse', course: id, name: `${name} kópia` });
    if (action === 'delete') return edit({ op: 'deleteCourse', course: id });
    return edit({ op: 'sortCourse', course: id, offset: action === 'up' ? -1 : 1 });
  }

  function chooseCourse(id) {
    courseId = id;
    anchor = null;
    activeComment = null;
    if (tool?.op || tool?.onCourse) tool = null;
  }

  // The draft stays in the browser, so changing of courses can continue later.
  async function showVersion(number) {
    if (editor && number <= contents.length) await leaveEditing();
    if (editor) return;
    oldVersion = number < contents.length ? number : null;
    chooseCourse(courses.some(item => item.id === courseId) ? courseId : courses[0]?.id ?? null);
  }

  // Older versions stay as they are. The restored one is added as a new version with the same content.
  async function restoreVersion(number) {
    if (!confirm(`Verzia ${number} sa pridá znova ako verzia ${contents.length + 1} a\u00a0uvidí ju aj rozhodca. Ostatné verzie zostanú v\u00a0zozname. Pokračovať?`)) return;
    if (await save({ type: 'version', blob: log.versions[number - 1].blob, note: `Obnovená verzia ${number}` })) oldVersion = null;
  }

  async function discardDraft() {
    if (!confirm(`Zahodiť všetky neodoslané úpravy a\u00a0vrátiť sa k\u00a0verzii ${contents.length}? Nedá sa to vrátiť.`)) return;
    sending = true; // so that no other change is made
    try {
      await editor.finishSaving();
      await removeDraft(link.id);
      stopEditing();
    } catch (error) {
      actionError = `Úpravy sa nezahodili. ${error.message}`;
    }
    sending = false;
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
    if (!confirm('Zmazať trate, mapu aj všetky pripomienky zo servera a\u00a0úpravy z\u00a0tohto prehliadača? Nedá sa to vrátiť.')) return;
    try {
      await review.deleteReview();
      removeMyReview(link.id);
      await removeFiles(link.id).catch(() => {});
      location.hash = '';
    } catch (error) {
      actionError = error.message;
    }
  }

  async function addVersion({ event, file, mapFile, note, onProgress }) {
    const draft = await getDraft(link.id).catch(() => null);
    if (draft && !draft.changed) await putVersionFile(link.id, draft);
    if (draft?.changed && !confirm('Máš tu neodoslané úpravy tratí a\u00a0tento súbor ich nahradí. Pokračovať?')) return;
    if (!await lockDraft()) throw new Error('Trate práve upravuješ na inej karte.');
    try {
      const blob = await uploadVersion({ review, event, mapFile, previous: contents.at(-1), note, author: author.trim(), onProgress });
      await keepFile(link.id, file, blob);
    } finally {
      unlockDraft();
    }
    await reload();
    addingVersion = false;
  }

  // Only one tab changes the courses, because the tabs would overwrite the draft of each other. Resolves to false when another one does.
  const lockDraft = () => new Promise(resolve => {
    if (!navigator.locks) return resolve(true);
    navigator.locks.request(`draft ${link.id}`, { ifAvailable: true }, lock => {
      resolve(!!lock);
      return lock && new Promise(release => { releaseLock = release; });
    });
  });

  function unlockDraft() {
    releaseLock?.();
    releaseLock = undefined;
  }

  // Opens the draft from this browser. One without changes is used only for the version that it belongs to.
  async function startEditing() {
    actionError = '';
    openingEditor = true;
    try {
      const draft = await getDraft(link.id);
      // The first change will replace it.
      if (draft && !draft.changed) await putVersionFile(link.id, draft);
      const { blob } = log.versions.at(-1);
      const isKept = draft && (draft.base === blob || (draft.changed && confirm('Medzitým pribudla novšia verzia. Pokračovať v\u00a0tvojich neodoslaných úpravách? Ak nie, otvorí sa posledná verzia a\u00a0prvá zmena v\u00a0nej ich nahradí.')));
      const opened = isKept ? draft : await getVersionFile(link.id, blob);
      if (opened) await openDraft(opened);
      else askingFile = true;
    } catch (error) {
      actionError = `Úpravy sa nepodarilo otvoriť. ${error.message}`;
    }
    openingEditor = false;
  }

  function checkMap({ mapFile, mapScale }) {
    if (mapFile.toLowerCase() !== contents.at(-1).mapFile.toLowerCase() || mapScale !== contents.at(-1).mapScale)
      throw new Error('Súbor .ppen je na inej mape. Nahraj ho ako novú verziu aj s\u00a0mapou.');
  }

  async function openDraft(draft) {
    if (!await lockDraft()) {
      actionError = 'Trate už upravuješ na inej karte.';
      return;
    }
    try {
      const opened = await Editor.open(link.id, draft);
      checkMap(opened.event);
      editedVersion = contents.length;
      anchor = null;
      activeComment = null;
      view = 'map';
      oldVersion = null;
      editor = opened;
    } catch (error) {
      stopEditing();
      throw error;
    }
  }

  async function chooseDraft(file) {
    if (!file) return;
    askingFile = false;
    openingEditor = true;
    actionError = '';
    try {
      const draft = { name: file.name, data: new Uint8Array(await file.arrayBuffer()), base: log.versions.at(-1).blob, changed: false };
      await openDraft(draft);
      // Another file could have been chosen, so it is kept only when it has the same courses as the version.
      if (editor && !courses.some(changesOf)) await putVersionFile(link.id, draft).catch(() => {});
    } catch (error) {
      actionError = `Úpravy sa nepodarilo otvoriť. ${error.message}`;
    }
    openingEditor = false;
  }

  function stopEditing() {
    editor = null;
    tool = null;
    anchor = null;
    unlockDraft();
    if (!contents.at(-1).courses.some(item => item.id === courseId)) courseId = null;
  }

  async function leaveEditing() {
    if (await editor.finishSaving() || confirm('Posledné úpravy sa do prehliadača neuložili a\u00a0stratia sa. Naozaj skončiť?')) stopEditing();
  }

  // Makes a change and selects what it has added. Returns null if it wasn't possible.
  async function edit(change) {
    if (!change || sending) return null;
    const added = await editor.edit(change);
    if (added?.course) chooseCourse(added.course);
    if (added?.special) anchor = { kind: 'special', special: added.special };
    // After a change of the order, the list stays open for the next one.
    else if (added?.control && change.op !== 'moveInCourse') anchor = { kind: 'control', control: added.control, courseControl: added.courseControl };
    return added;
  }

  async function place(points, existing) {
    const { special } = selection ?? {};
    if (tool.op && !selectedControl && !selectedLeg && !special) return tool = null; // undo has removed what it was for
    const change = makeChange(tool, points, { course: course.id, control: selectedControl, courseControl: anchor?.courseControl, leg: selectedLeg, special }, existing);
    // More controls are usually added one after another.
    if (tool.kind !== 'Normal') tool = null;
    await edit(change);
  }

  function addCourse(kind) {
    const names = courses.map(item => item.name);
    let number = courses.length;
    while (names.includes(`Trať ${number}`)) number++;
    return edit({ op: 'addCourse', kind, name: `Trať ${number}` });
  }

  function editByKey(event) {
    if (!editor || view !== 'map' || event.target.closest?.('input:not([type=checkbox]), textarea, select, wa-input, wa-textarea, wa-dropdown[open]')) return;
    const key = event.key.toLowerCase();
    const chosen = findTool(event, [SELECT, ...TOOLS.filter(item => course.id || !item.onCourse), ...toolsFor(selectedControl, selectedLeg, selection?.special)]);
    if ((event.ctrlKey || event.metaKey) && (key === 'z' || key === 'y')) {
      event.preventDefault();
      edit(key === 'y' || event.shiftKey ? 'redo' : 'undo');
    } else if (chosen) {
      event.preventDefault();
      tool = chosen === SELECT ? null : chosen;
    } else if (key.startsWith('arrow') && selectedControl && event.target.closest('.map')) {
      event.preventDefault();
      const step = event.shiftKey ? 2 : 0.2; // millimeters
      const [x, y] = { arrowleft: [-step, 0], arrowright: [step, 0], arrowup: [0, step], arrowdown: [0, -step] }[key];
      edit(makeMove({ control: selectedControl.id }, x, y, { course }));
    } else if (key === 'escape') {
      if (tool) tool = null;
      else anchor = null;
    } else if (key === 'delete' || (key === 'backspace' && !tool)) {
      if (selection?.special) edit({ op: 'deleteSpecial', special: selection.special.id });
      else if (selectedControl) edit(course.id ? { op: 'removeFromCourse', course: course.id, courseControl: selectedControl.courseControl } : { op: 'deleteControl', control: selectedControl.id });
    }
  }

  async function downloadFile() {
    const url = URL.createObjectURL(new Blob([await editor.getFile()], { type: 'application/xml' }));
    Object.assign(document.createElement('a'), { href: url, download: editor.name }).click();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
  }

  // The map is the same, so only the courses are sent.
  async function sendVersion() {
    sending = true;
    actionError = '';
    try {
      await reload();
      checkMap(editor.event);
      if (contents.length !== editedVersion && !confirm(`Medzitým pribudla verzia ${contents.length}. Tvoje úpravy z\u00a0nej nič neobsahujú. Poslať ich aj tak?`)) {
        sending = false;
        return;
      }
      const blob = await uploadVersion({ review, event: await editor.getVersion(), previous: contents.at(-1), note: '', author: author.trim(), onProgress: () => {} });
      await editor.markSent(blob);
      await reload();
      stopEditing();
    } catch (error) {
      actionError = `Verzia sa neodoslala. ${error.message}`;
    }
    sending = false;
  }
</script>

<svelte:window onkeydown={editByKey} onbeforeunload={event => { if (editor?.saving || editor?.saveError) event.preventDefault(); }} />
<svelte:head><title>{current ? `${current.title}, review` : 'Review tratí'}</title></svelte:head>

{#if !current}
  <main class="center">
    {#if loadError}<wa-callout class="error" variant="danger" size="s" role="alert">{loadError}</wa-callout>{:else}<p role="status">Načítavam trate</p>{/if}
  </main>
{:else}
  <div class="app">
    <header class="toolbar cluster">
      <b class="text-title">{current.title}</b>
      <span class="text-quiet text-meta">{isSetter ? 'Staviteľ' : 'Rozhodca'}, {editor ? 'neodoslané úpravy' : `verzia ${shown}${isOld ? ` z\u00a0${contents.length}` : ''}`}</span>
      <nav class="tabs" aria-label="Zobrazenie">
        <button aria-current={view === 'map' ? 'page' : null} onclick={() => view = 'map'}>Mapa</button>
        <button aria-current={view === 'plan' ? 'page' : null} onclick={() => { if (isOld) showVersion(contents.length); view = 'plan'; }}>Plán</button>
      </nav>
      {#if loadError}<span class="error" data-tone="attention" role="alert">{loadError}</span>
      {:else}<span data-tone={mine ? 'attention' : 'done'}>{mine ? `Čaká na teba: ${mine}` : 'Nič na teba nečaká'}</span>{/if}
      <div class="cluster push-end"><span aria-hidden="true">Meno</span><wa-input class="author label-hidden" size="s" maxlength="60" label="Meno" value={author} oninput={e => author = e.currentTarget.value}></wa-input></div>
      {#if editor}
        <span class="text-quiet text-meta save-status" role="status">{editor.saveError ? 'Neuložené' : editor.saving ? 'Ukladá sa' : 'Uložené v\u00a0tomto prehliadači'}</span>
        <div class="tool-group">
          <button aria-label="Späť" title="Späť (Ctrl+Z)" disabled={!editor.event.editing.undo || sending} onclick={() => edit('undo')}>↶</button>
          <button aria-label="Znova" title="Znova (Ctrl+Shift+Z)" disabled={!editor.event.editing.redo || sending} onclick={() => edit('redo')}>↷</button>
        </div>
        <wa-button appearance="outlined" size="s" onclick={downloadFile}>Stiahnuť .ppen</wa-button>
        <wa-button appearance="outlined" size="s" disabled={sending} onclick={leaveEditing}>Skončiť úpravy</wa-button>
        <wa-button variant="brand" size="s" disabled={!editor.changed || !author.trim() || sending} onclick={sendVersion}>{sending ? 'Posiela sa' : `Poslať ako verziu ${contents.length + 1}`}</wa-button>
      {:else if isOld}
        <wa-button class="narrow-only" variant="brand" size="s" onclick={() => showVersion(contents.length)}>Späť na poslednú verziu</wa-button>
      {:else if isSetter}
        <wa-button appearance="outlined" size="s" disabled={openingEditor} onclick={startEditing}>{openingEditor ? 'Otvára sa Purple Pen' : 'Upraviť trate'}</wa-button>
        <wa-button class="narrow-only" appearance="outlined" size="s" onclick={() => addingVersion = true}>Nahrať novú verziu</wa-button>
        <wa-button variant="brand" size="s" disabled={!log.controllerToken} onclick={copyLink}>{copied ? 'Odkaz je skopírovaný' : 'Kopírovať odkaz pre rozhodcu'}</wa-button>
      {/if}
    </header>
    {#each [editor?.error, editor?.saveError] as message, index (index)}
      {#if message}<wa-callout class="error" variant="danger" size="s" role="alert">{message}</wa-callout>{/if}
    {/each}
    {#if deletion && deletion < Date.now() + 30 * 24 * 60 * 60 * 1000}
      <wa-callout variant="warning" size="s" role="status">Tieto preteky sa rok nezmenili a&nbsp;{new Date(deletion).toLocaleDateString('sk')} sa zo servera zmažú.
        <button class="text-button" disabled={busy} onclick={() => save({ type: 'keep' })}>Ponechať ďalší rok</button></wa-callout>
    {/if}
    {#if actionError}<wa-callout class="error" variant="danger" size="s" role="alert">{actionError}</wa-callout>{/if}

    <main class="fill-last" hidden={view !== 'plan'}>
      {#if view === 'plan'}<PlanTable courses={courses.filter(item => isSent(item.id))} plan={log.plan} {isSetter} status={planStatus} {save} onshow={showOnMap} />{/if}
    </main>

    {#if editor && view === 'map'}<EditToolbar bind:tool hasCourse={!!course.id} onfinish={() => mapView.finishPlacing()} />{/if}
    <main class="workspace" hidden={view !== 'map'}>
      <aside class="rail">
        <h2 class="wide-only">Trate</h2>
        <div class="course-list" {@attach editor && reorder(moveCourse)}>
          {#each courses as item (item.id)}
            {const { text: statusText, tone } = $derived(status(item))}
            <div class="course-row" data-sort={editor && item.id ? '' : null}>
              <button aria-current={item.id === course.id} title={editor && item.id ? 'Potiahni na iné miesto (alebo Alt+↑ a Alt+↓)' : null} onclick={() => chooseCourse(item.id)}>
                <b>{item.kind === 'All' ? 'Všetky kontroly' : item.name}</b><span data-tone="attention">{openCount(item) || ''}</span>
                {#if item.kind === 'All'}<small class="text-quiet">{item.controls.length}</small>
                {:else}<small class="text-quiet">{formatKm(item.length)}&nbsp;km{item.climb ? `, ${formatMeters(item.climb)}` : ''}</small>{/if}
                <small data-tone={tone}>{statusText}</small>
              </button>
              {#if editor && item.id}
                <wa-dropdown size="s" onwa-select={event => changeCourse(item, event.detail.item.value)}>
                  <button slot="trigger" class="course-row__menu" aria-label="Zmeniť trať {item.name}">⋯</button>
                  <wa-dropdown-item value="up">Vyššie</wa-dropdown-item>
                  <wa-dropdown-item value="down">Nižšie</wa-dropdown-item>
                  <wa-dropdown-item value="copy">Kopírovať trať</wa-dropdown-item>
                  <wa-dropdown-item value="delete" variant="danger">Zmazať trať</wa-dropdown-item>
                </wa-dropdown>
              {/if}
            </div>
          {/each}
        </div>
        {#if editor}
          <section class="cluster">
            <button class="text-button" onclick={() => addCourse('Normal')}>Pridať trať</button>
            <button class="text-button" onclick={() => addCourse('Score')}>Pridať scorelauf</button>
          </section>
        {/if}
        {#if removedCourses.length}<section class="wide-only text-quiet">Zrušené trate: {removedCourses.map(item => item.name).join(', ')}</section>{/if}

        <h2 class="wide-only">Verzie</h2>
        <div class="course-list wide-only">
          {#if editor}
            <button aria-current="true"><b>Tvoje úpravy</b><small class="text-quiet">neodoslané</small></button>
            {#if editor.changed}<div class="version-actions"><wa-button appearance="outlined" size="s" disabled={sending} onclick={discardDraft}>Zahodiť neodoslané úpravy</wa-button></div>{/if}
          {:else if isSetter}
            <div class="version-actions"><wa-button appearance="outlined" size="s" onclick={() => addingVersion = true}>Nahrať novú verziu</wa-button></div>
          {/if}
          {#each log.versions.slice(0, contents.length).toReversed() as version (version.number)}
            <button aria-current={version.number === shown} disabled={sending || openingEditor} onclick={() => showVersion(version.number)}>
              <b>Verzia {version.number}</b><small class="text-quiet numeric">{new Date(version.at).toLocaleString('sk', { dateStyle: 'short', timeStyle: 'short' })}</small>
              {#if version.note}<small class="text-quiet version-note">{version.note}</small>{/if}
            </button>
            {#if isOld && version.number === shown}
              <div class="version-actions" data-selected="true">
                {#if isSetter}<wa-button variant="brand" size="s" disabled={busy || !author.trim()} onclick={() => restoreVersion(shown)}>Nastaviť ako poslednú</wa-button>{/if}
                <wa-button appearance="outlined" size="s" onclick={() => showVersion(contents.length)}>Späť na poslednú verziu</wa-button>
              </div>
            {/if}
          {/each}
        </div>
        {#if isSetter}
          <section class="wide-only stack">
            <button class="text-button" onclick={replaceLink}>Zrušiť odkaz rozhodcu a&nbsp;vytvoriť nový</button>
            <button class="text-button" onclick={removeReview}>Zmazať zo servera</button>
          </section>
        {/if}
      </aside>

      {#key current.map.id}
        <MapView bind:this={mapView} map={current.map} {course} drawings={current.drawings} changes={showChanges ? changes : null} {pins} selected={anchor} {editing} {loadTile} onselect={select} onpin={id => showComment(id, false)} />
      {/key}

      <aside class="rail">
        {#if editor && (!selection || anchor.kind !== 'course')}
          <h2>{selection?.title ?? (course.id ? course.name : 'Všetky kontroly')}</h2>
          <EditPanel event={current} {course} {courses} allSymbols={editor.allSymbols} control={selectedControl} leg={selectedLeg} special={selection?.special}
            shared={selection?.shared.filter(name => name) ?? []} bind:tool {edit} onselect={select} />
        {:else if selection}
          <h2>{selection.title}</h2>
          <section class="stack">
            {#if selection.control?.symbols}<ControlDescription control={selection.control} symbols={current.symbols} />{/if}
            {#if selection.detail}<p>{selection.detail}</p>{/if}
            {#if selection.shared.length}<p class="text-quiet text-meta">Rovnako aj: {selection.shared.join(', ')}</p>{/if}
            {#if isOld}<p class="text-quiet">Pripomienky sa píšu k&nbsp;poslednej verzii.</p>
            {:else}
              <wa-textarea class="label-hidden" label="Nová pripomienka" placeholder="Pripomienka" rows="3" maxlength="4000" {@attach focus} value={text} oninput={e => text = e.currentTarget.value}></wa-textarea>
              <div class="cluster">
                <wa-button variant="brand" size="s" disabled={!text.trim() || !author.trim() || busy} onclick={addComment}>Pridať pripomienku</wa-button>
                <wa-button appearance="outlined" size="s" onclick={() => anchor = null}>Zrušiť</wa-button>
              </div>
              {#if !author.trim()}<p data-tone="attention">Najprv vyplň hore svoje meno.</p>{/if}
            {/if}
          </section>
        {/if}

        {#if changes}
          <h2>Zmeny od verzie {shown - 1}</h2>
          <section class="changes stack">
            {#if changes.newMap}<p>Zmenila sa mapa.</p>{/if}
            {#if changes.isNew}<p>Nová trať.</p>{/if}
            {#each changes.moved as { control, meters } (control.id)}<p>{controlLabel(control)} posunutá o&nbsp;{formatMeters(meters)}</p>{/each}
            {#each changes.added as control (control.id)}<p>{controlLabel(control)} pridaná</p>{/each}
            {#each changes.removed as control (control.id)}<p>{controlLabel(control)} odstránená</p>{/each}
            {#if changes.newObjects}<p>Zmenené zakázané oblasti, priechody alebo iné značky</p>{/if}
            {#if changes.reordered}<p>Zmenené poradie kontrol</p>{/if}
            {#if !changes.isNew && !changes.moved.length && !changes.added.length && !changes.removed.length && !changes.reordered && !changes.newObjects && !changes.newMap}<p>Zmenený kód, popis, prevýšenie alebo kreslenie úsekov.</p>{/if}
            {#if !changes.isNew}<wa-checkbox size="s" checked={showChanges} onchange={e => showChanges = e.currentTarget.checked}>Čiarkovane ukázať miesta z&nbsp;verzie {shown - 1}</wa-checkbox>{/if}
          </section>
        {/if}

        {#if isOld ? courseComments.length : isSent(course.id)}
          <h2>Pripomienky na {course.name} ({courseComments.length})</h2>
          {#if !visibleComments.length}<section class="text-quiet">{courseComments.length ? 'Všetky sú uzavreté.' : 'Klikni na kontrolu alebo úsek na mape a\u00a0napíš, čo treba zmeniť.'}</section>{/if}
          {#each visibleComments as comment (comment.id)}
            <CommentThread {comment} {course} {role} {busy} hasAuthor={!!author.trim()} active={comment.id === activeComment} {save} onshow={() => showComment(comment.id, true)} />
          {/each}
          <section class="cluster">
            {#if !isOld}<button class="text-button" onclick={() => select({ kind: 'course' })}>Pripomienka k&nbsp;celej trati</button>{/if}
            {#if courseComments.some(comment => comment.state === 'closed')}
              <wa-checkbox size="s" checked={showClosed} onchange={e => showClosed = e.currentTarget.checked}>Ukázať uzavreté</wa-checkbox>
            {/if}
          </section>
        {/if}

        {#if !isOld && orphans.length}
          <h2>Na zrušených tratiach</h2>
          {#each orphans as comment (comment.id)}
            <CommentThread {comment} course={undefined} {role} {busy} hasAuthor={!!author.trim()} active={false} {save} />
          {/each}
        {/if}

        {#if role === 'controller' && !isOld}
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

  <wa-dialog label="Upraviť trate" open={askingFile} onwa-hide={() => askingFile = false}>
    {#if askingFile}
      <div class="stack" style="--gap: var(--wa-space-m)">
        <p class="text-quiet">Review má len to, čo treba na zobrazenie tratí. Na úpravy treba celý súbor .ppen a&nbsp;ten v&nbsp;tomto prehliadači ešte nie je. Vyber ten, z&nbsp;ktorého je posledná verzia. Od prvej zmeny si ho prehliadač pamätá, na server sa neposiela.</p>
        <label class="file-field">
          <span class="text-strong">Súbor Purple Pen (.ppen)</span>
          <input type="file" accept=".ppen" onchange={event => chooseDraft(event.currentTarget.files[0])}>
        </label>
      </div>
    {/if}
  </wa-dialog>

  <wa-dialog label="Nová verzia tratí" open={addingVersion}
    onwa-hide={event => { if (uploading) event.preventDefault(); else addingVersion = false; }}>
    {#if addingVersion}
      <div class="stack" style="--gap: var(--wa-space-m)">
        <p class="text-quiet">Pripomienky zostanú na svojich kontrolách. Použi ten istý súbor .ppen, v&nbsp;ktorom si trate upravil.</p>
        <VersionForm askNote previous={contents.at(-1)} submitLabel="Nahrať verziu {contents.length + 1}" onsubmit={addVersion} bind:uploading />
      </div>
    {/if}
  </wa-dialog>
{/if}
