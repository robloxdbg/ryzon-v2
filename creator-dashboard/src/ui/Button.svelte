<script>
  // Foundation Button: the class sets are the ones the Creator Hub's own Button component composes.
  import StateLayer from './StateLayer.svelte';
  import Spinner from './Spinner.svelte';
  let { variant = 'Emphasis', size = 'Medium', disabled = false, loading = false, href = null, type = 'button', icon = null, onclick, children, class: extra = '', ...rest } = $props();
  const sizes = {
    Large: 'radius-medium text-label-large height-1200 padding-x-medium',
    Medium: 'radius-medium text-label-medium height-1000 padding-x-medium',
    Small: 'radius-medium text-label-small height-800 padding-x-small',
    XSmall: 'radius-small text-label-small height-600 padding-x-small',
  };
  const variants = {
    Emphasis: 'bg-action-emphasis content-action-emphasis',
    Standard: 'bg-action-standard content-action-standard',
    SoftEmphasis: 'bg-action-soft-emphasis content-action-soft-emphasis',
    Utility: 'bg-action-subtle content-action-standard',
    Link: 'bg-action-link content-system-emphasis',
    Alert: 'bg-action-alert content-action-alert',
  };
  const iconSize = { Large: 'size-600', Medium: 'size-500', Small: 'size-400', XSmall: 'size-300' };
  let off = $derived(disabled || loading);
  let cls = $derived(`foundation-web-button relative clip group/interactable focus-visible:outline-focus disabled:outline-none ${off ? 'opacity-[0.5] cursor-not-allowed' : 'cursor-pointer'} relative flex items-center justify-center stroke-none padding-y-none select-none ${sizes[size]} ${variants[variant]} ${extra}`);
</script>

{#snippet inner()}
  <StateLayer />
  {#if loading}<div aria-hidden="true" class="absolute flex"><Spinner size={20} /></div>{/if}
  <span class="flex items-center min-width-0 gap-small {loading ? 'opacity-[0]' : ''}">
    {#if icon}<span aria-hidden="true" class="grow-0 shrink-0 basis-auto icon {icon} {iconSize[size]}"></span>{/if}
    <span class="padding-y-xsmall text-truncate-end text-no-wrap">{@render children?.()}</span>
  </span>
{/snippet}

{#if href && !off}
  <a class={cls} {href} style="text-decoration: none;" {...rest}>{@render inner()}</a>
{:else}
  <button class={cls} {type} disabled={off} {onclick} {...rest}>{@render inner()}</button>
{/if}
