<script>
  import { createReview, makeLink, openReview } from './lib/api.js';
  import { addMyReview, getAuthor, getMyReviews, setAuthor } from './lib/storage.js';
  import { uploadVersion } from './lib/upload.js';
  import VersionForm from './VersionForm.svelte';

  let { badLink } = $props();
  const reviews = getMyReviews();
  let author = $state(getAuthor());
  let consent = $state(false);
  let uploading = $state(false);

  async function create({ event, mapFile, note, onProgress }) {
    setAuthor(author.trim());
    const link = await createReview();
    const review = await openReview(link);
    try {
      await uploadVersion({ review, event, mapFile, note, author: author.trim(), onProgress });
      await review.addEntry({ type: 'link', token: link.controllerToken });
    } catch (error) {
      await review.deleteReview().catch(() => {});
      throw error;
    }
    const url = makeLink(link.id, link.key, link.token);
    addMyReview({ id: link.id, title: event.title, at: new Date().toISOString(), url });
    location.href = url;
  }
</script>

<main class="page">
  <h1>Review tratí</h1>
  <p>Nahraj trate, pošli rozhodcovi odkaz a pripomienky rieš priamo na mape.</p>
  {#if badLink}<p class="error" role="alert">Odkaz nie je celý. Skopíruj ho znova aj s časťou za znakom #.</p>{/if}

  {#if reviews.length > 0}
    <div class="box">
      <b>Moje preteky</b>
      {#each reviews as review (review.id)}
        <div class="row"><a href={review.url}>{review.title}</a><span class="muted">{new Date(review.at).toLocaleDateString('sk')}</span></div>
      {/each}
    </div>
  {/if}

  <div class="box">
    <label class="name"><b>Tvoje meno</b><br><input type="text" maxlength="60" bind:value={author} disabled={uploading} autocomplete="name"></label>
    <label class="consent">
      <input type="checkbox" bind:checked={consent} disabled={uploading}>
      <span>Vydavateľ mapy súhlasí, aby som ju takto ukázal ľuďom, ktorým pošlem odkaz.</span>
    </label>
    {#if consent && author.trim()}
      <VersionForm submitLabel="Vytvoriť review" onsubmit={create} bind:uploading />
    {:else}
      <p class="muted">Najprv vyplň meno a potvrď súhlas, potom vyberieš súbory.</p>
    {/if}
  </div>

  <p class="muted foot">Trate aj obrázok mapy sa zašifrujú v tomto prehliadači. Súbor mapy ani .ppen sa nikam neposiela. Prečíta ich len ten, kto má odkaz.</p>
</main>

<style>
  .row { display: flex; justify-content: space-between; padding: 6px 0 0; }
  .name, .consent { display: block; margin-bottom: 14px; }
  .name input { margin-top: 5px; }
  .consent { display: flex; gap: 8px; }
  .foot { margin-top: 16px; }
  a { color: #0b5cad; }
</style>
