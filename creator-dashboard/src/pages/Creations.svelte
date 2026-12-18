<script>
  // Creations > Experiences: the hub's filter row and item-card grid, plus the on-site Create Experience entry.
  import { api, gameIcons } from '../lib/api.js';
  import { href, go } from '../lib/router.svelte.js';
  import { mainUrl } from '../lib/site.js';
  import Button from '../ui/Button.svelte';
  import Toggle from '../ui/Toggle.svelte';
  import Select from '../ui/Select.svelte';
  import IconButton from '../ui/IconButton.svelte';
  import Menu from '../ui/Menu.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import Banner from '../ui/Banner.svelte';
  import Loading from '../ui/Loading.svelte';
  import EmptyState from '../ui/EmptyState.svelte';

  let projects = $state(null);
  let icons = $state({});
  let error = $state('');
  let showPublic = $state(true);
  let showPrivate = $state(true);
  let sort = $state(localStorage.getItem('ryzon-create-sort') ?? 'updated');
  let descending = $state(true);
  let removing = $state(null);
  let busy = $state(false);

  async function load() {
    try {
      const r = await api('/creator-hub/api/projects');
      projects = r.projects;
      icons = await gameIcons(projects.map(p => p.id));
    } catch (e) { error = e.message; projects = []; }
  }
  load();

  let shown = $derived.by(() => {
    const list = (projects ?? []).filter(p => p.visibility === 'public' ? showPublic : showPrivate);
    const key = { updated: p => p.updatedAt, created: p => p.createdAt, name: p => p.name.toLowerCase(), visits: p => p.visits }[sort];
    return [...list].sort((a, b) => (key(a) < key(b) ? -1 : key(a) > key(b) ? 1 : 0) * (descending ? -1 : 1));
  });

  async function setVisibility(p, visibility) {
    try { Object.assign(p, await api(`/creator-hub/api/projects/${p.id}`, { method: 'PATCH', body: { visibility } })); }
    catch (e) { error = e.message; }
  }

  async function remove() {
    busy = true;
    try { await api(`/creator-hub/api/projects/${removing.id}`, { method: 'DELETE' }); projects = projects.filter(p => p.id !== removing.id); removing = null; }
    catch (e) { error = e.message; }
    busy = false;
  }

  const sorts = [
    { value: 'updated', label: 'Sort by: Last Updated Date' },
    { value: 'created', label: 'Sort by: Creation Date' },
    { value: 'name', label: 'Sort by: Name' },
    { value: 'visits', label: 'Sort by: Visits' },
  ];
</script>

