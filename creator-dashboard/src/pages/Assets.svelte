<script>
  // Creations > Avatar items / Development items: the item-card grid with type chips, on-site uploads and sale settings.
  import { api, assetThumbs } from '../lib/api.js';
  import { mainUrl } from '../lib/site.js';
  import Button from '../ui/Button.svelte';
  import Menu from '../ui/Menu.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import Toggle from '../ui/Toggle.svelte';
  import Banner from '../ui/Banner.svelte';
  import Loading from '../ui/Loading.svelte';
  import AssetZone from '../ui/AssetZone.svelte';
  import { go, href } from '../lib/router.svelte.js';
  import { isAccessory, accessoryLabel } from '../lib/assetTypes.js';
  import { workspace } from '../lib/workspace.svelte.js';
  let { tab } = $props();

  const groups = {
    AvatarItems: { kinds: ['TShirt', 'Shirt', 'Pants', 'Accessory', 'Background'], noun: 'avatar items' },
    Model: { kinds: ['Model', 'Decal', 'Audio'], noun: 'development items' },
  };
  const labels = { Accessory: 'Accessories', Background: 'Backgrounds', TShirt: 'T-Shirts', Shirt: 'Shirts', Pants: 'Pants', Model: 'Models', Decal: 'Decals', Audio: 'Audio' };
  const single = { ProfileBackground: 'Background', TShirt: 'T-Shirt', Shirt: 'Shirt', Pants: 'Pants', Model: 'Model', Decal: 'Decal', Audio: 'Audio' };
  const empty = {
    AvatarItems: ['Add avatar items', 'Publish and sell avatar items.'],
    Decal: ['Add decals', 'Upload images to use in your experiences.'],
    Audio: ['Add audio', 'Upload sound effects and music for your experiences.'],
    Model: ['Add models', 'Upload models to use in your experiences.'],
  };
  let group = $derived(groups[tab] ?? groups.Model);
  let kind = $state('All');
  let items = $state(null);
  let thumbs = $state({});
  let error = $state('');

  // Accessories still waiting for review (or turned down) are UGC submissions, not items yet; they're shown as cards too.
  // Submissions are made under your own account, so a group workspace has none.
  let submissions = $state([]);
  const category = k => isAccessory(k) ? 'Accessory' : k === 'ProfileBackground' ? 'Background' : k;

  async function load() {
    try {
      const r = await api('/creator-hub/api/assets');
      items = r.assets;
      if (tab === 'AvatarItems' && !workspace.groupId) {
        const u = await api('/_h/create-api/ugc/status').catch(() => null);
        submissions = (u?.submissions ?? []).filter(x => x.method !== 'Clothing' && x.status !== 'Approved')
          .map(x => ({ id: 'sub-' + x.id, name: x.name, kind: x.assetType ?? 'Hat', status: x.status, reason: x.reason, submission: true }));
      }
      thumbs = await assetThumbs(items.map(i => i.id));
    } catch (e) { error = e.message; items = []; }
  }
  load();

  let shown = $derived([...submissions, ...(items ?? [])].filter(i => group.kinds.includes(category(i.kind)) && (kind === 'All' || category(i.kind) === kind)));

  // The empty state's upload zone is for the chosen type; "All" uses the group's first image type, as the hub defaults to one.
  let zoneType = $derived(kind !== 'All' ? kind : tab === 'AvatarItems' ? 'Shirt' : 'Decal');
  const openUpload = () => go(`/dashboard/creations/upload?assetType=${zoneType}`);

  // Sale settings
  let editing = $state(null);
  let sale = $state({ forSale: false, price: 0, busy: false, error: '' });
  const openSale = item => { editing = item; sale = { forSale: item.forSale, price: item.price ?? 0, busy: false, error: '' }; };
  async function saveSale() {
    sale.busy = true; sale.error = '';
    try {
      await api(`/creator-hub/api/assets/${editing.id}`, { method: 'PATCH', body: { forSale: sale.forSale, price: +sale.price } });
      Object.assign(editing, { forSale: sale.forSale, price: sale.forSale ? +sale.price : null });
      editing = null;
    } catch (e) { sale.error = e.message; }
    sale.busy = false;
  }
</script>

