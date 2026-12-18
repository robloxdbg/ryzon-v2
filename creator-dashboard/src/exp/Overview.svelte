<script>
  import { api, exp, fmt } from '../lib/api.js';
  import { href } from '../lib/router.svelte.js';
  import { mainUrl } from '../lib/site.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Button from '../ui/Button.svelte';
  import Stat from '../ui/Stat.svelte';
  import Banner from '../ui/Banner.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import ImportRoblox from './ImportRoblox.svelte';
  import FetchAssets from './FetchAssets.svelte';
  let { game } = $props();

  let audience = $state(null);
  let servers = $state(null);
  let activity = $state([]);
  api(exp(game.id, '/audience')).then(r => audience = r).catch(() => {});
  api(exp(game.id, '/servers')).then(r => servers = r.items).catch(() => servers = []);
  api(exp(game.id, '/activity')).then(r => activity = [...r.items].reverse().slice(0, 6)).catch(() => {});
  let playing = $derived((servers ?? []).reduce((n, s) => n + s.players.length, 0));
  const link = s => href(`/dashboard/creations/experiences/${game.id}/${s}`);
</script>

<PageTitle title="Overview">
  <ImportRoblox {game} />
  <FetchAssets {game} />
  <Button variant="Standard" icon="icon-regular-arrow-up-right-from-square" href={mainUrl(`/games/${game.placeId}/`)} target="_blank" rel="noopener">View on Ryzon</Button>
  <Button icon="icon-regular-gear" href={link('game-details')}>Configure</Button>
</PageTitle>

<div class="flex flex-col gap-xlarge padding-bottom-xxlarge">
  {#if !game.playable}
    <Banner>This experience has no published place yet, so nobody can join it. <a class="content-system-emphasis" href={link('places')}>Publish a place</a> to make it playable.</Banner>
  {:else if game.visibility === 'private'}
    <Banner>This experience is private: only you can join it. <a class="content-system-emphasis" href={link('manage-audience')}>Make it public</a> when it's ready.</Banner>
  {/if}

  <div class="flex gap-medium wrap">
    <Stat label="Playing now" value={servers === null ? '…' : fmt.number(playing)} hint="{(servers ?? []).length} server{(servers ?? []).length === 1 ? '' : 's'} running" />
    <Stat label="Visits" value={fmt.compact(game.visits)} />
    <Stat label="Unique players" value={audience ? fmt.compact(audience.players) : '…'} hint={audience ? `Avg. ${fmt.duration(audience.averageSeconds)} played` : ''} />
    <Stat label="Likes" value={audience ? `${audience.upVotes + audience.downVotes ? Math.round(100 * audience.upVotes / (audience.upVotes + audience.downVotes)) : 0}%` : '…'} hint={audience ? `${fmt.number(audience.upVotes)} up · ${fmt.number(audience.downVotes)} down` : ''} />
    <Stat label="Favorites" value={audience ? fmt.compact(audience.favorites) : '…'} hint={audience ? `${fmt.number(audience.followers)} following` : ''} />
  </div>

  <div class="flex flex-col gap-medium">
    <div class="flex items-center justify-between">
      <h2 class="text-heading-small content-emphasis margin-none">Recent activity</h2>
      <Button variant="Link" size="Small" href={link('activity-history')}>View all</Button>
    </div>
    <Table columns={[{ label: 'Change' }, { label: 'By' }, { label: 'When', align: 'right' }]} rows={activity} empty="No changes yet.">
      {#snippet row(a)}
        <Cell>{a.action}</Cell><Cell muted>{a.user ?? '—'}</Cell><Cell muted align="right">{fmt.dateTime(a.at)}</Cell>
      {/snippet}
    </Table>
  </div>
</div>
