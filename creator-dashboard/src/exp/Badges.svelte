<script>
  // Badges: created here, awarded in-game with BadgeService:AwardBadge (supported by Ryzon's RCC).
  import { api, exp, fmt } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import Button from '../ui/Button.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import TextArea from '../ui/TextArea.svelte';
  import Toggle from '../ui/Toggle.svelte';
  import Banner from '../ui/Banner.svelte';
  import Loading from '../ui/Loading.svelte';
  import ImportRoblox from './ImportRoblox.svelte';
  let { game, title } = $props();

  let items = $state(null);
  let error = $state('');
  api(exp(game.id, '/badges')).then(r => items = r.items).catch(e => { error = e.message; items = []; });

  let editing = $state(null);
  let form = $state({});
  const openNew = () => { editing = {}; form = { name: '', description: '', enabled: true, busy: false, error: '' }; };
  const openEdit = b => { editing = b; form = { name: b.name, description: b.description ?? '', enabled: b.enabled, busy: false, error: '' }; };
  async function save() {
    form.busy = true; form.error = '';
    const body = { name: form.name.trim(), description: form.description.trim(), enabled: form.enabled };
    try {
      items = (await api(exp(game.id, editing.id ? `/badges/${editing.id}` : '/badges'), { method: editing.id ? 'PATCH' : 'POST', body })).items;
      editing = null;
    } catch (e) { form.error = e.message; }
    form.busy = false;
  }
</script>

<PageTitle {title}>
  <ImportRoblox {game} ondone={() => api(exp(game.id, '/badges')).then(r => items = r.items)} />
  <Button icon="icon-filled-plus-large" onclick={openNew}>Create a Badge</Button>
</PageTitle>

<div class="flex flex-col gap-large padding-bottom-xxlarge">
  <p class="text-body-medium content-default margin-none">Award badges from a server script with <code>BadgeService:AwardBadge(userId, badgeId)</code>. <code>UserHasBadgeAsync</code> and <code>GetBadgeInfoAsync</code> work too.</p>
  {#if error}<Banner tone="Alert">{error}</Banner>{/if}
  {#if items === null}
    <Loading />
  {:else}
    <Table columns={[{ label: 'Badge' }, { label: 'Badge ID' }, { label: 'Awarded' }, { label: 'Status' }, { label: '', align: 'right' }]} rows={items} empty="No badges yet.">
      {#snippet row(b)}
        <Cell><div class="flex items-center gap-small"><span class="icon icon-regular-trophy size-600 content-default" aria-hidden="true"></span><div class="flex flex-col"><span>{b.name}</span>{#if b.description}<span class="text-caption-medium content-default text-truncate-end" style="max-width:360px">{b.description}</span>{/if}</div></div></Cell>
        <Cell muted>{b.id}</Cell>
        <Cell muted>{fmt.number(b.awarded)}</Cell>
        <Cell muted>{b.enabled ? 'Active' : 'Inactive'}</Cell>
        <Cell align="right"><div class="flex justify-end"><Button size="Small" variant="Standard" onclick={() => openEdit(b)}>Edit</Button></div></Cell>
      {/snippet}
    </Table>
  {/if}
</div>

<Dialog open={!!editing} title={editing?.id ? 'Edit badge' : 'Create a badge'} onclose={() => editing = null}>
  <TextInput label="Name" required bind:value={form.name} maxlength={50} />
  <TextArea label="Description" bind:value={form.description} maxlength={1000} rows={3} />
  <Toggle bind:checked={form.enabled} label="Active" description="Inactive badges can't be awarded." />
  {#if form.error}<Banner tone="Alert">{form.error}</Banner>{/if}
  {#snippet actions()}
    <Button variant="Standard" onclick={() => editing = null}>Cancel</Button>
    <Button disabled={!form.name?.trim()} loading={form.busy} onclick={save}>{editing?.id ? 'Save' : 'Create'}</Button>
  {/snippet}
</Dialog>
