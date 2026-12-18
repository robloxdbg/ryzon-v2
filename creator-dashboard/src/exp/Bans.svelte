<script>
  // Safety > Moderation: experience bans, enforced when a banned player tries to join.
  import { api, exp, fmt } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import Button from '../ui/Button.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import TextArea from '../ui/TextArea.svelte';
  import Select from '../ui/Select.svelte';
  import Banner from '../ui/Banner.svelte';
  import Loading from '../ui/Loading.svelte';
  let { game, title } = $props();

  let items = $state(null);
  let error = $state('');
  api(exp(game.id, '/bans')).then(r => items = r.items).catch(e => { error = e.message; items = []; });

  let banning = $state(false);
  let form = $state({ username: '', days: '0', reason: '', busy: false, error: '' });
  const durations = [['1', '1 day'], ['3', '3 days'], ['7', '7 days'], ['30', '30 days'], ['365', '1 year'], ['0', 'Permanent']].map(([value, label]) => ({ value, label }));
  async function ban() {
    form.busy = true; form.error = '';
    try {
      items = (await api(exp(game.id, '/bans'), { method: 'POST', body: { username: form.username.trim(), days: +form.days, reason: form.reason.trim() } })).items;
      banning = false;
    } catch (e) { form.error = e.message; }
    form.busy = false;
  }
  async function unban(b) {
    try { items = (await api(exp(game.id, `/bans/${b.userId}`), { method: 'DELETE' })).items; } catch (e) { error = e.message; }
  }
  const active = b => !b.expires || new Date(b.expires) > new Date();
</script>

<PageTitle {title}>
  <Button icon="icon-regular-circle-slash" onclick={() => { form = { username: '', days: '0', reason: '', busy: false, error: '' }; banning = true; }}>Ban User</Button>
</PageTitle>

<div class="flex flex-col gap-large padding-bottom-xxlarge">
  <p class="text-body-medium content-default margin-none">Banned players can't join any of this experience's servers until the ban ends.</p>
  {#if error}<Banner tone="Alert">{error}</Banner>{/if}
  {#if items === null}<Loading />{:else}
    <Table columns={[{ label: 'User' }, { label: 'Reason' }, { label: 'Banned' }, { label: 'Ends' }, { label: '', align: 'right' }]} rows={items} empty="Nobody is banned.">
      {#snippet row(b)}
        <Cell>{b.name ?? b.userId}</Cell>
        <Cell muted>{b.reason || '—'}</Cell>
        <Cell muted>{fmt.date(b.created)}</Cell>
        <Cell muted>{b.expires ? (active(b) ? fmt.dateTime(b.expires) : 'Ended') : 'Permanent'}</Cell>
        <Cell align="right"><div class="flex justify-end"><Button size="Small" variant="Standard" onclick={() => unban(b)}>Unban</Button></div></Cell>
      {/snippet}
    </Table>
  {/if}
</div>

<Dialog bind:open={banning} title="Ban user" size="Small">
  <TextInput label="Username" required bind:value={form.username} maxlength={20} />
  <Select label="Duration" bind:value={form.days} options={durations} />
  <TextArea label="Reason" bind:value={form.reason} maxlength={400} rows={3} helper="For your records. Players are told they are banned from this experience." />
  {#if form.error}<Banner tone="Alert">{form.error}</Banner>{/if}
  {#snippet actions()}
    <Button variant="Standard" onclick={() => banning = false}>Cancel</Button>
    <Button variant="Alert" disabled={!form.username.trim()} loading={form.busy} onclick={ban}>Ban</Button>
  {/snippet}
</Dialog>
