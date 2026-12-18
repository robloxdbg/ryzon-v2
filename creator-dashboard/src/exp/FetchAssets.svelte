<script>
  // "Fetch game assets": downloads every Roblox asset a place uses (meshes, textures, sounds, animations, clothing) into
  // Ryzon's cache now, so players don't meet missing assets. Paste a Roblox game id or link to fetch that game's place and
  // its assets (optionally publishing that place here); leave it empty to fetch the assets of this experience's published place.
  import { api, exp, fmt } from '../lib/api.js';
  import Button from '../ui/Button.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import Toggle from '../ui/Toggle.svelte';
  import Banner from '../ui/Banner.svelte';
  let { game, variant = 'Standard' } = $props();
  let open = $state(false), busy = $state(false), result = $state(null), error = $state('');
  let link = $state(''), publish = $state(false);
  async function run() {
    busy = true; error = ''; result = null;
    try { result = await api(exp(game.id, '/fetch-assets'), { method: 'POST', body: { game: link.trim(), publish: !!link.trim() && publish } }); }
    catch (e) { error = e.message; }
    busy = false;
  }
  const summary = r => r.total === 0
    ? 'The place does not use any Roblox assets.'
    : `${fmt.number(r.total)} assets used: ${fmt.number(r.alreadyCached)} already on Ryzon, ${fmt.number(r.fetching)} being fetched now.`;
</script>

<Button {variant} icon="icon-regular-arrow-down-to-line" onclick={() => { open = true; result = null; error = ''; }}>Fetch game assets</Button>

<Dialog bind:open title="Fetch game assets">
  <p class="text-body-medium content-default margin-none">Paste the Roblox game this experience copies, and every asset its place uses (meshes, textures, sounds, animations, clothing) is fetched onto Ryzon as that game, so even a copylocked game's own assets load. For a copylocked game the asset list comes from the place you published here; an open game's place is downloaded from Roblox. Leave it empty to fetch the assets of your published place. Big games take a few minutes; it runs in the background.</p>
  <TextInput label="Roblox game id or link (optional)" bind:value={link} placeholder="920587237 or https://www.roblox.com/games/920587237" />
  {#if link.trim()}
    <Toggle bind:checked={publish} label="Also publish that place as this experience's new version" />
    <p class="text-caption-medium content-default margin-none">Publishing only works for games Roblox lets you download; a copylocked game's assets are still fetched.</p>
  {/if}
  {#if error}<Banner tone="Alert">{error}</Banner>{/if}
  {#if result}
    <Banner tone="Success">
      <div class="flex flex-col">
        {#if result.source === 'roblox'}<strong>{result.name}</strong>{#if result.copylocked}<span>Copylocked: fetching the assets of your published place as this game.</span>{/if}{/if}
        <span>{summary(result)}</span>
        {#if result.publishedVersion}<span>Published as version {result.publishedVersion}.</span>{/if}
      </div>
    </Banner>
  {/if}
  {#snippet actions()}
    <Button variant="Standard" onclick={() => open = false}>Close</Button>
    <Button loading={busy} onclick={run}>{result ? 'Fetch again' : 'Fetch assets'}</Button>
  {/snippet}
</Dialog>
