<script>
  let { label, value, hint = '' } = $props();
</script>

<div class="flex flex-col gap-xsmall radius-large bg-surface-100 stroke-muted stroke-standard padding-large" style="min-width:160px;flex:1 1 0">
  <span class="text-title-small content-default">{label}</span>
  <span class="text-heading-medium content-emphasis">{value}</span>
  {#if hint}<span class="text-caption-medium content-default">{hint}</span>{/if}
</div>
