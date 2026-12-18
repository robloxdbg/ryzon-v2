<script>
  // Places: the experience's places, publishing new versions from a .rbxl/.rbxlx, version history with restore and
  // download, and adding or removing places.
  import { api, exp, fmt, upload } from '../lib/api.js';
  import PlaceDrop from '../ui/PlaceDrop.svelte';
  import PageTitle from '../ui/PageTitle.svelte';
  import Tabs from '../ui/Tabs.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import Button from '../ui/Button.svelte';
  import Menu from '../ui/Menu.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import Banner from '../ui/Banner.svelte';
  import Loading from '../ui/Loading.svelte';
  import FetchAssets from './FetchAssets.svelte';
  let { game, title, reload } = $props();

  let tab = $state('places');
  let root = $state(null);
  let selected = $state(null);
  let detail = $state(null);
  let error = $state('');
  let notice = $state('');

  async function load() {
    try { root = await api(exp(game.id, '/places')); } catch (e) { error = e.message; }
  }
  async function open(place) {
    selected = place; detail = null; tab = 'versions';
    try { detail = await api(exp(game.id, `/places?placeId=${place.placeId}`)); } catch (e) { error = e.message; }
  }
  load();

  // Publishing
  let target = $state(null);
  let publishing = $state(false);
  let progress = $state(null);
  let uploading = $state(false);   // the upload dialog
  const choose = place => { target = place; error = ''; notice = ''; uploading = true; };
  async function publish(file) {
    if (!file || !target) return;
    publishing = true; error = ''; notice = '';
    try {
      const form = new FormData(); form.append('file', file);
      progress = 0;
      const r = await upload(exp(game.id, `/places${target.root ? '' : `?placeId=${target.placeId}`}`), form, p => progress = p);
      uploading = false;
      notice = `Published version ${r.published} of ${target.name}.`;
      if (selected?.placeId === target.placeId) detail = r;
      await load(); reload();
    } catch (e) { error = e.message; uploading = false; }
    publishing = false; progress = null;
  }

  async function restore(v) {
    error = ''; notice = '';
    try {
      detail = await api(exp(game.id, `/places/${v.number}/publish${selected.root ? '' : `?placeId=${selected.placeId}`}`), { method: 'POST' });
      notice = `Version ${v.number} is now live. New servers will run it.`;
    } catch (e) { error = e.message; }
  }
  const download = v => `${exp(game.id, `/places/${v.number}/file`)}${selected.root ? '' : `?placeId=${selected.placeId}`}`;

  // Adding and removing places
  let adding = $state(false);
  let newName = $state('');
  let busy = $state(false);
  async function add() {
    busy = true; error = '';
    try { await api(exp(game.id, '/subplaces'), { method: 'POST', body: { name: newName.trim() } }); adding = false; newName = ''; await load(); }
    catch (e) { error = e.message; adding = false; }
    busy = false;
  }
  let removing = $state(null);
  async function remove() {
    busy = true; error = '';
    try { root = await api(exp(game.id, `/subplaces/${removing.placeId}`), { method: 'DELETE' }); if (selected?.placeId === removing.placeId) { selected = null; tab = 'places'; } removing = null; }
    catch (e) { error = e.message; removing = null; }
    busy = false;
  }
</script>

<PageTitle {title}>
  <FetchAssets {game} />
  <Button variant="Standard" icon="icon-regular-circle-plus" onclick={() => adding = true}>Add Place</Button>
</PageTitle>

