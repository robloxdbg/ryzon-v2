<script>
  // One avatar or development item: loads it, then shows its configure page inside the shell with the item menu.
  import { api, assetThumbs } from './lib/api.js';
  import { isAccessory } from './lib/assetTypes.js';
  import Shell from './Shell.svelte';
  import ItemRail from './ItemRail.svelte';
  import Loading from './ui/Loading.svelte';
  import NotFound from './pages/NotFound.svelte';
  import ItemConfigure from './pages/ItemConfigure.svelte';
  let { id, slug } = $props();

  let item = $state(null);
  let icon = $state(null);
  let failed = $state('');
  api(`/creator-hub/api/assets/${id}`).then(r => item = r, e => failed = e.message);
  assetThumbs([id]).then(r => icon = r[id] ?? null);
  let avatar = $derived(!!item && (['TShirt', 'Shirt', 'Pants'].includes(item.kind) || isAccessory(item.kind)));
</script>

<Shell title={item?.name ?? ''}>
  {#snippet secondary()}{#if item}<ItemRail {item} {icon} {avatar} />{/if}{/snippet}
  {#if failed || (item && slug !== 'configure')}
    <NotFound />
  {:else if !item}
    <Loading />
  {:else}
    <ItemConfigure {item} {icon} />
  {/if}
</Shell>
