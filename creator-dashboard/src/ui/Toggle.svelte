<script>
  // Foundation Toggle, with the captured state classes.
  let { checked = $bindable(false), label = '', description = '', disabled = false, onchange } = $props();
  const flip = () => { if (disabled) return; checked = !checked; onchange?.(checked); };
</script>

<label class="foundation-web-toggle flex items-start gap-medium {disabled ? 'opacity-[0.5] cursor-not-allowed' : 'cursor-pointer'} flex-row">
  <button type="button" role="switch" aria-checked={checked} aria-label={label || description || undefined} data-state={checked ? 'checked' : 'unchecked'} onclick={flip} {disabled}
    class="relative clip group/interactable focus-visible:outline-focus disabled:outline-none cursor-pointer grow-0 shrink-0 basis-auto flex items-center padding-xxsmall stroke-none radius-circle transition-colors width-1100 height-600 group/toggle data-[state=unchecked]:bg-action-standard data-[state=checked]:bg-system-contrast">
    <div aria-hidden="true" data-testid="foundation-web-state-layer" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none"></div>
    <span class="motion-safe:transition-[flex-grow] ease-standard-out duration-300 group-data-[state=unchecked]/toggle:size-0 group-data-[state=checked]/toggle:fill"></span>
    <span data-state={checked ? 'checked' : 'unchecked'} class="transition-colors radius-circle flex justify-center items-center size-500 data-[state=unchecked]:bg-[var(--color-content-emphasis)] data-[state=checked]:bg-[var(--inverse-content-emphasis)]">
      <span class="icon icon-filled-check transition-opacity size-500 group-data-[state=unchecked]/toggle:opacity-[0] group-data-[state=checked]/toggle:opacity-[1] group-data-[state=checked]/toggle:[transition-delay:50ms]"></span>
    </span>
    <span class="motion-safe:transition-[flex-grow] ease-standard-out duration-300 group-data-[state=unchecked]/toggle:fill group-data-[state=checked]/toggle:size-0"></span>
  </button>
  {#if label || description}
    <div class="flex flex-col fill text-body-large">
      {#if label}<span class="content-emphasis padding-top-xxsmall">{label}</span>{/if}
      {#if description}<span class="text-body-medium content-default">{description}</span>{/if}
    </div>
  {/if}
</label>
