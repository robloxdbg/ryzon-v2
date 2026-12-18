<script>
  // Foundation's dropdown trigger look over a native <select>, so keyboard and mobile pickers keep working.
  let { label = '', value = $bindable(''), options = [], id = 's' + Math.random().toString(36).slice(2, 8), onchange } = $props();
</script>

<div class="flex flex-col gap-small width-full">
  {#if label}<label for={id} class="text-title-small content-emphasis">{label}</label>{/if}
  <div class="relative clip group/interactable outline-none foundation-web-input flex items-center justify-between width-full cursor-pointer bg-none stroke-standard radius-medium height-1000 padding-x-medium text-body-medium stroke-contrast-alpha content-emphasis">
    <div aria-hidden="true" data-testid="foundation-web-state-layer" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none"></div>
    <select {id} bind:value {onchange} class="absolute inset-[0] cursor-pointer text-body-medium" style="opacity:0;width:100%;height:100%">
      {#each options as o}<option value={o.value}>{o.label}</option>{/each}
    </select>
    <div class="grow-1 text-truncate-split text-align-x-left"><span class="foundation-web-menu-item-title min-width-0 text-no-wrap text-truncate-split content-emphasis">{options.find(o => o.value === value)?.label ?? ''}</span></div>
    <span class="size-500 icon icon-regular-chevron-large-down" aria-hidden="true"></span>
  </div>
</div>
