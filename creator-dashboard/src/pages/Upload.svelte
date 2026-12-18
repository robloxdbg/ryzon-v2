<script>
  // /dashboard/creations/upload?assetType=…: the hub's CreateAssetForm — heading, asset type, the uploader (preview tile
  // for images, Upload/Change and Remove buttons, the type's limits), Name and Description, then Cancel and Upload.
  import { api } from '../lib/api.js';
  import { route, go } from '../lib/router.svelte.js';
  import { assetTypes, dropped } from '../lib/assetTypes.js';
  import Button from '../ui/Button.svelte';
  import TextInput from '../ui/TextInput.svelte';
  import TextArea from '../ui/TextArea.svelte';
  import Select from '../ui/Select.svelte';
  import Dialog from '../ui/Dialog.svelte';
  import Banner from '../ui/Banner.svelte';
  import { accessoryLabel } from '../lib/assetTypes.js';
  import { workspace } from '../lib/workspace.svelte.js';

  let type = $state(assetTypes[route.query.get('assetType')] ? route.query.get('assetType') : null);
  $effect(() => { if (!type) go('/dashboard/creations', { replace: true }); });
  let spec = $derived(assetTypes[type] ?? assetTypes.Decal);
  let siblings = $derived(Object.keys(assetTypes).filter(t => assetTypes[t].group === spec.group));

  let file = $state(null);
  let preview = $state(null);
  let fileError = $state('');
  let name = $state('');
  let description = $state(spec.label);
  let descriptionDirty = false;
  let busy = $state(false);
  let error = $state('');
  let input = $state();

  // Accessories are UGC submissions: only for approved creators, under their own account, for a fee that is refunded
  // if the item is rejected. They come from a .rbxm file or are copied from an item on Roblox.
  let ugc = $state(null);
  let source = $state('File');
  let link = $state('');
  let accessoryType = $state('Hat');
  let confirming = $state(false);
  const loadUgc = () => api('/_h/create-api/ugc/status').then(r => { ugc = r; accessoryType = r.types?.[0] ?? 'Hat'; }).catch(e => error = e.message);
  if (spec.ugc || spec.whitelist) loadUgc();

  function choose(f) {
    if (!f) return;
    const ext = (f.name.split('.').pop() ?? '').toLowerCase();
    fileError = !spec.formats.includes(ext) ? 'Wrong file format.' : f.size > spec.maxMB * 1024 * 1024 ? `File exceeds the max size of ${spec.maxMB}MB.` : '';
    if (fileError) return;
    remove();
    file = f;
    if (spec.image) preview = URL.createObjectURL(f);
    if (!name.trim()) name = f.name.replace(/\.[^.]+$/, '').slice(0, 50);
  }
  function remove() { if (preview) URL.revokeObjectURL(preview); file = null; preview = null; fileError = ''; }
  if (dropped.file) { choose(dropped.file); dropped.file = null; }

  function changeType(t) {
    remove();
    type = t;
    if (!descriptionDirty) description = assetTypes[t].label;
    if ((assetTypes[t].ugc || assetTypes[t].whitelist) && !ugc) loadUgc();
    history.replaceState({}, '', `${location.pathname}?assetType=${t}`);
  }

  let nameError = $derived(name.length > 50 ? 'Name is limited to 50 characters.' : '');
  let ready = $derived(spec.ugc && source === 'Link' ? link.trim().length > 0 && !nameError
    : !!file && name.trim().length > 0 && description.trim().length > 0 && !nameError && description.length <= 1000);
  const back = () => go(`/dashboard/creations?activeTab=${spec.group}`);

  async function submitAccessory() {
    busy = true; error = '';
    try {
      if (source === 'Link') await api('/_h/create-api/ugc/fetch', { method: 'POST', body: { link: link.trim(), name: name.trim() || null, description: description.trim() || null } });
      else {
        const form = new FormData();
        form.append('file', file); form.append('name', name.trim()); form.append('description', description.trim()); form.append('assetType', accessoryType);
        await api('/_h/create-api/ugc/upload', { method: 'POST', form });
      }
      confirming = false; remove(); back();
    } catch (e) { error = e.message; confirming = false; }
    busy = false;
  }

  async function upload() {
    if (spec.ugc) { confirming = true; return; }
    busy = true; error = '';
    try {
      const form = new FormData();
      form.append('kind', type); form.append('name', name.trim()); form.append('description', description.trim()); form.append('file', file);
      await api('/creator-hub/api/uploads', { method: 'POST', form });
      remove();
      back();
    } catch (e) { error = e.message; }
    busy = false;
  }
</script>

