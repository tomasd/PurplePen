<script>
  import { createReview, isSignedIn, LOGIN, makeLink, openReview } from './lib/api.js';
  import { keepFile } from './lib/drafts.js';
  import { addMyReview, getAuthor, getMyReviews, setAuthor } from './lib/storage.js';
  import { uploadVersion } from './lib/upload.js';
  import VersionForm from './VersionForm.svelte';

  let { badLink } = $props();
  const reviews = getMyReviews();
  let author = $state(getAuthor());
  let consent = $state(false);
  let uploading = $state(false);
  const signedIn = isSignedIn();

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
    <p>Nahraj trate, pošli rozhodcovi odkaz a&nbsp;pripomienky rieš priamo na mape.</p>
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
    <h2>Nové review</h2>
    {#await signedIn}
      <p role="status">Zisťujem prihlásenie</p>
    {:then ok}
      {#if ok}
        <wa-input label="Tvoje meno" maxlength="60" autocomplete="name" value={author} disabled={uploading} oninput={e => author = e.currentTarget.value}></wa-input>
        <wa-checkbox checked={consent} disabled={uploading} onchange={e => consent = e.currentTarget.checked}>Vydavateľ mapy súhlasí, aby som ju takto ukázal ľuďom, ktorým pošlem odkaz.</wa-checkbox>
        {#if consent && author.trim()}
          <VersionForm submitLabel="Vytvoriť review" onsubmit={create} bind:uploading />
        {:else}
          <p class="text-quiet">Najprv vyplň meno a&nbsp;potvrď súhlas, potom vyberieš súbory.</p>
        {/if}
      {:else}
        <p>Nové review môže založiť len prihlásený staviteľ. Prihlásiš sa cez Google alebo kódom, ktorý ti príde na e-mail.</p>
        <div><wa-button variant="brand" href={LOGIN}>Prihlásiť sa</wa-button></div>
        <p class="text-quiet">Rozhodca sa neprihlasuje, stačí mu odkaz od staviteľa. Prihlásenie zabezpečuje Cloudflare, ktorý na to spracúva tvoj e-mail.</p>
      {/if}
    {:catch error}
      <wa-callout class="error" variant="danger" size="s" role="alert">Nepodarilo sa zistiť prihlásenie. {error.message}</wa-callout>
    {/await}
  </section>

  <p class="text-quiet">Trate aj obrázok mapy sa zašifrujú v&nbsp;tomto prehliadači. Súbor mapy ani .ppen sa nikam neposiela. Prečíta ich len ten, kto má odkaz. Rok po poslednej zmene sa preteky zo servera zmažú.</p>
</main>