<section class="web-blox-css-tss-18pglme-section">
  <div class="MuiGrid-root web-blox-css-tss-15j1e5s-Grid-root-container MuiGrid-container MuiGrid-direction-xs-column web-blox-css-mui-1wkwmmc">
    <div class="flex justify-between padding-top-small">
      <div class="flex width-full padding-bottom-large [align-content:flex-start] [row-gap:12px] justify-between flex-row items-center wrap">
        <div class="max-width-full max-large:padding-top-[24px] flex items-center gap-medium wrap">
          <fieldset class="flex wrap items-center gap-small stroke-none margin-none padding-none [min-inline-size:auto]" aria-label="Experiences">
            <button class="bg-inverse-surface-0 content-inverse-emphasis relative clip group/interactable focus-visible:outline-focus disabled:outline-none cursor-pointer relative flex justify-center items-center radius-circle stroke-none padding-left-medium padding-right-medium height-800 text-label-medium" type="button" aria-pressed="true">
              <div aria-hidden="true" data-testid="foundation-web-state-layer" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none"></div>
              <span class="padding-y-xsmall text-no-wrap text-truncate-end">My Experiences</span>
            </button>
          </fieldset>
          <Button icon="icon-filled-plus-large" href={href('/dashboard/creations/create')}>Create Experience</Button>
        </div>
        <div class="flex flex-row justify-start items-center gap-large [flex-wrap:wrap] padding-left-medium max-large:[flex-grow:1] max-large:justify-between">
          <div class="flex flex-row items-center gap-medium">
            <span class="text-body-large margin-right-[16px]">Show:</span>
            <Toggle bind:checked={showPublic} label="Public" />
            <Toggle bind:checked={showPrivate} label="Private" />
          </div>
          <div class="flex flex-row items-center gap-xsmall [flex-wrap:nowrap]">
            <div style="min-width:240px"><Select bind:value={sort} options={sorts} onchange={() => localStorage.setItem('ryzon-create-sort', sort)} /></div>
            <IconButton icon={descending ? 'icon-regular-arrow-wide-down' : 'icon-regular-arrow-wide-up'} label="Sort Order" onclick={() => descending = !descending} />
          </div>
        </div>
      </div>
    </div>

    {#if error}<div class="padding-bottom-large"><Banner tone="Alert">{error}</Banner></div>{/if}

    {#if projects === null}
      <Loading />
    {:else if shown.length === 0}
      <EmptyState text={projects.length ? 'No experiences match these filters.' : "You haven't created any experiences yet."}>
        <Button icon="icon-filled-plus-large" href={href('/dashboard/creations/create')}>Create Experience</Button>
      </EmptyState>
    {:else}
      <div class="MuiGrid-root web-blox-css-tss-v58srp-Grid-root-gridContainer MuiGrid-container MuiGrid-item MuiGrid-direction-xs-column MuiGrid-wrap-xs-nowrap web-blox-css-mui-1cam49l">
        <div class="MuiGrid-root web-blox-css-tss-13iy9k2-Grid-root-itemGrid MuiGrid-container web-blox-css-mui-1d3bbye">
          {#each shown as p (p.id)}
            <div class="relative cursor-pointer group">
              <a class="MuiTypography-root MuiTypography-inherit MuiLink-root [color:inherit] hover:[text-decoration:none] web-blox-css-tss-1agss32-Link-colorPrimary-Link-root MuiLink-underlineHover web-blox-css-mui-czl1cb" href={href(`/dashboard/creations/experiences/${p.id}/overview`)}>
                <div class="MuiGrid-root web-blox-css-tss-11cilgn-Grid-root-itemCardContainer MuiGrid-container MuiGrid-direction-xs-column web-blox-css-mui-1wkwmmc" data-testid="item-card-testId">
                  <div class="MuiGrid-root web-blox-css-tss-gybzbh-Grid-root-thumbnailContainer MuiGrid-item web-blox-css-mui-1wxaqej">
                    <span class="web-blox-css-tss-1fnktv0-container-itemCardImg-background"><img class="web-blox-css-tss-fscy7s-img-completed" alt="" src={icons[p.id] ?? '/thumbs/default/game-icon.png'}></span>
                  </div>
                  <div class="web-blox-css-tss-f8zig1-itemCardInfoContainer">
                    <span class="padding-top-xsmall"></span>
                    <div style="height: 8px;"></div>
                    <span class="MuiTypography-root web-blox-css-tss-1tlra42-Typography-subtitle2-Typography-root MuiTypography-inherit web-blox-css-mui-1de74pe">{p.name}</span>
                    <span class="flex items-center gap-xsmall text-caption-medium content-default padding-top-xxsmall">
                      <span class="icon {p.visibility === 'public' ? 'icon-regular-globe-simplified' : 'icon-regular-lock-closed'} size-400" aria-hidden="true"></span>
                      {p.visibility === 'public' ? 'Public' : 'Private'}{p.playable ? '' : ' · Not published'}
                    </span>
                  </div>
                </div>
              </a>
              <div class="flex flex-row items-center gap-xsmall absolute [top:8px] [right:8px] [z-index:10] group-hover:visible group-focus-within:visible invisible">
                <Menu items={[
                  { label: 'Configure', icon: 'icon-regular-gear', onclick: () => go(`/dashboard/creations/experiences/${p.id}/game-details`) },
                  { label: 'Places', icon: 'icon-regular-file-box', onclick: () => go(`/dashboard/creations/experiences/${p.id}/places`) },
                  { label: 'Copy Universe ID', icon: 'icon-regular-two-stacked-squares', onclick: () => navigator.clipboard.writeText(String(p.id)) },
                  { label: 'Copy Start Place ID', icon: 'icon-regular-two-stacked-squares', onclick: () => navigator.clipboard.writeText(String(p.placeId)) },
                  { label: 'View on Ryzon', icon: 'icon-regular-arrow-up-right-from-square', onclick: () => window.open(mainUrl(`/games/${p.placeId}/`), '_blank', 'noopener') },
                  p.visibility === 'public'
                    ? { label: 'Make Private', icon: 'icon-regular-lock-closed', onclick: () => setVisibility(p, 'private') }
                    : { label: 'Make Public', icon: 'icon-regular-globe-simplified', onclick: () => setVisibility(p, 'public') },
                  { label: 'Delete', icon: 'icon-regular-trash-can', danger: true, onclick: () => removing = p },
                ]} />
              </div>
            </div>
          {/each}
        </div>
      </div>
    {/if}
  </div>
</section>

<Dialog open={!!removing} title="Delete experience?" size="Small" onclose={() => removing = null}>
  <p class="text-body-medium content-default margin-none">"{removing?.name}" and all of its places, versions and data will be removed. This can't be undone.</p>
  {#snippet actions()}
    <Button variant="Standard" onclick={() => removing = null}>Cancel</Button>
    <Button variant="Alert" loading={busy} onclick={remove}>Delete</Button>
  {/snippet}
</Dialog>
