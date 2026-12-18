<script>
  // /dashboard/creations/catalog/:id/configure and /store/:id/configure: the item's basic settings and sale settings.
  import { api, assetThumbs } from '../lib/api.js';
  import { isAccessory, accessoryLabel, assetTypes } from '../lib/assetTypes.js';
  import PageTitle from '../ui/PageTitle.svelte';
  import Section from '../ui/Section.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import TextArea from '../ui/TextArea.svelte';
  import Toggle from '../ui/Toggle.svelte';
  import Button from '../ui/Button.svelte';
  import Banner from '../ui/Banner.svelte';
  let { item, icon } = $props();

  const avatar = ['TShirt', 'Shirt', 'Pants'].includes(item.kind) || isAccessory(item.kind);
  let name = $state(item.name);
  let description = $state(item.description ?? '');
  let forSale = $state(item.forSale);
  let price = $state(item.price ?? 0);
  let saving = $state(false);
  let note = $state(null);
  let dirty = $derived(name !== item.name || description !== (item.description ?? '') || forSale !== item.forSale || (forSale && +price !== (item.price ?? 0)));
  let valid = $derived(name.trim().length > 0 && name.length <= 50 && description.length <= 1000 && (!forSale || (Number.isInteger(+price) && +price >= 0)));
  const reset = () => { name = item.name; description = item.description ?? ''; forSale = item.forSale; price = item.price ?? 0; note = null; };

  async function save() {
    saving = true; note = null;
    try {
      await api(`/creator-hub/api/assets/${item.id}`, { method: 'PATCH', body: { name: name.trim(), description: description.trim(), forSale, price: +price } });
      Object.assign(item, { name: name.trim(), description: description.trim(), forSale, price: forSale ? +price : null });
      name = item.name; description = item.description;
      note = { tone: 'Success', text: 'Saved.' };
    } catch (e) { note = { tone: 'Alert', text: e.message }; }
    saving = false;
  }
  const typeLabel = isAccessory(item.kind) ? accessoryLabel(item.kind) : assetTypes[item.kind]?.label ?? item.kind;
</script>

<PageTitle title="Configure" />
{#if item.review}<div class="padding-bottom-large" style="max-width:720px"><Banner tone="Warning">This item isn't public yet: {item.review.toLowerCase()}.</Banner></div>{/if}
<Section title="Basic Settings">
  <div class="flex items-start gap-large">
    <div class="aspect-1-1 [width:150px] shrink-0 radius-medium clip bg-surface-100 flex items-center justify-center">
      {#if icon}<img src={icon} alt={item.name} class="width-full height-full [object-fit:contain] block">{:else}<span aria-hidden="true" class="icon icon-regular-image size-1200 content-default"></span>{/if}
    </div>
    <div class="flex flex-col gap-xsmall text-body-medium content-default">
      <span><span class="content-emphasis">Type:</span> {typeLabel}</span>
      <span><span class="content-emphasis">Asset ID:</span> {item.id}</span>
      <span><span class="content-emphasis">Created:</span> {new Date(item.createdAt).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}</span>
      {#if avatar}<span><span class="content-emphasis">Owners:</span> {item.owners}</span>{/if}
    </div>
  </div>
  <TextInput label="Name" required bind:value={name} helper="{name.length}/50" error={name.length > 50 ? 'Name is limited to 50 characters.' : ''} />
  <TextArea label="Description" bind:value={description} rows={6} helper="{description.length}/1000" />
</Section>
<Section title="Sales">
  <Toggle bind:checked={forSale} label="Item for Sale" description={avatar ? 'List it in the Marketplace.' : 'Let others get it from the Creator Store.'} />
  {#if forSale}<TextInput label="Price" type="number" min="0" bind:value={price} leading="icon-filled-robux" helper="0 makes it free." />{/if}
  {#if note}<Banner tone={note.tone}>{note.text}</Banner>{/if}
  {#snippet actions()}
    <Button disabled={!dirty || !valid} loading={saving} onclick={save}>Save Changes</Button>
    <Button variant="Standard" disabled={!dirty || saving} onclick={reset}>Cancel</Button>
  {/snippet}
</Section>