<div class="flex flex-col gap-large padding-bottom-xxlarge">
  <Tabs bind:value={tab} tabs={[{ value: 'places', label: 'Places' }, ...(selected ? [{ value: 'versions', label: `Version History · ${selected.name}` }] : [])]} />
  {#if error}<Banner tone="Alert">{error}</Banner>{/if}
  {#if notice}<Banner tone="Success">{notice}</Banner>{/if}

  {#if !root}
    <Loading />
  {:else if tab === 'places'}
    <Table columns={[{ label: 'Place' }, { label: 'Place ID' }, { label: 'Live version' }, { label: '', align: 'right' }]} rows={root.places}>
      {#snippet row(p)}
        <Cell>
          <button type="button" class="bg-none stroke-none padding-none cursor-pointer text-body-medium content-emphasis flex items-center gap-small" style="color:inherit" onclick={() => open(p)}>
            <span class="icon icon-regular-file-box size-500" aria-hidden="true"></span>{p.name}
            {#if p.root}<span class="text-caption-medium content-default radius-small bg-shift-200 padding-x-xsmall">Start place</span>{/if}
          </button>
        </Cell>
        <Cell muted>{p.placeId}</Cell>
        <Cell muted>{p.root ? (root.published ? `Version ${root.published}` : 'Not published') : ''}</Cell>
        <Cell align="right">
          <div class="flex justify-end">
            <Menu variant="Utility" items={[
              { label: 'Publish new version', icon: 'icon-regular-arrow-up-from-line', onclick: () => choose(p) },
              { label: 'Version history', icon: 'icon-regular-clock', onclick: () => open(p) },
              ...(p.root ? [] : [{ label: 'Remove place', icon: 'icon-regular-trash-can', danger: true, onclick: () => removing = p }]),
            ]} />
          </div>
        </Cell>
      {/snippet}
    </Table>
    <p class="text-body-small content-default margin-none">Publish a .rbxl or .rbxlx saved from Studio. Each upload becomes a new version; servers started afterwards run it, and running servers keep theirs until they close.</p>
  {:else if !detail}
    <Loading />
  {:else}
    <div class="flex items-center justify-between wrap gap-small">
      <span class="text-body-medium content-default">{detail.published ? `Version ${detail.published} is live.` : 'No version is live yet.'}</span>
      <Button icon="icon-regular-arrow-up-from-line" onclick={() => choose(selected)} loading={publishing}>Publish New Version</Button>
    </div>
    <Table columns={[{ label: 'Version' }, { label: 'Published' }, { label: 'By' }, { label: 'Size' }, { label: '', align: 'right' }]} rows={detail.versions} empty="No versions yet. Publish a place file to create the first one.">
      {#snippet row(v)}
        <Cell>
          <span class="flex items-center gap-small">Version {v.number}{#if v.number === detail.published}<span class="text-caption-medium content-system-success">● Live</span>{/if}</span>
        </Cell>
        <Cell muted>{fmt.dateTime(v.created)}</Cell>
        <Cell muted>{v.creator ?? '—'}</Cell>
        <Cell muted>{fmt.bytes(v.bytes)}</Cell>
        <Cell align="right">
          <div class="flex justify-end gap-small">
            <Button size="Small" variant="Standard" href={download(v)} download>Download</Button>
            <Button size="Small" variant="Standard" disabled={v.number === detail.published} onclick={() => restore(v)}>Restore</Button>
          </div>
        </Cell>
      {/snippet}
    </Table>
  {/if}
</div>

<Dialog open={uploading} title="Publish new version{target ? ` · ${target.name}` : ''}" size="Small" onclose={() => { if (!publishing) uploading = false; }}>
  <PlaceDrop onfile={publish} {progress} />
  <p class="text-body-small content-default margin-none">Publishing makes this version live. Servers started afterwards run it; running servers keep theirs until they close.</p>
  {#snippet actions()}
    <Button variant="Standard" disabled={publishing} onclick={() => uploading = false}>Cancel</Button>
  {/snippet}
</Dialog>

<Dialog bind:open={adding} title="Add place" size="Small">
  <p class="text-body-medium content-default margin-none">Places share the experience's settings, data stores and badges. Publish a version to the new place from the list. Ryzon servers can't teleport players between places yet.</p>
  <TextInput label="Name" required bind:value={newName} maxlength={50} />
  {#snippet actions()}
    <Button variant="Standard" onclick={() => adding = false}>Cancel</Button>
    <Button disabled={!newName.trim()} loading={busy} onclick={add}>Add</Button>
  {/snippet}
</Dialog>

<Dialog open={!!removing} title="Remove place?" size="Small" onclose={() => removing = null}>
  <p class="text-body-medium content-default margin-none">"{removing?.name}" and its versions will be removed, and its running servers shut down.</p>
  {#snippet actions()}
    <Button variant="Standard" onclick={() => removing = null}>Cancel</Button>
    <Button variant="Alert" loading={busy} onclick={remove}>Remove</Button>
  {/snippet}
</Dialog>
