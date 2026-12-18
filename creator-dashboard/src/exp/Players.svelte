<script>
  import { api, exp, fmt } from '../lib/api.js';
  import { mainUrl } from '../lib/site.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Stat from '../ui/Stat.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import Loading from '../ui/Loading.svelte';
  let { game, title } = $props();
  let data = $state(null);
  api(exp(game.id, '/audience')).then(r => data = r).catch(() => data = { players: 0, recent: [] });
</script>

<PageTitle {title} />
{#if !data}<Loading />{:else}
  <div class="flex flex-col gap-xlarge padding-bottom-xxlarge">
    <div class="flex gap-medium wrap">
      <Stat label="Unique players" value={fmt.number(data.players)} />
      <Stat label="Average play time" value={fmt.duration(data.averageSeconds)} />
      <Stat label="Favorites" value={fmt.number(data.favorites)} />
      <Stat label="Following" value={fmt.number(data.followers)} />
    </div>
    <div class="flex flex-col gap-medium">
      <h2 class="text-heading-small content-emphasis margin-none">Recent players</h2>
      <Table columns={[{ label: 'Player' }, { label: 'Time played' }, { label: 'Last played', align: 'right' }]} rows={data.recent} empty="Nobody has played yet.">
        {#snippet row(p)}
          <Cell><a class="content-emphasis" href={mainUrl(`/users/${p.id}/profile`)} target="_blank" rel="noopener">{p.name ?? p.id}</a></Cell>
          <Cell muted>{fmt.duration(p.seconds)}</Cell>
          <Cell muted align="right">{fmt.dateTime(p.lastPlayed)}</Cell>
        {/snippet}
      </Table>
    </div>
  </div>
{/if}
