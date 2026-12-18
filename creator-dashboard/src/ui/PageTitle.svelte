<script>
  // The in-page heading row the hub renders above experience pages.
  let { title, children } = $props();
</script>

<div class="flex items-center justify-between gap-small padding-bottom-large wrap">
  <h1 class="text-heading-large margin-none"><span>{title}</span></h1>
  {#if children}<div class="flex items-center gap-small">{@render children()}</div>{/if}
</div>
