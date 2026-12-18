<script>
  // One experience: loads it once, then renders the page for the slug inside the shell with the experience menu.
  import { api, gameIcons } from './lib/api.js';
  import { pageLabel } from './lib/nav.js';
  import Shell from './Shell.svelte';
  import ExperienceRail from './ExperienceRail.svelte';
  import Loading from './ui/Loading.svelte';
  import NotFound from './pages/NotFound.svelte';
  import Overview from './exp/Overview.svelte';
  import GameDetails from './exp/GameDetails.svelte';
  import Audience from './exp/Audience.svelte';
  import Places from './exp/Places.svelte';
  import Servers from './exp/Servers.svelte';
  import DataStores from './exp/DataStores.svelte';
  import Engagement from './exp/Engagement.svelte';
  import Players from './exp/Players.svelte';
  import Products from './exp/Products.svelte';
  import Activity from './exp/Activity.svelte';
  import SocialLinks from './exp/SocialLinks.svelte';
  import Badges from './exp/Badges.svelte';
  import Bans from './exp/Bans.svelte';
  let { id, slug } = $props();

  let game = $state(null);
  let icon = $state(null);
  let failed = $state('');
  async function load() {
    try { game = await api(`/creator-hub/api/projects/${id}`); }
    catch (e) { failed = e.message; }
  }
  load();
  gameIcons([id]).then(r => icon = r[id] ?? null);

  const pages = {
    'overview': Overview, 'game-details': GameDetails, 'manage-audience': Audience, 'places': Places,
    'server-management': Servers, 'analytics/data-stores': DataStores, 'analytics/engagement': Engagement,
    'analytics/audience': Players, 'monetization/developer-products': Products, 'monetization/passes': Products,
    'activity-history': Activity, 'social-links': SocialLinks, 'associated-items': Badges, 'safety/bans': Bans,
  };
  let Page = $derived(pages[slug]);
</script>

<Shell title={game?.name ?? ''}>
  {#snippet secondary()}{#if game}<ExperienceRail {game} {icon} page={slug} />{/if}{/snippet}
  {#if failed}
    <NotFound />
  {:else if !game}
    <Loading />
  {:else if Page}
    {#key slug}<Page {game} {slug} title={pageLabel(slug)} reload={load} />{/key}
  {:else}
    <NotFound />
  {/if}
</Shell>
