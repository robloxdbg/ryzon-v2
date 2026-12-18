<script>
  // Monetization > Passes / Developer products: list, create and edit.
  import { api, exp, fmt, upload } from '../lib/api.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Table from '../ui/Table.svelte';
  import Cell from '../ui/Cell.svelte';
  import Button from '../ui/Button.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import TextArea from '../ui/TextArea.svelte';
  import Toggle from '../ui/Toggle.svelte';
  import Banner from '../ui/Banner.svelte';
  import Loading from '../ui/Loading.svelte';
  import ImportRoblox from './ImportRoblox.svelte';
  let { game, slug, title } = $props();

  let passes = $derived(slug === 'monetization/passes');
  let kind = $derived(passes ? 'game-passes' : 'developer-products');
  let noun = $derived(passes ? 'Pass' : 'Developer Product');
  let items = $state(null);
  let error = $state('');
  api(exp(game.id, `/${kind}`)).then(r => items = r.items).catch(e => { error = e.message; items = []; });

  let editing = $state(null);
  let form = $state({});
  const reload = () => api(exp(game.id, `/${kind}`)).then(r => items = r.items);
  const openNew = () => { editing = {}; form = { name: '', description: '', price: passes ? 100 : 25, forSale: true, icon: null, preview: null, removeIcon: false, busy: false, error: '' }; };
  const openEdit = item => { editing = item; form = { name: item.name, description: item.description ?? '', price: item.price, forSale: item.forSale, icon: null, preview: item.iconUrl, removeIcon: false, busy: false, error: '' }; };
  function pickIcon(e) {
    const file = e.target.files[0]; e.target.value = '';
    if (!file) return;
    if (!/^image\/(png|jpe?g)$/.test(file.type)) { form.error = 'The icon must be a PNG or JPEG image.'; return; }
    if (file.size > 5 * 1024 * 1024) { form.error = 'The icon must be at most 5 MB.'; return; }
    form.error = ''; form.icon = file; form.removeIcon = false;
    form.preview = URL.createObjectURL(file);
  }
  const clearIcon = () => { form.icon = null; form.preview = null; form.removeIcon = true; };
  async function save() {
    form.busy = true; form.error = '';
    const body = { name: form.name.trim(), description: form.description.trim(), price: +form.price, forSale: form.forSale };
    try {
      const saved = await api(exp(game.id, editing.id ? `/${kind}/${editing.id}` : `/${kind}`), { method: editing.id ? 'PATCH' : 'POST', body });
      if (form.icon) {
        const f = new FormData(); f.append('file', form.icon);
        await upload(exp(game.id, `/${kind}/${saved.id}/icon`), f);
      } else if (form.removeIcon && editing.iconUrl) await api(exp(game.id, `/${kind}/${saved.id}/icon`), { method: 'DELETE' });
      await reload();
      editing = null;
    } catch (e) { form.error = e.message; }
    form.busy = false;
  }
</script>

<PageTitle {title}>
  <ImportRoblox {game} ondone={reload} />
  <Button icon="icon-filled-plus-large" onclick={openNew}>Create a {noun}</Button>
</PageTitle>

<div class="flex flex-col gap-large padding-bottom-xxlarge">
  <p class="text-body-medium content-default margin-none">
    {#if passes}Sell a pass in-game with <code>MarketplaceService:PromptGamePassPurchase(player, passId)</code> and check it with <code>UserOwnsGamePassAsync</code>. A pass is owned for good once bought.
    {:else}Sell a product in-game with <code>MarketplaceService:PromptProductPurchase(player, productId)</code> and grant it in <code>MarketplaceService.ProcessReceipt</code>; a purchase is retried until the game returns <code>PurchaseGranted</code>.{/if}
    Players pay in Robux; your share arrives as Pending Robux.
  </p>
  {#if error}<Banner tone="Alert">{error}</Banner>{/if}
  {#if items === null}
    <Loading />
  {:else}
    <Table columns={[{ label: '' }, { label: 'Name' }, { label: 'ID' }, { label: 'Price' }, { label: 'Sales' }, { label: 'Status' }, { label: '', align: 'right' }]} rows={items} empty="No {passes ? 'passes' : 'developer products'} yet.">
      {#snippet row(p)}
        <Cell><img class="radius-medium bg-surface-300" src={p.iconUrl ?? '/thumbs/default/game-icon.png'} alt="" width="48" height="48" style="object-fit:cover;display:block" /></Cell>
        <Cell><div class="flex flex-col"><span>{p.name}</span>{#if p.description}<span class="text-caption-medium content-default text-truncate-end" style="max-width:360px">{p.description}</span>{/if}</div></Cell>
        <Cell muted>{p.id}</Cell>
        <Cell muted><span class="flex items-center gap-xxsmall"><span class="icon icon-filled-robux size-400" aria-hidden="true"></span>{fmt.number(p.price)}</span></Cell>
        <Cell muted>{fmt.number(p.sales ?? 0)}</Cell>
        <Cell muted>{p.forSale ? 'On sale' : 'Off sale'}</Cell>
        <Cell align="right"><div class="flex justify-end"><Button size="Small" variant="Standard" onclick={() => openEdit(p)}>Edit</Button></div></Cell>
      {/snippet}
    </Table>
  {/if}
</div>

<Dialog open={!!editing} title={editing?.id ? `Edit ${noun.toLowerCase()}` : `Create a ${noun.toLowerCase()}`} onclose={() => editing = null}>
  <div class="flex items-center gap-medium">
    <img class="radius-medium bg-surface-300" src={form.preview ?? '/thumbs/default/game-icon.png'} alt="" width="96" height="96" style="object-fit:cover" />
    <div class="flex flex-col gap-xsmall">
      <label class="ryz-icon-pick"><input type="file" accept="image/png,image/jpeg" onchange={pickIcon} hidden /><Button variant="Standard" size="Small" onclick={e => e.currentTarget.closest('label').querySelector('input').click()}>{form.preview ? 'Change icon' : 'Upload icon'}</Button></label>
      {#if form.preview}<Button variant="Standard" size="Small" onclick={clearIcon}>Remove icon</Button>{/if}
      <span class="text-caption-medium content-default">PNG or JPEG, up to 5 MB. Square works best.</span>
    </div>
  </div>
  <TextInput label="Name" required bind:value={form.name} maxlength={50} />
  <TextArea label="Description" bind:value={form.description} maxlength={1000} rows={3} />
  <TextInput label="Price (Robux)" type="number" min="0" bind:value={form.price} leading="icon-filled-robux" />
  <Toggle bind:checked={form.forSale} label="Item for sale" />
  {#if form.error}<Banner tone="Alert">{form.error}</Banner>{/if}
  {#snippet actions()}
    <Button variant="Standard" onclick={() => editing = null}>Cancel</Button>
    <Button disabled={!form.name?.trim()} loading={form.busy} onclick={save}>{editing?.id ? 'Save' : 'Create'}</Button>
  {/snippet}
</Dialog>
