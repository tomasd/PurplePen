<script>
  import { createReview, makeLink, openReview } from './lib/api.js';
  import { keepFile } from './lib/drafts.js';
  import { addMyReview, getAuthor, getMyReviews, setAuthor } from './lib/storage.js';
  import { uploadVersion } from './lib/upload.js';
  import NewEventForm from './NewEventForm.svelte';
  import VersionForm from './VersionForm.svelte';

  let { badLink } = $props();
  const reviews = getMyReviews();
  let author = $state(getAuthor());
  let consent = $state(false);
  let uploading = $state(false);
  const isAllowed = $derived(consent && !!author.trim());
  let source = $state('map'); // a new event from a map, or 'ppen' for one that was made in Purple Pen

  async function create({ event, file, mapFile, note, onProgress }) {
    setAuthor(author.trim());
    const link = await createReview();
    const review = await openReview(link);
    try {
      const blob = await uploadVersion({ review, event, mapFile, note, author: author.trim(), onProgress });
      await review.addEntry({ type: 'link', token: link.controllerToken });
      await keepFile(link.id, file, blob);
    } catch (error) {
      await review.deleteReview().catch(() => {});
      throw error;
    }
    const url = makeLink(link.id, link.key, link.token);
    addMyReview({ id: link.id, title: event.title, at: new Date().toISOString(), url });
    location.href = url;
  }
</script>

<main class="center stack" style="--gap: var(--wa-space-m)">
  <header class="stack">
    <h1>Review tratí</h1>
    <p>Založ preteky z&nbsp;mapy alebo nahraj trate, pošli rozhodcovi odkaz a&nbsp;pripomienky rieš priamo na mape.</p>
  </header>
  {#if badLink}<wa-callout class="error" variant="danger" size="s" role="alert">Odkaz nie je celý. Skopíruj ho znova aj s&nbsp;časťou za znakom #.</wa-callout>{/if}

  {#if reviews.length > 0}
    <section class="box stack">
      <h2>Moje preteky</h2>
      {#each reviews as review (review.id)}
        <div class="cluster"><a href={review.url}>{review.title}</a><span class="text-quiet text-meta push-end">{new Date(review.at).toLocaleDateString('sk')}</span></div>
      {/each}
    </section>
  {/if}

  <section class="box stack" style="--gap: var(--wa-space-m)">
    <h2>Pridať preteky</h2>
    <wa-input label="Tvoje meno" maxlength="60" autocomplete="name" value={author} disabled={uploading} oninput={e => author = e.currentTarget.value}></wa-input>
    <wa-checkbox checked={consent} disabled={uploading} onchange={e => consent = e.currentTarget.checked}>Vydavateľ mapy súhlasí, aby som ju takto ukázal ľuďom, ktorým pošlem odkaz.</wa-checkbox>
    <!-- Hidden and not removed, so that nothing that was filled in is lost. -->
    <div class="stack" style="--gap: var(--wa-space-m)" hidden={!isAllowed}>
      <wa-radio-group orientation="horizontal" size="s" label="Z čoho" value={source} disabled={uploading} onchange={e => source = e.currentTarget.value}>
        <wa-radio appearance="button" value="map">Nové preteky z&nbsp;mapy</wa-radio>
        <wa-radio appearance="button" value="ppen">Mám súbor .ppen</wa-radio>
      </wa-radio-group>
      <div class="stack" style="--gap: var(--wa-space-m)" hidden={source !== 'map'}><NewEventForm submitLabel="Založiť preteky" onsubmit={create} bind:uploading /></div>
      <div class="stack" style="--gap: var(--wa-space-m)" hidden={source !== 'ppen'}><VersionForm submitLabel="Vytvoriť review" onsubmit={create} bind:uploading /></div>
    </div>
    {#if !isAllowed}<p class="text-quiet">Najprv vyplň meno a&nbsp;potvrď súhlas, potom vyberieš mapu alebo súbor .ppen.</p>{/if}
  </section>

  <p class="text-quiet">Trate aj obrázok mapy sa zašifrujú v&nbsp;tomto prehliadači. Súbor mapy ani .ppen sa nikam neposiela. Prečíta ich len ten, kto má odkaz.</p>
</main>
