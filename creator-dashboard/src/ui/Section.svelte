<script>
  // A settings group: title, optional description and the fields under it.
  let { title = '', description = '', children, actions } = $props();
</script>

<section class="flex flex-col gap-large padding-bottom-xxlarge" style="max-width:720px">
  {#if title || description}
    <div class="flex flex-col gap-xsmall">
      {#if title}<h2 class="text-heading-small content-emphasis margin-none">{title}</h2>{/if}
      {#if description}<p class="text-body-medium content-default margin-none">{description}</p>{/if}
    </div>
  {/if}
  {@render children?.()}
  {#if actions}<div class="flex gap-small">{@render actions()}</div>{/if}
</section>