<section class="web-blox-css-tss-18pglme-section">
  <div class="MuiGrid-root web-blox-css-tss-15j1e5s-Grid-root-container MuiGrid-container MuiGrid-direction-xs-column web-blox-css-mui-1wkwmmc">
    <div class="flex width-full padding-top-small padding-bottom-large [row-gap:12px] justify-between flex-row items-center wrap">
      <fieldset class="flex wrap items-center gap-small stroke-none margin-none padding-none [min-inline-size:auto]" aria-label="Item type">
        {#each ['All', ...group.kinds] as k}
          <button type="button" aria-pressed={kind === k} onclick={() => kind = k}
            class="{kind === k ? 'bg-inverse-surface-0 content-inverse-emphasis' : 'bg-shift-200 content-emphasis'} relative clip group/interactable focus-visible:outline-focus disabled:outline-none cursor-pointer relative flex justify-center items-center radius-circle stroke-none padding-left-medium padding-right-medium height-800 text-label-medium">
            <div aria-hidden="true" data-testid="foundation-web-state-layer" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none"></div>
            <span class="padding-y-xsmall text-no-wrap text-truncate-end">{k === 'All' ? 'All' : labels[k]}</span>
          </button>
        {/each}
      </fieldset>
      <Button icon="icon-regular-arrow-up-from-line" onclick={openUpload}>Upload Asset</Button>
    </div>

    {#if error}<div class="padding-bottom-large"><Banner tone="Alert">{error}</Banner></div>{/if}

    {#if items === null}
      <Loading />
    {:else if shown.length === 0}
      {@const [title, description] = empty[group.kinds.includes('Shirt') ? 'AvatarItems' : zoneType]}
      <AssetZone type={zoneType} {title} {description} />
    {:else}
      <div class="MuiGrid-root web-blox-css-tss-v58srp-Grid-root-gridContainer MuiGrid-container MuiGrid-item MuiGrid-direction-xs-column MuiGrid-wrap-xs-nowrap web-blox-css-mui-1cam49l">
        <div class="MuiGrid-root web-blox-css-tss-13iy9k2-Grid-root-itemGrid MuiGrid-container web-blox-css-mui-1d3bbye">
          {#each shown as item (item.id)}
            <div class="relative cursor-pointer group">
              <a class="MuiTypography-root MuiTypography-inherit MuiLink-root [color:inherit] hover:[text-decoration:none] web-blox-css-tss-1agss32-Link-colorPrimary-Link-root MuiLink-underlineHover web-blox-css-mui-czl1cb" href={item.submission ? null : href(`/dashboard/creations/${tab === 'AvatarItems' ? 'catalog' : 'store'}/${item.id}/configure`)}>
                <div class="MuiGrid-root web-blox-css-tss-11cilgn-Grid-root-itemCardContainer MuiGrid-container MuiGrid-direction-xs-column web-blox-css-mui-1wkwmmc" data-testid="item-card-testId">
                  <div class="MuiGrid-root web-blox-css-tss-gybzbh-Grid-root-thumbnailContainer MuiGrid-item web-blox-css-mui-1wxaqej">
                    <span class="web-blox-css-tss-1fnktv0-container-itemCardImg-background">
                      {#if thumbs[item.id]}<img class="web-blox-css-tss-fscy7s-img-completed" alt="" src={thumbs[item.id]}>
                      {:else}<span class="absolute inset-[0] flex items-center justify-center"><span class="icon {item.kind === 'Audio' ? 'icon-regular-speaker' : item.kind === 'Model' ? 'icon-regular-cube-vertexes' : isAccessory(item.kind) ? 'icon-regular-person-standing' : 'icon-regular-image'} size-1200 content-default" aria-hidden="true"></span></span>{/if}
                    </span>
                  </div>
                  <div class="web-blox-css-tss-f8zig1-itemCardInfoContainer">
                    <span class="padding-top-xsmall"></span>
                    <div style="height: 8px;"></div>
                    <span class="MuiTypography-root web-blox-css-tss-1tlra42-Typography-subtitle2-Typography-root MuiTypography-inherit web-blox-css-mui-1de74pe">{item.name}</span>
                    <span class="flex items-center gap-xsmall text-caption-medium content-default padding-top-xxsmall">
                      {isAccessory(item.kind) ? accessoryLabel(item.kind) : single[item.kind] ?? item.kind} ·
                      {#if item.submission}<span class={item.status === 'Rejected' ? 'content-system-alert' : ''} title={item.reason ?? ''}>{item.status === 'Rejected' ? 'Rejected' : 'Pending review'}</span>
                      {:else if item.review}<span class={item.review === 'Pending review' ? '' : 'content-system-alert'}>{item.review === 'Pending review' ? 'Pending review' : 'Rejected'}</span>
                      {:else if item.forSale}<span class="icon icon-filled-robux size-300" aria-hidden="true"></span>{item.price ? item.price : 'Free'}{:else}Off sale{/if}
                    </span>
                  </div>
                </div>
              </a>
              <div class="flex flex-row items-center gap-xsmall absolute [top:8px] [right:8px] [z-index:10] group-hover:visible group-focus-within:visible invisible">
                {#if !item.submission}<Menu items={[
                  ...(item.submission ? [] : [{ label: 'Configure', icon: 'icon-regular-gear', onclick: () => go(`/dashboard/creations/${tab === 'AvatarItems' ? 'catalog' : 'store'}/${item.id}/configure`) }]),
                  ...(group.kinds.includes('Shirt') && !item.submission ? [{ label: 'Sale settings', icon: 'icon-regular-robux', onclick: () => openSale(item) }] : []),
                  { label: 'View on Ryzon', icon: 'icon-regular-arrow-up-right-from-square', onclick: () => window.open(mainUrl(`/catalog/${item.id}/`), '_blank', 'noopener') },
                  { label: 'Copy Asset ID', icon: 'icon-regular-two-stacked-squares', onclick: () => navigator.clipboard?.writeText(String(item.id)) },
                ]} />{/if}
              </div>
            </div>
          {/each}
        </div>
      </div>
    {/if}
  </div>
</section>

<Dialog open={!!editing} title="Sale settings" size="Small" onclose={() => editing = null}>
  <span class="text-title-medium content-emphasis">{editing?.name}</span>
  <Toggle bind:checked={sale.forSale} label="Item for sale" description="List it in the Marketplace." />
  {#if sale.forSale}<TextInput label="Price (Robux)" type="number" min="0" bind:value={sale.price} leading="icon-filled-robux" helper="0 makes it free." />{/if}
  {#if sale.error}<Banner tone="Alert">{sale.error}</Banner>{/if}
  {#snippet actions()}
    <Button variant="Standard" onclick={() => editing = null}>Cancel</Button>
    <Button loading={sale.busy} onclick={saveSale}>Save</Button>
  {/snippet}
</Dialog>
