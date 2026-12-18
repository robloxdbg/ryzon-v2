<script>
  import { api, exp } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Section from '../ui/Section.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import Button from '../ui/Button.svelte';
  import IconButton from '../ui/IconButton.svelte';
  import Banner from '../ui/Banner.svelte';
  import Loading from '../ui/Loading.svelte';
  let { game, title } = $props();

  let links = $state(null);
  let saving = $state(false);
  let note = $state(null);
  api(exp(game.id, '/social-links')).then(r => links = r.items.map(l => ({ title: l.title, url: l.url }))).catch(e => { note = { tone: 'Alert', text: e.message }; links = []; });

  async function save() {
    saving = true; note = null;
    try {
      links = (await api(exp(game.id, '/social-links'), { method: 'PUT', body: { items: links.filter(l => l.title.trim() || l.url.trim()) } })).items.map(l => ({ title: l.title, url: l.url }));
      note = { tone: 'Success', text: 'Saved.' };
    } catch (e) { note = { tone: 'Alert', text: e.message }; }
    saving = false;
  }
</script>

<PageTitle {title} />
<Section title="Links" description="Up to five links, shown on the experience's page. Links must start with https://.">
  {#if links === null}
    <Loading />
  {:else}
    {#each links as link, i}
      <div class="flex items-end gap-small">
        <div style="flex:1 1 200px"><TextInput label="Title" bind:value={link.title} maxlength={50} placeholder="Discord server" /></div>
        <div style="flex:2 1 300px"><TextInput label="URL" bind:value={link.url} maxlength={200} placeholder="https://" /></div>
        <IconButton icon="icon-regular-trash-can" label="Remove link" onclick={() => links = links.filter((_, j) => j !== i)} />
      </div>
    {/each}
    {#if links.length < 5}<div><Button variant="Standard" icon="icon-regular-circle-plus" onclick={() => links = [...links, { title: '', url: 'https://' }]}>Add Link</Button></div>{/if}
  {/if}
  {#if note}<Banner tone={note.tone}>{note.text}</Banner>{/if}
  {#snippet actions()}<Button loading={saving} disabled={links === null} onclick={save}>Save Changes</Button>{/snippet}
</Section>
