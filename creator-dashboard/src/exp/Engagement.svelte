<script>
  import { api, fmt } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Select from '../ui/Select.svelte';
  import BarChart from '../ui/BarChart.svelte';
  import Stat from '../ui/Stat.svelte';
  import Loading from '../ui/Loading.svelte';
  let { game, title } = $props();

  let days = $state('14');
  let data = $state(null);
  $effect(() => { const d = days; data = null; api(`/creator-hub/api/analytics/${game.id}?days=${d}`).then(r => data = r).catch(() => data = { labels: [], players: [], likes: [] }); });
  const sum = a => a.reduce((n, v) => n + v, 0);
</script>

<PageTitle {title}>
  <div style="min-width:180px"><Select bind:value={days} options={[{ value: '7', label: 'Last 7 days' }, { value: '14', label: 'Last 14 days' }, { value: '30', label: 'Last 30 days' }, { value: '60', label: 'Last 60 days' }]} /></div>
</PageTitle>

{#if !data}<Loading />{:else}
  <div class="flex flex-col gap-xlarge padding-bottom-xxlarge">
    <div class="flex gap-medium wrap">
      <Stat label="Active players" value={fmt.number(sum(data.players))} hint="Players whose last session was in this period" />
      <Stat label="New likes" value={fmt.number(sum(data.likes))} />
      <Stat label="Visits (all time)" value={fmt.compact(game.visits)} />
    </div>
    <div class="flex flex-col gap-medium radius-large bg-surface-100 stroke-muted stroke-standard padding-large">
      <h2 class="text-title-large content-emphasis margin-none">Daily active players</h2>
      <BarChart name="Daily active players" labels={data.labels} values={data.players} />
    </div>
    <div class="flex flex-col gap-medium radius-large bg-surface-100 stroke-muted stroke-standard padding-large">
      <h2 class="text-title-large content-emphasis margin-none">Likes per day</h2>
      <BarChart name="Likes per day" labels={data.labels} values={data.likes} />
    </div>
  </div>
{/if}