{#if type}
<div class="flex flex-col gap-xlarge width-full">
  <div class="flex flex-col gap-small">
    <h1 class="text-heading-large content-emphasis margin-none">Create Asset</h1>
  </div>
  <div class="flex flex-col gap-large width-full">
    {#if siblings.length > 1}
      <div class="[width:320px] max-width-full">
        <Select label="Asset Type" value={type} options={siblings.map(t => ({ value: t, label: assetTypes[t].label }))} onchange={v => changeType(v?.target?.value ?? v)} />
      </div>
    {/if}

    {#if spec.ugc && workspace.groupId}
      <div style="max-width:720px"><Banner>Accessories are submitted under your own account. Switch to your account in the menu at the top left to upload one.</Banner></div>
    {:else if spec.ugc && !ugc}
      {#if !error}<span class="text-body-medium content-default">Loading…</span>{/if}
    {:else if spec.ugc && !ugc.whitelisted}
      <div style="max-width:720px"><Banner>You are not approved to upload UGC accessories yet.</Banner></div>
    {:else if spec.whitelist && !ugc}
      {#if !error}<span class="text-body-medium content-default">Loading…</span>{/if}
    {:else if spec.whitelist && !ugc.whitelisted}
      <div style="max-width:720px"><Banner>You are not approved to upload backgrounds yet. Backgrounds need the same approval as UGC accessories.</Banner></div>
    {:else}
    {#if spec.ugc}
      <div class="flex flex-col gap-large [width:320px] max-width-full">
        <Select label="Source" bind:value={source} options={[{ value: 'File', label: 'Upload a model file' }, { value: 'Link', label: 'Copy an item from Roblox' }]} />
        {#if source === 'File'}<Select label="Accessory Type" bind:value={accessoryType} options={(ugc.types ?? []).map(t => ({ value: t, label: accessoryLabel(t) }))} />{/if}
      </div>
    {/if}
    {#if spec.ugc && source === 'Link'}
      <div class="flex flex-col gap-large width-full small:[width:50%]">
        <TextInput id="link" label="Roblox item link or ID" required bind:value={link} placeholder="https://www.roblox.com/catalog/123456789/Item" helper="The item is copied with its mesh and textures. Its type comes from Roblox." />
      </div>
    {:else}
    <div class="flex flex-col small:flex-row items-start justify-start gap-medium width-fit max-width-full">
      <input bind:this={input} type="file" hidden accept={spec.formats.map(f => '.' + f).join(',')} onchange={e => { choose(e.currentTarget.files[0]); e.currentTarget.value = ''; }} />
      {#if spec.image}
        {#if preview}
          <div data-testid="asset-preview-tile" class="aspect-1-1 [width:150px] max-width-full shrink-0 radius-medium clip bg-surface-100">
            <img src={preview} alt="Preview" class="width-full height-full [object-fit:contain] block">
          </div>
        {:else}
          <button type="button" data-testid="asset-upload-tile" aria-label="Upload" onclick={() => input.click()}
            class="aspect-1-1 [width:150px] max-width-full shrink-0 flex items-center justify-center radius-medium clip stroke-none cursor-pointer bg-surface-100 hover:bg-surface-200 active:bg-surface-300 focus-visible:outline-focus">
            <span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon icon-regular-circle-plus size-[var(--icon-size-large)] content-emphasis"></span>
          </button>
        {/if}
      {/if}
      <div class="flex flex-col gap-small width-fit shrink-0">
        <div class="flex gap-small">
          <Button size="Medium" variant="Standard" onclick={() => input.click()}>{file ? 'Change' : 'Upload'}</Button>
          {#if file}<Button size="Medium" variant="Standard" onclick={remove}>Remove</Button>{/if}
        </div>
        <div class="flex flex-col gap-xxsmall text-body-medium content-default">
          {#if file}<span>Currently selected file: {file.name}</span>{/if}
          {#if !fileError}<span>Format: {spec.formats.map(f => `*.${f}`).join(', ')}</span>{/if}
          {#if spec.hint}<span>{spec.hint}</span>{/if}
          <span><span>Max size per file: {spec.maxMB} MB</span></span>
          {#if fileError}<span class="content-system-alert">{fileError}</span>{/if}
        </div>
      </div>
    </div>

    {/if}

    <div class="flex flex-col gap-large width-full small:[width:50%]">
      <TextInput id="name" label="Name" required={!(spec.ugc && source === 'Link')} bind:value={name} error={nameError} helper="{name.length}/50" />
      <div oninput={() => descriptionDirty = true}>
        <TextArea id="description" label="Description *" bind:value={description} rows={6} helper={description.trim() || (spec.ugc && source === 'Link') ? `${description.length}/1000` : 'This field is required.'} />
      </div>
    </div>

    {#if spec.ugc}
      <div class="flex items-center gap-small">
        <span class="text-title-large content-emphasis">Upload Fee:</span>
        <span aria-hidden="true" class="icon icon-filled-robux size-[var(--icon-size-medium)]"></span>
        <span class="text-title-large content-emphasis">{ugc.fee}</span>
      </div>
    {/if}
    <div class="flex flex-col small:flex-row gap-small">
      <Button variant="Standard" size="Large" disabled={busy} onclick={back}>Cancel</Button>
      <Button data-testid="upload-asset-button" variant="Emphasis" size="Large" disabled={!ready} loading={busy} onclick={upload}>{spec.ugc ? `Upload for ${ugc.fee}` : 'Upload'}</Button>
    </div>
    {/if}
    {#if error}<span class="text-body-small content-system-alert">{error}</span>{/if}
  </div>
</div>
{/if}

{#if spec.ugc && ugc}
  <Dialog bind:open={confirming} title="Upload for {ugc.fee} Robux">
    <p class="text-body-medium content-default margin-none">Before you upload, make sure your item follows these rules: no copy of a Roblox limited or a retexture, and it must be appropriate.</p>
    <p class="text-body-medium content-default margin-none">You'll be charged {ugc.fee} Robux now (you have {ugc.robux}). It is refunded if the item is rejected.</p>
    {#snippet actions()}
      <Button variant="Emphasis" loading={busy} onclick={submitAccessory}>Upload for {ugc.fee}</Button>
      <Button variant="Standard" disabled={busy} onclick={() => confirming = false}>Cancel</Button>
    {/snippet}
  </Dialog>
{/if}
