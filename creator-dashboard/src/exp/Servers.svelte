<script>
  // Server management: the experience's running game servers, refreshed every 10 seconds, with shutdown.
  import { api, exp, fmt } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import Button from '../ui/Button.svelte';
  import Banner from '../ui/Banner.svelte';
  import Loading from '../ui/Loading.svelte';
  let { game, title } = $props();

  let servers = $state(null);
  let error = $state('');
  let stopping = $state({});
  const load = () => api(exp(game.id, '/servers')).then(r => { servers = r.items; }).catch(e => { error = e.message; servers ??= []; });
  load();
  $effect(() => { const t = setInterval(load, 10000); return () => clearInterval(t); });

  async function shutdown(s) {
    stopping[s.jobId] = true; error = '';
    try { servers = (await api(exp(game.id, `/servers/${s.jobId}/shutdown`), { method: 'POST' })).items; }
    catch (e) { error = e.message; }
    stopping[s.jobId] = false;
  }
  async function shutdownAll() { for (const s of servers ?? []) await shutdown(s); }
  const uptime = s => fmt.duration(Math.max(0, Math.floor((Date.now() - new Date(s.started)) / 1000)));
</script>

<PageTitle {title}>
  <Button variant="Standard" icon="icon-regular-arrow-spin-counter-clockwise" onclick={load}>Refresh</Button>
  <Button variant="Alert" disabled={!servers?.length} onclick={shutdownAll}>Shut Down All Servers</Button>
</PageTitle>

<div class="flex flex-col gap-large padding-bottom-xxlarge">
  <p class="text-body-medium content-default margin-none">Shutting a server down disconnects its players. Use it to move everyone onto the live version after publishing.</p>
  {#if error}<Banner tone="Alert">{error}</Banner>{/if}
  {#if servers === null}
    <Loading />
  {:else}
    <Table columns={[{ label: 'Server' }, { label: 'Status' }, { label: 'Players' }, { label: 'Uptime' }, { label: '', align: 'right' }]} rows={servers} empty="No servers are running.">
      {#snippet row(s)}
        <Cell><span class="text-body-small" style="font-family:monospace">{s.jobId}</span></Cell>
        <Cell muted><span class={s.ready ? 'content-system-success' : 'content-default'}>●</span> {s.ready ? 'Running' : 'Starting'}</Cell>
        <Cell muted>
          <span title={s.players.map(p => p.name).join(', ')}>{s.players.length}/{s.maxPlayers}</span>
          {#if s.players.length}<span class="text-caption-medium content-default"> · {s.players.slice(0, 3).map(p => p.name).join(', ')}{s.players.length > 3 ? '…' : ''}</span>{/if}
        </Cell>
        <Cell muted>{uptime(s)}</Cell>
        <Cell align="right"><div class="flex justify-end"><Button size="Small" variant="Standard" loading={stopping[s.jobId]} onclick={() => shutdown(s)}>Shut Down</Button></div></Cell>
      {/snippet}
    </Table>
  {/if}
</div>
