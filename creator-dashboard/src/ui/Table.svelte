<script>
  // Foundation Table. columns: [{ label, align }]; rows are rendered by the row snippet as <td> cells.
  let { columns = [], rows = [], row, empty = 'Nothing here yet.' } = $props();
</script>

<div class="width-full" style="overflow-x:auto">
  <table class="foundation-web-table width-full content-default">
    <thead class="foundation-web-table-header">
      <tr class="foundation-web-table-row">
        {#each columns as c}<th class="foundation-web-table-header-cell foundation-web-table-header-cell-divider text-title-small content-emphasis padding-small" style="text-align:{c.align ?? 'left'};white-space:nowrap">{c.label}</th>{/each}
      </tr>
    </thead>
    <tbody class="foundation-web-table-body">
      {#each rows as r, i (r.__key ?? i)}
        <tr class="foundation-web-table-row">{@render row(r, i)}</tr>
      {:else}
        <tr class="foundation-web-table-row"><td class="foundation-web-table-cell padding-y-xlarge text-body-medium content-default" colspan={columns.length} style="text-align:center">{empty}</td></tr>
      {/each}
    </tbody>
  </table>
</div>
