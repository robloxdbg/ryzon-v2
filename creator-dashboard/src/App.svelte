<script>
  import { assetTypes } from './lib/assetTypes.js';
  import { route, go } from './lib/router.svelte.js';
  import { session, loadSession } from './lib/session.svelte.js';
  import { mainUrl } from './lib/site.js';
  import { workspace } from './lib/workspace.svelte.js';
  import Loading from './ui/Loading.svelte';
  import Shell from './Shell.svelte';
  import CreationsRail from './CreationsRail.svelte';
  import Creations from './pages/Creations.svelte';
  import Assets from './pages/Assets.svelte';
  import CreateExperience from './pages/CreateExperience.svelte';
  import Upload from './pages/Upload.svelte';
  import AccountAnalytics from './pages/AccountAnalytics.svelte';
  import Transactions from './pages/Transactions.svelte';
  import Experience from './Experience.svelte';
  import FinancesRail from './FinancesRail.svelte';
  import Item from './Item.svelte';
  import NotFound from './pages/NotFound.svelte';

  loadSession();

  let match = $derived.by(() => {
    const p = route.path.replace(/\/+$/, '') || '/';
    if (p === '/' || p === '/dashboard') return { redirect: '/dashboard/creations' };
    if (p === '/dashboard/creations') return { page: 'creations', tab: route.query.get('activeTab') ?? 'Experiences' };
    if (p === '/dashboard/creations/create' || p === '/dashboard/creations/experiences/create') return { page: 'create' };
    if (p === '/dashboard/creations/upload') return { page: 'upload' };
    if (p === '/dashboard/analytics') return { page: 'analytics' };
    if (p === '/dashboard/transactions') return { page: 'transactions' };
    const it = p.match(/^\/dashboard\/creations\/(?:catalog|store)\/(\d+)(?:\/(.+))?$/);
    if (it) return it[2] ? { page: 'item', id: +it[1], slug: it[2] } : { redirect: p + '/configure' };
    const e = p.match(/^\/dashboard\/creations\/experiences\/(\d+)(?:\/(.+))?$/);
    if (e) return e[2] ? { page: 'experience', id: +e[1], slug: e[2] } : { redirect: `/dashboard/creations/experiences/${e[1]}/overview` };
    return { page: 'missing' };
  });

  $effect(() => { if (match.redirect) go(match.redirect, { replace: true }); });
  $effect(() => { if (session.ready && !session.user) location.href = mainUrl(`/login?returnUrl=${encodeURIComponent(location.href)}`); });

  const titles = { Experiences: 'Experiences', AvatarItems: 'Avatar items', Model: 'Development items' };
</script>

{#key workspace.groupId}
{#if !session.ready || !session.user || match.redirect}
  <Loading />
{:else if match.page === 'item'}
  {#key match.id}<Item id={match.id} slug={match.slug} />{/key}
{:else if match.page === 'experience'}
  {#key match.id}<Experience id={match.id} slug={match.slug} />{/key}
{:else if match.page === 'creations' || match.page === 'create'}
  <Shell title={match.page === 'create' ? 'Create experience' : titles[match.tab] ?? 'Creations'}>
    {#snippet secondary()}<CreationsRail tab={match.page === 'create' ? 'Experiences' : match.tab} />{/snippet}
    {#if match.page === 'create'}<CreateExperience />
    {:else if match.tab === 'Experiences'}<Creations />
    {:else}{#key match.tab}<Assets tab={match.tab} />{/key}{/if}
  </Shell>
{:else if match.page === 'upload'}
  <Shell title="Creations">
    {#snippet secondary()}<CreationsRail tab={assetTypes[route.query.get('assetType')]?.group ?? 'Model'} />{/snippet}
    {#key route.query.get('assetType')}<Upload />{/key}
  </Shell>
{:else if match.page === 'transactions'}
  <Shell title="Transactions">
    {#snippet secondary()}<FinancesRail />{/snippet}
    <Transactions />
  </Shell>
{:else if match.page === 'analytics'}
  <Shell title="Analytics"><AccountAnalytics /></Shell>
{:else}
  <Shell title="Page not found"><NotFound /></Shell>
{/if}
{/key}
