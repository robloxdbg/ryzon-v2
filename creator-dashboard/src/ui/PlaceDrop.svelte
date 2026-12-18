<script>
  // Drag a .rbxl/.rbxlx here, or choose one. Bad files are refused with the reason; progress shows while uploading.
  import Button from './Button.svelte';
  import { checkPlaceFile } from '../lib/placeFile.js';
  let { onfile, file = null, progress = null, label = 'Drag and drop a .rbxl or .rbxlx file here', button = 'Choose file' } = $props();

  let over = $state(false);
  let problem = $state('');
  let input = $state();

  async function take(f) {
    if (!f || progress !== null) return;
    problem = (await checkPlaceFile(f)) ?? '';
    if (!problem) onfile?.(f);
  }
  const drag = e => { e.preventDefault(); over = true; };
  const drop = e => { e.preventDefault(); over = false; take(e.dataTransfer?.files?.[0]); };
</script>

<div class="flex flex-col items-center gap-small padding-xlarge radius-large stroke-standard {over ? 'stroke-system-emphasis bg-surface-200' : 'stroke-muted'}" style="border-style:dashed"
  role="group" aria-label="Place file" ondragover={drag} ondragenter={drag} ondragleave={() => over = false} ondrop={drop}>
  <input bind:this={input} type="file" accept=".rbxl,.rbxlx" hidden onchange={e => { take(e.currentTarget.files[0]); e.currentTarget.value = ''; }} />
  <span class="icon icon-regular-arrow-up-from-line size-800 content-default" aria-hidden="true"></span>
  {#if progress !== null}
    <span class="text-body-medium content-emphasis">{progress < 1 ? `Uploading… ${Math.round(progress * 100)}%` : 'Checking the place file…'}</span>
    <progress max="1" value={progress} style="width:min(320px,100%)" aria-label="Upload progress"></progress>
  {:else}
    <span class="text-body-medium content-emphasis">{file ? `${file.name} · ${(file.size / 1048576).toFixed(1)} MB` : label}</span>
    <Button variant="Standard" size="Small" onclick={() => input.click()}>{file ? 'Choose another file' : button}</Button>
    <span class="text-body-small content-default">Up to 100 MB</span>
  {/if}
  {#if problem}<span class="text-body-small content-system-alert" role="alert">{problem}</span>{/if}
</div>
