<script>
  import StateLayer from './StateLayer.svelte';
  let { icon, label, size = 'Medium', variant = 'Utility', circle = false, onclick, disabled = false, ...rest } = $props();
  const sizes = { Large: 'size-1200', Medium: 'size-1000', Small: 'size-800', XSmall: 'size-600' };
  const glyph = { Large: 'size-600', Medium: 'size-600', Small: 'size-500', XSmall: 'size-400' };
  const variants = { Emphasis: 'bg-action-emphasis', Standard: 'bg-action-standard', Alert: 'bg-action-alert', Utility: 'bg-action-link', OverMedia: 'bg-over-media-0' };
</script>

<button type="button" aria-label={label} title={label} {onclick} {disabled} {...rest}
  class="foundation-web-icon-button relative clip group/interactable focus-visible:outline-focus disabled:outline-none {disabled ? 'opacity-[0.5] cursor-not-allowed' : 'cursor-pointer'} relative flex items-center justify-center padding-none stroke-none select-none {sizes[size]} {circle ? 'radius-circle' : 'radius-medium'} {variants[variant]}">
  <StateLayer />
  <span class="icon {icon} {glyph[size]} content-emphasis"></span>
</button>
