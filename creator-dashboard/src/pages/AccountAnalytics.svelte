<script>
  // Analytics (account): totals across the creator's experiences, then one row per experience.
  import { api, fmt } from '../lib/api.js';
  import { href } from '../lib/router.svelte.js';
  import Stat from '../ui/Stat.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import Loading from '../ui/Loading.svelte';
  let summary = $state(null);
  let projects = $state(null);
  api('/creator-hub/api/summary').then(r => summary = r).catch(() => summary = {});
  api('/creator-hub/api/projects').then(r => projects = [...r.projects].sort((a, b) => b.visits - a.visits)).catch(() => projects = []);
</script>

{#if !summary || !projects}<Loading />{:else}
  <div class="flex flex-col gap-xlarge padding-top-small padding-bottom-xxlarge">
    <div class="flex gap-medium wrap">
      <Stat label="Experiences" value={fmt.number(summary.experiences)} />
      <Stat label="Total visits" value={fmt.compact(summary.visits)} />
      <Stat label="Players (7 days)" value={fmt.number(summary.players7d)} />
      <Stat label="Likes" value={fmt.number(summary.likes)} />
      <Stat label="Items created" value={fmt.number(summary.items)} />
    </div>
    <Table columns={[{ label: 'Experience' }, { label: 'Visits' }, { label: 'Likes' }, { label: 'Status' }, { label: 'Updated', align: 'right' }]} rows={projects} empty="You haven't created any experiences yet.">
      {#snippet row(p)}
        <Cell><a class="content-emphasis" href={href(`/dashboard/creations/experiences/${p.id}/analytics/engagement`)}>{p.name}</a></Cell>
        <Cell muted>{fmt.number(p.visits)}</Cell>
        <Cell muted>{fmt.number(p.likes)}</Cell>
        <Cell muted>{p.visibility === 'public' ? 'Public' : 'Private'}</Cell>
        <Cell muted align="right">{fmt.date(p.updatedAt)}</Cell>
      {/snippet}
    </Table>
  </div>
{/if}
