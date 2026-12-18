<script>
  // The Finances secondary rail, from the hub's own markup. Only Transactions exists here (DevEx, Billing, Payments
  // and Account information have no Ryzon counterpart), so the rail lists just that.
  import { href } from './lib/router.svelte.js';
  let { active = 'transactions' } = $props();
  const items = [{ id: 'transactions', label: 'Transactions', link: '/dashboard/transactions' }];
</script>

<div class="MuiGrid-root web-blox-css-tss-1w3nr7-Grid-root-secondaryRail web-blox-css-mui-rfnosa">
  <div class="MuiGrid-root web-blox-css-tss-pmokqh-Grid-root-container web-blox-css-mui-rfnosa">
    <div class="MuiGrid-root web-blox-css-tss-kov3du-Grid-root-headerContainer web-blox-css-mui-rfnosa">
      <span class="MuiTypography-root web-blox-css-tss-vyj783-Typography-largeLabel2-Typography-root-header MuiTypography-inherit web-blox-css-mui-1de74pe"><span class="web-blox-css-tss-1nap7kd-headerText">Finances</span></span>
    </div>
    <hr class="MuiDivider-root web-blox-css-tss-tg0k45-Divider-root-divider MuiDivider-fullWidth web-blox-css-mui-t2tbpp">
    <ul role="tree" aria-multiselectable="false" class="web-blox-css-tss-1ipza5a-TreeView-root-root MuiSimpleTreeView-root web-blox-css-mui-z2w8mv" style="--TreeView-itemChildrenIndentation: 12px;">
      {#each items as item}
        <li role="treeitem" tabindex={active === item.id ? 0 : -1} id="mui-tree-view-1-{item.id}" aria-checked={active === item.id} class="MuiTreeItem-root web-blox-css-tss-1exweos-TreeItem-root MuiSimpleTreeView-root web-blox-css-mui-105mfs8" style="--TreeView-itemDepth: 0;">
          <div data-selected={active === item.id ? '' : undefined} class="MuiTreeItem-content web-blox-css-tss-1s01nad-Typography-largeLabel2-Typography-largeLabel1-TreeItem-content MuiSimpleTreeView-itemContent {active === item.id ? 'Mui-selected' : ''} web-blox-css-mui-4fovw5">
            <div class="MuiTreeItem-iconContainer MuiSimpleTreeView-itemIconContainer web-blox-css-mui-1ag0joa"></div>
            <div class="MuiTreeItem-label MuiSimpleTreeView-itemLabel web-blox-css-mui-10gad4h-Typography-body1">
              <a class="web-blox-css-tss-1vn5d1s-link" href={href(item.link)}>
                <div class="web-blox-css-tss-73uvx9-contentRow-contentRowInsideLink">
                  <span class="MuiTypography-root navTreeLabel web-blox-css-tss-13klvvf-Typography-smallLabel2-Typography-root-label-category MuiTypography-inherit web-blox-css-mui-1de74pe">{item.label}</span>
                </div>
              </a>
            </div>
          </div>
        </li>
      {/each}
    </ul>
  </div>
</div>
