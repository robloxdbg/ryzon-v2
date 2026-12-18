<script>
  let { children, align = 'left', muted = false } = $props();
</script>

<td class="foundation-web-table-cell foundation-web-table-row-divider padding-small text-body-medium {muted ? 'content-default' : 'content-emphasis'}" style="text-align:{align};vertical-align:middle">{@render children?.()}</td>
