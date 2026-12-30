<script>
  import { parseLink } from './lib/api.js';
  import ReviewPage from './ReviewPage.svelte';
  import StartPage from './StartPage.svelte';

  let hash = $state(location.hash);
  const link = $derived(parseLink(hash));
</script>

<svelte:window onhashchange={() => hash = location.hash} />

{#if link}
  {#key hash}
    <ReviewPage {link} />
  {/key}
{:else}
  <StartPage badLink={hash.length > 2} />
{/if}
