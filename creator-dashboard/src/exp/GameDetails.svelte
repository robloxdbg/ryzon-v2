<script>
  import { api } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Section from '../ui/Section.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import TextArea from '../ui/TextArea.svelte';
  import Select from '../ui/Select.svelte';
  import Button from '../ui/Button.svelte';
  import Banner from '../ui/Banner.svelte';
  import GameMedia from '../ui/GameMedia.svelte';
  let { game, title } = $props();

  let name = $state(game.name);
  let description = $state(game.description ?? '');
  let genre = $state(game.genre ?? '');
  let genres = $state([]);
  let saving = $state(false);
  let note = $state(null);
  api('/creator-hub/api/projects').then(r => genres = r.genres).catch(() => {});
  let dirty = $derived(name !== game.name || description !== (game.description ?? '') || genre !== (game.genre ?? ''));

  async function save() {
    saving = true; note = null;
    try {
      Object.assign(game, await api(`/creator-hub/api/projects/${game.id}`, { method: 'PATCH', body: { name: name.trim(), description: description.trim(), genre: genre || null } }));
      name = game.name; description = game.description ?? '';
      note = { tone: 'Success', text: 'Saved.' };
    } catch (e) { note = { tone: 'Alert', text: e.message }; }
    saving = false;
  }
</script>

<PageTitle {title} />
<Section title="Basic info" description="Shown on the experience's page and in search.">
  <TextInput label="Title" required bind:value={name} maxlength={50} helper="{name.length}/50" />
  <TextArea label="Description" bind:value={description} maxlength={1000} rows={8} />
  <Select label="Genre" bind:value={genre} options={[{ value: '', label: 'All' }, ...genres.map(g => ({ value: g, label: g }))]} />
  <div class="flex flex-col gap-xsmall text-body-small content-default">
    <span>Universe ID: {game.id}</span><span>Start place ID: {game.placeId}</span>
  </div>
  {#if note}<Banner tone={note.tone}>{note.text}</Banner>{/if}
  {#snippet actions()}
    <Button disabled={!dirty || !name.trim()} loading={saving} onclick={save}>Save Changes</Button>
    <Button variant="Standard" disabled={!dirty} onclick={() => { name = game.name; description = game.description ?? ''; genre = game.genre ?? ''; }}>Cancel</Button>
  {/snippet}
</Section>
<GameMedia {game} />
