<script>
  // The hub's empty-state block (captured from the Places page).
  let { text, children } = $props();
</script>

<div class="MuiGrid-root web-blox-css-tss-w7k4j3-Grid-root-emptyStateGridContainer MuiGrid-container web-blox-css-mui-1c87emg">
  <div class="MuiGrid-root web-blox-css-tss-r0jxzo-Grid-root-emptyStateTextContainer MuiGrid-container MuiGrid-item MuiGrid-direction-xs-column web-blox-css-mui-199x1xo">
    <div class="MuiGrid-root web-blox-css-tss-wkmi02-Grid-root-emptyStateText MuiGrid-item web-blox-css-mui-1wxaqej">
      <span class="MuiTypography-root web-blox-css-tss-1y0ho7o-Typography-body1-Typography-colorSecondary-Typography-root MuiTypography-inherit web-blox-css-mui-1de74pe">{text}</span>
    </div>
    {#if children}<div class="MuiGrid-root web-blox-css-tss-v9m1ws-Grid-root-emptyStateCreateItemButtonContainer MuiGrid-item web-blox-css-mui-1wxaqej">{@render children()}</div>{/if}
  </div>
</div>
