<script>
  // "Import from Roblox": paste a Roblox game id, place id or games link and copy its game passes, developer products and
  // badges into this experience (icons included, approved as they come in). Importing again updates the same items.
  import { api, exp } from '../lib/api.js';
  import Button from '../ui/Button.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import Toggle from '../ui/Toggle.svelte';
  import Banner from '../ui/Banner.svelte';
  let { game, ondone } = $props();

  let open = $state(false);
  let link = $state(''), passes = $state(true), products = $state(true), badges = $state(true), icon = $state(true), thumbnails = $state(true);
  let busy = $state(false), error = $state(''), result = $state(null);

  async function run() {
    busy = true; error = ''; result = null;
    try {
      result = await api(exp(game.id, '/import-roblox'), { method: 'POST', body: { game: link.trim(), passes, products, badges, icon, thumbnails } });
      ondone?.();
    } catch (e) { error = e.message; }
    busy = false;
  }
</script>

<Button variant="Standard" icon="icon-regular-arrow-down-to-line" onclick={() => { open = true; result = null; error = ''; }}>Import from Roblox</Button>

<Dialog bind:open title="Import from Roblox">
  <p class="text-body-medium content-default margin-none">Paste a Roblox game id, place id or games link. Its game passes, developer products and badges are copied into this experience with their icons, and the icons are approved automatically. Importing the same game again updates what was copied.</p>
  <TextInput label="Roblox game id or link" bind:value={link} placeholder="920587237 or https://www.roblox.com/games/920587237" />
  <Toggle bind:checked={passes} label="Game passes" />
  <Toggle bind:checked={products} label="Developer products" />
  <Toggle bind:checked={badges} label="Badges" />
  <Toggle bind:checked={icon} label="Game icon" />
  <Toggle bind:checked={thumbnails} label="Thumbnails (replaces the gallery's pictures)" />
  {#if error}<Banner tone="Alert">{error}</Banner>{/if}
  {#if result}
    <Banner tone="Success">
      <div class="flex flex-col">
        <strong>{result.name}</strong>
        <span>Game passes: {result.passes.added} added, {result.passes.updated} updated (of {result.passes.found})</span>
        <span>Developer products: {result.products.added} added, {result.products.updated} updated (of {result.products.found})</span>
        <span>Badges: {result.badges.added} added, {result.badges.updated} updated (of {result.badges.found})</span>
        <span>{result.iconsCopied} item icons copied{result.gameIcon ? ', game icon set' : ''}{result.thumbnails ? `, ${result.thumbnails} thumbnails added` : ''}</span>
        {#if result.skippedOverLimit}<span>{result.skippedOverLimit} more were skipped: each list holds up to 100.</span>{/if}
      </div>
    </Banner>
  {/if}
  {#snippet actions()}
    <Button variant="Standard" onclick={() => open = false}>Close</Button>
    <Button disabled={!link.trim() || !(passes || products || badges || icon || thumbnails)} loading={busy} onclick={run}>{result ? 'Import again' : 'Import'}</Button>
  {/snippet}
</Dialog>
