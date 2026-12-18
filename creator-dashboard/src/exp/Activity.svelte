<script>
  import { api, exp, fmt } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import Loading from '../ui/Loading.svelte';
  let { game, title } = $props();

  let items = $state(null);
  let search = $state('');
  api(exp(game.id, '/activity')).then(r => items = [...r.items].reverse()).catch(() => items = []);
  let shown = $derived((items ?? []).filter(a => !search || `${a.action} ${a.user}`.toLowerCase().includes(search.toLowerCase())));
</script>

<PageTitle {title} />
<div class="flex flex-col gap-large padding-bottom-xxlarge">
  <div style="max-width:360px"><TextInput bind:value={search} placeholder="Search activity" leading="icon-regular-magnifying-glass" aria-label="Search activity" /></div>
  {#if items === null}<Loading />{:else}
    <Table columns={[{ label: 'Activity' }, { label: 'Changed by' }, { label: 'Date', align: 'right' }]} rows={shown} empty="No activity yet.">
      {#snippet row(a)}<Cell>{a.action}</Cell><Cell muted>{a.user ?? '—'}</Cell><Cell muted align="right">{fmt.dateTime(a.at)}</Cell>{/snippet}
    </Table>
  {/if}
</div>
