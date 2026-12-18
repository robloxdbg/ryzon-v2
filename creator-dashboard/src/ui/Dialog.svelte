<script>
  // Foundation Dialog: backdrop overlay, the surface-100 panel and the over-media close button.
  import IconButton from './IconButton.svelte';
  let { open = $bindable(false), title = '', size = 'Medium', children, actions, onclose } = $props();
  const close = () => { open = false; onclose?.(); };
  const key = e => { if (e.key === 'Escape' && open) close(); };
</script>

<svelte:window onkeydown={key} />

{#if open}
  <div class="foundation-web-dialog-overlay padding-medium foundation-web-portal-zindex bg-common-backdrop" role="presentation" onclick={e => e.target === e.currentTarget && close()}>
    <div role="dialog" aria-modal="true" aria-label={title} data-size={size} class="relative radius-large bg-surface-100 stroke-muted stroke-standard foundation-web-dialog-content shadow-transient-high" style="width:100%">
      <div class="absolute foundation-web-dialog-close-container"><IconButton icon="icon-regular-x" label="Close" size="Small" variant="OverMedia" circle onclick={close} /></div>
      <div class="padding-x-xlarge padding-top-xlarge padding-bottom-large flex flex-col gap-large">
        {#if title}<h2 class="text-heading-small content-emphasis margin-none" style="padding-right:40px">{title}</h2>{/if}
        {@render children?.()}
      </div>
      {#if actions}<div class="flex justify-end gap-small padding-x-xlarge padding-bottom-xlarge">{@render actions()}</div>{/if}
    </div>
  </div>
{/if}
