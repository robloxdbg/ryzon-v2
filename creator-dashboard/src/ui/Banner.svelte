<script>
  // An inline notice: Info for limits of the Ryzon game server, Alert for errors, Success after saves.
  let { tone = 'Info', children } = $props();
  const icons = { Warning: 'icon-filled-triangle-exclamation', Info: 'icon-filled-circle-i', Alert: 'icon-filled-triangle-exclamation', Success: 'icon-filled-circle-check' };
  const colors = { Warning: 'content-system-warning', Info: 'content-system-emphasis', Alert: 'content-system-alert', Success: 'content-system-success' };
</script>

<div class="flex items-start gap-small radius-medium bg-surface-200 padding-medium text-body-medium content-emphasis" role={tone === 'Alert' ? 'alert' : 'status'}>
  <span class="icon {icons[tone]} size-500 shrink-0 {colors[tone]}" aria-hidden="true"></span>
  <div class="fill">{@render children?.()}</div>
</div>
