<script>
  // Manage audience: who can join (public or private), server size and private servers.
  import { api, exp } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Section from '../ui/Section.svelte';
  import Toggle from '../ui/Toggle.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import Button from '../ui/Button.svelte';
  import Banner from '../ui/Banner.svelte';
  let { game, title } = $props();

  let isPublic = $state(game.visibility === 'public');
  let maxPlayers = $state(game.maxPlayers);
  let privateServers = $state(false);
  let saving = $state(false);
  let note = $state(null);
  api(exp(game.id, '/places')).then(r => privateServers = r.privateServers).catch(() => {});

  async function save() {
    saving = true; note = null;
    try {
      Object.assign(game, await api(`/creator-hub/api/projects/${game.id}`, { method: 'PATCH', body: { visibility: isPublic ? 'public' : 'private', maxPlayers: +maxPlayers } }));
      note = { tone: 'Success', text: 'Saved.' };
    } catch (e) { note = { tone: 'Alert', text: e.message }; }
    saving = false;
  }

  async function setPrivateServers(on) {
    try { privateServers = (await api(exp(game.id, '/private-servers'), { method: 'PUT', body: { enabled: on } })).privateServers; }
    catch (e) { privateServers = !on; note = { tone: 'Alert', text: e.message }; }
  }
  let dirty = $derived(isPublic !== (game.visibility === 'public') || +maxPlayers !== game.maxPlayers);
</script>

<PageTitle {title} />
<Section title="Audience" description="Private experiences can only be joined by you.">
  {#if !game.playable}<Banner>Publish a place before making the experience public.</Banner>{/if}
  <Toggle bind:checked={isPublic} label="Public" description={isPublic ? 'Anyone can find and join this experience.' : 'Only you can join this experience.'} disabled={!game.playable && !isPublic} />
  <TextInput label="Max players per server" type="number" min="1" max="700" bind:value={maxPlayers} helper="1–700. New servers start when one is full." />
  {#if note}<Banner tone={note.tone}>{note.text}</Banner>{/if}
  {#snippet actions()}
    <Button disabled={!dirty} loading={saving} onclick={save}>Save Changes</Button>
  {/snippet}
</Section>
<Section title="Private servers" description="Let players run their own servers of this experience, invite-only.">
  <Toggle bind:checked={privateServers} label="Allow private servers" onchange={setPrivateServers} />
</Section>
