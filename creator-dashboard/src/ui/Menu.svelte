<script>
  // A small popover menu (Foundation menu surface) anchored under its trigger.
  import IconButton from './IconButton.svelte';
  let { items = [], label = 'More options', icon = 'icon-filled-three-dots-horizontal', variant = 'OverMedia', circle = true, size = 'Small' } = $props();
  let open = $state(false);
  let root = $state();
  const outside = e => { if (open && root && !root.contains(e.target)) open = false; };
</script>

<svelte:window onclick={outside} />

<div class="relative" bind:this={root}>
  <IconButton {icon} {label} {size} {variant} {circle} aria-haspopup="menu" aria-expanded={open} onclick={e => { e.preventDefault(); e.stopPropagation(); open = !open; }} />
  {#if open}
    <div role="menu" class="absolute radius-medium bg-surface-100 stroke-muted stroke-standard shadow-transient-high padding-y-xsmall foundation-web-portal-zindex" style="right:0;top:calc(100% + 4px);min-width:200px">
      {#each items as item}
        <button type="button" role="menuitem" class="relative clip group/interactable cursor-pointer flex items-center gap-small width-full padding-x-medium padding-y-small text-body-medium {item.danger ? 'content-system-alert' : 'content-emphasis'} bg-none stroke-none text-align-x-left"
          onclick={e => { e.preventDefault(); e.stopPropagation(); open = false; item.onclick(); }}>
          <div aria-hidden="true" data-testid="foundation-web-state-layer" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none"></div>
          {#if item.icon}<span class="icon {item.icon} size-500" aria-hidden="true"></span>{/if}
          <span class="foundation-web-menu-item-title">{item.label}</span>
        </button>
      {/each}
    </div>
  {/if}
</div>
