<script>
  // Data Stores Manager: the stores the experience's servers saved with DataStoreService, their entries, and editing
  // them. Running servers read the files on every call, so changes here apply immediately.
  import { api, exp, fmt } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import Button from '../ui/Button.svelte';
  import IconButton from '../ui/IconButton.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import TextArea from '../ui/TextArea.svelte';
  import Select from '../ui/Select.svelte';
  import Banner from '../ui/Banner.svelte';
  import Loading from '../ui/Loading.svelte';
  let { game, title } = $props();

  let stores = $state(null);
  let error = $state('');
  let current = $state(null);
  let entries = $state(null);
  let total = $state(0);
  let prefix = $state('');
  let search = $state('');

  const base = exp(game.id, '/data-stores');
  const address = s => s.id ? `store=${encodeURIComponent(s.id)}` : `file=${s.file}`;
  const label = s => s.type === 'Global' ? 'Global data store' : s.type === 'Unknown' ? `Unnamed store ${s.file.slice(0, 8)}` : s.name;

  async function loadStores() {
    try { stores = (await api(base)).items; } catch (e) { error = e.message; stores = []; }
  }
  async function loadEntries() {
    entries = null;
    try {
      const r = await api(`${base}/entries?${address(current)}&limit=500${prefix ? `&prefix=${encodeURIComponent(prefix)}` : ''}`);
      entries = r.items; total = r.total;
    } catch (e) { error = e.message; entries = []; }
  }
  const open = s => { current = s; prefix = ''; search = ''; error = ''; loadEntries(); };
  loadStores();

  let shownStores = $derived((stores ?? []).filter(s => !search || `${s.name} ${s.scope}`.toLowerCase().includes(search.toLowerCase())));
  const preview = v => { const t = JSON.stringify(v); return t.length > 120 ? t.slice(0, 120) + '…' : t; };

  // Editing an entry (or creating one, in this store or a new one)
  let editing = $state(null);
  let form = $state({});
  const pretty = v => JSON.stringify(v, null, 2);
  function openEntry(entry) {
    editing = entry ?? {};
    form = { key: entry?.key ?? '', text: entry ? pretty(entry.value) : '', type: 'Standard', name: '', scope: 'global', busy: false, error: '' };
  }
  let parsed = $derived.by(() => { try { return { ok: true, value: JSON.parse(form.text) }; } catch (e) { return { ok: false, message: e.message }; } });
  async function saveEntry() {
    form.busy = true; form.error = '';
    try {
      const body = { value: parsed.value };
      let query;
      if (current) query = address(current);
      else { Object.assign(body, { type: form.type, name: form.name.trim(), scope: form.scope.trim() || 'global' }); query = ''; }
      const r = await api(`${base}/entries?${query}${query ? '&' : ''}key=${encodeURIComponent(form.key)}`, { method: 'PUT', body });
      editing = null;
      if (current) await loadEntries();
      else { await loadStores(); const made = stores.find(s => s.id === r.store); if (made) open(made); }
    } catch (e) { form.error = e.message; }
    form.busy = false;
  }

  let confirm = $state(null);
  let busy = $state(false);
  async function runConfirm() {
    busy = true; error = '';
    try {
      if (confirm.entry) { await api(`${base}/entries?${address(current)}&key=${encodeURIComponent(confirm.entry.key)}`, { method: 'DELETE' }); await loadEntries(); }
      else { await api(`${base}?${address(confirm.store)}`, { method: 'DELETE' }); current = null; await loadStores(); }
    } catch (e) { error = e.message; }
    confirm = null; busy = false;
  }
</script>

