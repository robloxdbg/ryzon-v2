<script>
  // The hub's MUI tab strip (used on Places, Monetization and Creations pages).
  let { tabs = [], value = $bindable(), onchange } = $props();
  let strip = $state();
  let indicator = $state('left: 0px; width: 0px;');
  $effect(() => {
    value; tabs;
    const el = strip?.querySelector('[aria-selected="true"]');
    if (el) indicator = `left: ${el.offsetLeft}px; width: ${el.offsetWidth}px;`;
  });
</script>

<div class="MuiTabs-root web-blox-css-tss-vqxu4l-Tabs-root web-blox-css-mui-1yxnrq4">
  <div class="MuiTabs-scroller MuiTabs-hideScrollbar MuiTabs-scrollableX web-blox-css-mui-12qnib" style="margin-bottom: 0px;">
    <div class="MuiTabs-flexContainer web-blox-css-mui-k008qs" role="tablist" bind:this={strip}>
      {#each tabs as t}
        <button type="button" role="tab" aria-selected={value === t.value} tabindex={value === t.value ? 0 : -1}
          class="MuiButtonBase-root MuiTab-root web-blox-css-tss-teza0c-Typography-body1 MuiTab-textColorInherit {value === t.value ? 'Mui-selected' : ''} web-blox-css-mui-1fihns4-Typography-button"
          onclick={() => { value = t.value; onchange?.(t.value); }}>{t.label}</button>
      {/each}
    </div>
    <span class="MuiTabs-indicator web-blox-css-tss-5dwz2c-Tabs-indicator web-blox-css-mui-ag5ljt" style={indicator}></span>
  </div>
</div>
