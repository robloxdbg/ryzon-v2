<script>
  // The hub's empty creations state for an asset type: its spot illustration, title and description (EmptyState, size
  // "small"), then the CreateAssetZone — a dashed drop area with the Upload Asset button and the type's limits. Dropping a
  // file checks it the same way (one file, a known extension, under the size limit) and opens the upload page with it.
  import { assetTypes, typeOfFile, dropped } from '../lib/assetTypes.js';
  import { go } from '../lib/router.svelte.js';
  import avatarItem from '../assets/avatar_item_dark.svg';
  import models from '../assets/models_dark.svg';
  let { type, title, description } = $props();

  const art = { Accessory: avatarItem, Background: avatarItem, TShirt: avatarItem, Shirt: avatarItem, Pants: avatarItem, Decal: models, Audio: models, Model: models };
  const None = 0, AttachmentLimit = 1, FileType = 2, FileSize = 3;
  let over = $state(false);
  let error = $state(None);
  let spec = $derived(assetTypes[type]);

  const upload = t => go(`/dashboard/creations/upload?assetType=${t}`);
  function drop(e) {
    e.preventDefault(); over = false;
    const items = [...e.dataTransfer.items];
    const file = items.length === 1 && items[0].kind === 'file' ? items[0].getAsFile() : null;
    error = items.length !== 1 ? AttachmentLimit : !file ? FileType : None;
    if (error) return;
    const t = spec.formats.includes((file.name.split('.').pop() ?? '').toLowerCase()) ? type : typeOfFile(file.name, spec.group);
    if (!t) { error = FileType; return; }
    if (file.size > assetTypes[t].maxMB * 1024 * 1024) { error = FileSize; return; }
    dropped.file = file;
    upload(t);
  }
  const bad = n => error === n ? 'ryz-zone-error' : '';
</script>

<div class="web-blox-css-tss-1u867ug-emptyStateContainer" style="display: flex; flex-direction: column; align-items: center; justify-content: center;">
  <div class="web-blox-css-tss-17w1wdp-flex-gap-smallContainer-flexDirectionColumn-alignItemsCenter">
    <img src={art[type]} alt={type === 'Model' || spec.group === 'Model' ? 'models' : 'avatarItem'} width="320" height="180">
    <div class="ryz-empty-text">
      <h4 class="MuiTypography-root MuiTypography-h4 web-blox-css-tss-16csm5m-Typography-h4-Typography-colorPrimary-Typography-root" style="text-align: center; margin: 0;">{title}</h4>
      <p class="MuiTypography-root MuiTypography-body1 web-blox-css-tss-16izrfa-Typography-body1" style="text-align: center; margin: 0;">{description}</p>
    </div>
  </div>
  <div role="region" aria-label="Upload asset" data-testid="create-asset-zone"
    class="MuiGrid-root MuiGrid-container MuiGrid-item ryz-zone {error ? 'ryz-zone-rejected' : ''} {over ? 'ryz-zone-over' : ''}"
    ondragenter={e => { e.preventDefault(); over = true; }} ondragover={e => { e.preventDefault(); over = true; }} ondragleave={e => { e.preventDefault(); over = false; }} ondrop={drop}>
    {#if over}
      <span class="MuiTypography-root MuiTypography-body2 web-blox-css-tss-1gntmzd-Typography-body2">Release to upload</span>
    {:else}
      <button type="button" class="ryz-mui-contained" onclick={() => upload(type)}><span>Upload Asset</span></button>
      <span class="MuiTypography-root MuiTypography-body2 web-blox-css-tss-1gntmzd-Typography-body2 web-blox-css-tss-1jg29in-Typography-colorDisabled">Drag and drop media here to upload</span>
      <span class="MuiTypography-root MuiTypography-subtitle2 web-blox-css-tss-pe7e9t-Typography-subtitle2 {bad(AttachmentLimit)}">Max number of files: 1</span>
      <span class="MuiTypography-root MuiTypography-subtitle2 web-blox-css-tss-pe7e9t-Typography-subtitle2 {bad(FileType)}">Format: {spec.formats.map(f => `*.${f}`).join(', ')}</span>
      <span class="MuiTypography-root MuiTypography-subtitle2 web-blox-css-tss-pe7e9t-Typography-subtitle2 {bad(FileSize)}">Max size per file: {spec.maxMB} MB</span>
    {/if}
  </div>
</div>