<PageTitle {title}>
  {#if current}
    <Button variant="Standard" icon="icon-regular-arrow-spin-counter-clockwise" onclick={loadEntries}>Refresh</Button>
    <Button icon="icon-filled-plus-large" onclick={() => openEntry(null)}>Create Entry</Button>
  {:else}
    <Button icon="icon-filled-plus-large" onclick={() => openEntry(null)}>Create Data Store</Button>
  {/if}
</PageTitle>

<div class="flex flex-col gap-large padding-bottom-xxlarge">
  {#if error}<Banner tone="Alert">{error}</Banner>{/if}

  {#if !current}
    <p class="text-body-medium content-default margin-none">Stores appear here once a server script writes to them with <code>DataStoreService</code>. Changes you make apply to running servers straight away.</p>
    <div style="max-width:360px"><TextInput bind:value={search} placeholder="Search data stores" leading="icon-regular-magnifying-glass" aria-label="Search data stores" /></div>
    {#if stores === null}<Loading />{:else}
      <Table columns={[{ label: 'Data store' }, { label: 'Scope' }, { label: 'Type' }, { label: 'Size' }, { label: 'Last updated' }, { label: '', align: 'right' }]} rows={shownStores} empty="No data stores yet.">
        {#snippet row(s)}
          <Cell>
            <button type="button" class="bg-none stroke-none padding-none cursor-pointer text-body-medium content-emphasis flex items-center gap-small" style="color:inherit" onclick={() => open(s)}>
              <span class="icon icon-regular-file-box size-500" aria-hidden="true"></span>{label(s)}
            </button>
          </Cell>
          <Cell muted>{s.scope || '—'}</Cell>
          <Cell muted>{s.type === 'Unknown' ? '—' : s.type}</Cell>
          <Cell muted>{fmt.bytes(s.bytes)}</Cell>
          <Cell muted>{fmt.dateTime(s.updated)}</Cell>
          <Cell align="right"><div class="flex justify-end gap-small">
            <Button size="Small" variant="Standard" onclick={() => open(s)}>View Entries</Button>
            <IconButton icon="icon-regular-trash-can" label="Delete data store" size="Small" onclick={() => confirm = { store: s }} />
          </div></Cell>
        {/snippet}
      </Table>
    {/if}
  {:else}
    <div class="flex items-center gap-small wrap">
      <button type="button" class="bg-none stroke-none padding-none cursor-pointer flex items-center gap-xsmall text-label-medium content-default" onclick={() => { current = null; loadStores(); }}>
        <span class="icon icon-regular-chevron-large-left size-400" aria-hidden="true"></span>Data stores
      </button>
      <span class="text-label-medium content-default">/</span>
      <span class="text-title-medium content-emphasis">{label(current)}</span>
      {#if current.scope && current.type !== 'Global'}<span class="text-caption-medium content-default radius-small bg-shift-200 padding-x-xsmall">Scope: {current.scope}</span>{/if}
      <span class="text-caption-medium content-default radius-small bg-shift-200 padding-x-xsmall">{current.type}</span>
    </div>
    <form class="flex items-end gap-small" style="max-width:520px" onsubmit={e => { e.preventDefault(); loadEntries(); }}>
      <div style="flex:1"><TextInput bind:value={prefix} placeholder="Find keys starting with…" leading="icon-regular-magnifying-glass" aria-label="Key prefix" /></div>
      <Button type="submit" variant="Standard">Search</Button>
    </form>
    {#if entries === null}<Loading />{:else}
      {#if total > entries.length}<span class="text-body-small content-default">Showing the first {entries.length} of {fmt.number(total)} keys. Search by prefix to narrow it down.</span>{/if}
      <Table columns={[{ label: 'Key' }, { label: 'Value' }, { label: 'Updated' }, { label: '', align: 'right' }]} rows={entries} empty={prefix ? 'No keys start with that.' : 'This store has no entries.'}>
        {#snippet row(e)}
          <Cell><span style="font-family:monospace">{e.key}</span></Cell>
          <Cell muted><span class="text-body-small" style="font-family:monospace;word-break:break-all">{preview(e.value)}</span></Cell>
          <Cell muted>{fmt.dateTime(e.updated)}</Cell>
          <Cell align="right"><div class="flex justify-end gap-small">
            <Button size="Small" variant="Standard" onclick={() => openEntry(e)}>Edit</Button>
            <IconButton icon="icon-regular-trash-can" label="Delete entry" size="Small" onclick={() => confirm = { entry: e }} />
          </div></Cell>
        {/snippet}
      </Table>
    {/if}
  {/if}
</div>

<Dialog open={!!editing} title={editing?.key !== undefined ? `Edit "${editing.key}"` : current ? 'Create entry' : 'Create data store'} onclose={() => editing = null}>
  {#if !current && editing?.key === undefined}
    <Select label="Type" bind:value={form.type} options={[{ value: 'Standard', label: 'Standard (GetDataStore)' }, { value: 'Ordered', label: 'Ordered (GetOrderedDataStore)' }, { value: 'Global', label: 'Global (GetGlobalDataStore)' }]} />
    {#if form.type !== 'Global'}
      <div class="flex gap-medium">
        <div style="flex:2"><TextInput label="Data store name" required bind:value={form.name} maxlength={50} /></div>
        <div style="flex:1"><TextInput label="Scope" bind:value={form.scope} maxlength={50} /></div>
      </div>
    {/if}
    <span class="text-caption-medium content-default">A store is saved with its first entry.</span>
  {/if}
  {#if editing?.key === undefined}<TextInput label="Key" required bind:value={form.key} maxlength={50} />{/if}
  <TextArea label="Value (JSON)" bind:value={form.text} rows={12} placeholder={'{ "coins": 100 }'} helper={form.text && !parsed.ok ? `Not valid JSON: ${parsed.message}` : 'Strings need quotes, e.g. "hello". Ordered stores hold numbers.'} />
  {#if form.error}<Banner tone="Alert">{form.error}</Banner>{/if}
  {#snippet actions()}
    <Button variant="Standard" onclick={() => editing = null}>Cancel</Button>
    <Button disabled={!form.key || !form.text || !parsed.ok || (!current && form.type !== 'Global' && !form.name.trim())} loading={form.busy} onclick={saveEntry}>Save</Button>
  {/snippet}
</Dialog>

<Dialog open={!!confirm} title={confirm?.entry ? 'Delete entry?' : 'Delete data store?'} size="Small" onclose={() => confirm = null}>
  <p class="text-body-medium content-default margin-none">
    {#if confirm?.entry}"{confirm.entry.key}" will be removed from {label(current)}.{:else if confirm}{label(confirm.store)} and all of its entries will be removed.{/if}
    This can't be undone.
  </p>
  {#snippet actions()}
    <Button variant="Standard" onclick={() => confirm = null}>Cancel</Button>
    <Button variant="Alert" loading={busy} onclick={runConfirm}>Delete</Button>
  {/snippet}
</Dialog>
