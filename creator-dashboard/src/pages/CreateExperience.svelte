<script>
  // Create an experience on the site: details, a starting place (Baseplate or an uploaded .rbxl/.rbxlx), then publish.
  import { api, exp, upload } from '../lib/api.js';
  import PlaceDrop from '../ui/PlaceDrop.svelte';
  import { go, href } from '../lib/router.svelte.js';
  import { baseplate } from '../lib/baseplate.js';
  // Studio's own Baseplate (Roblox's template place, served by the site); the small built-in plate if it can't be had.
  async function studioBaseplate() {
    try {
      const r = await fetch('/creator-hub/api/templates/baseplate', { credentials: 'include' });
      if (r.ok) return new File([await r.blob()], 'Baseplate.rbxlx', { type: 'application/xml' });
    } catch { /* fall back */ }
    return baseplate();
  }
  import Button from '../ui/Button.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import TextArea from '../ui/TextArea.svelte';
  import Select from '../ui/Select.svelte';
  import Banner from '../ui/Banner.svelte';
  import StateLayer from '../ui/StateLayer.svelte';

  let name = $state('');
  let description = $state('');
  let genre = $state('');
  let maxPlayers = $state(30);
  let visibility = $state('private');
  let start = $state('baseplate');
  let file = $state(null);
  let genres = $state([]);
  let error = $state('');
  let step = $state('');
  let progress = $state(null);

  api('/creator-hub/api/projects').then(r => genres = r.genres).catch(() => {});

  const starts = [
    { id: 'baseplate', icon: 'icon-regular-grid', title: 'Baseplate', text: 'A flat baseplate with a spawn point. Build on it in Studio and publish new versions here.' },
    { id: 'upload', icon: 'icon-regular-arrow-up-from-line', title: 'Upload a place file', text: 'Start from a .rbxl or .rbxlx file you already have (up to 100 MB).' },
    { id: 'empty', icon: 'icon-regular-page', title: 'No place yet', text: "Create the experience now and publish its first version later. It can't be played until then." },
  ];

  let valid = $derived(name.trim().length >= 1 && name.trim().length <= 50 && (start !== 'upload' || file) && maxPlayers >= 1 && maxPlayers <= 700);

  async function create(e) {
    e.preventDefault();
    if (!valid || step) return;
    error = '';
    let created = null;
    try {
      step = 'Creating experience…';
      created = await api('/creator-hub/api/projects', { method: 'POST', body: { name: name.trim(), description: description.trim(), genre: genre || null, maxPlayers: +maxPlayers, visibility: 'private' } });
      const place = start === 'baseplate' ? await studioBaseplate() : start === 'upload' ? file : null;
      if (place) {
        step = start === 'upload' ? 'Uploading place…' : 'Publishing place…';
        const form = new FormData(); form.append('file', place);
        progress = start === 'upload' ? 0 : null;
        await upload(exp(created.id, '/places'), form, p => { if (start === 'upload') progress = p; });
        progress = null;
      }
      if (visibility === 'public' && place) await api(`/creator-hub/api/projects/${created.id}`, { method: 'PATCH', body: { visibility: 'public' } });
      go(`/dashboard/creations/experiences/${created.id}/overview`);
    } catch (err) {
      error = created ? `The experience was created, but: ${err.message} You can publish a place from its Places page.` : err.message;
      if (created) setTimeout(() => go(`/dashboard/creations/experiences/${created.id}/places`), 2500);
      step = '';
      progress = null;
    }
  }

  const pick = f => { file = f ?? null; if (file && !name) name = file.name.replace(/\.rbxlx?$/i, '').slice(0, 50); };
</script>

<form class="flex flex-col gap-xlarge padding-bottom-xxlarge" style="max-width:760px" onsubmit={create}>
  <div class="flex items-center gap-small">
    <a class="flex items-center gap-xsmall text-label-medium content-default" style="text-decoration:none" href={href('/dashboard/creations')}><span class="icon icon-regular-chevron-large-left size-400" aria-hidden="true"></span>Experiences</a>
  </div>

  <div class="flex flex-col gap-medium">
    <h2 class="text-heading-small content-emphasis margin-none">Start with</h2>
    <div class="flex gap-medium wrap" role="radiogroup" aria-label="Start with">
      {#each starts as s}
        <button type="button" role="radio" aria-checked={start === s.id} onclick={() => start = s.id}
          class="relative clip group/interactable cursor-pointer flex flex-col items-start gap-small radius-large padding-large text-align-x-left bg-surface-100 stroke-standard {start === s.id ? 'stroke-system-emphasis' : 'stroke-muted'}" style="flex:1 1 200px;min-width:200px;color:inherit">
          <StateLayer />
          <span class="icon {s.icon} size-800 content-emphasis" aria-hidden="true"></span>
          <span class="text-title-large content-emphasis">{s.title}</span>
          <span class="text-body-small content-default">{s.text}</span>
        </button>
      {/each}
    </div>
    {#if start === 'upload'}
      <PlaceDrop onfile={pick} {file} {progress} />
    {/if}
  </div>

  <div class="flex flex-col gap-large">
    <h2 class="text-heading-small content-emphasis margin-none">Basic info</h2>
    <TextInput label="Name" required bind:value={name} maxlength={50} helper="{name.length}/50" />
    <TextArea label="Description" bind:value={description} maxlength={1000} rows={5} />
    <div class="flex gap-medium wrap">
      <div style="flex:1 1 240px"><Select label="Genre" bind:value={genre} options={[{ value: '', label: 'All' }, ...genres.map(g => ({ value: g, label: g }))]} /></div>
      <div style="flex:1 1 160px"><TextInput label="Max players" type="number" min="1" max="700" bind:value={maxPlayers} /></div>
    </div>
    <Select label="Visibility" bind:value={visibility} options={[{ value: 'private', label: 'Private — only you can join' }, { value: 'public', label: 'Public — listed and joinable by everyone' }]} />
  </div>

  {#if error}<Banner tone="Alert">{error}</Banner>{/if}

  <div class="flex gap-small">
    <Button type="submit" size="Large" disabled={!valid} loading={!!step}>Create</Button>
    <Button variant="Standard" size="Large" href={href('/dashboard/creations')}>Cancel</Button>
    {#if step}<span class="text-body-medium content-default flex items-center">{step}</span>{/if}
  </div>
</form>
