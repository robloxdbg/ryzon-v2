<script>
  import { href } from './lib/router.svelte.js';
  let { tab = 'Experiences' } = $props();
  const items = [
    { id: 'Place', tab: 'Experiences', label: 'Experiences', link: '/dashboard/creations' },
    { id: 'TShirt', tab: 'AvatarItems', label: 'Avatar items', link: '/dashboard/creations?activeTab=AvatarItems' },
    { id: 'Decal', tab: 'Model', label: 'Development items', link: '/dashboard/creations?activeTab=Model' },
  ];
</script>

<div class="MuiGrid-root web-blox-css-tss-1w3nr7-Grid-root-secondaryRail web-blox-css-mui-rfnosa">
  <div class="MuiGrid-root web-blox-css-tss-pmokqh-Grid-root-container web-blox-css-mui-rfnosa">
    <div class="MuiGrid-root web-blox-css-tss-kov3du-Grid-root-headerContainer web-blox-css-mui-rfnosa">
      <span class="MuiTypography-root web-blox-css-tss-vyj783-Typography-largeLabel2-Typography-root-header MuiTypography-inherit web-blox-css-mui-1de74pe"><span class="web-blox-css-tss-1nap7kd-headerText">Creations</span></span>
    </div>
    <hr class="MuiDivider-root web-blox-css-tss-tg0k45-Divider-root-divider MuiDivider-fullWidth web-blox-css-mui-t2tbpp">
    <ul class="web-blox-css-tss-1ipza5a-TreeView-root-root MuiSimpleTreeView-root web-blox-css-mui-z2w8mv" role="tree" style="--TreeView-itemChildrenIndentation: 12px;">
      {#each items as item}
        <li class="MuiTreeItem-root web-blox-css-tss-1exweos-TreeItem-root MuiSimpleTreeView-root web-blox-css-mui-105mfs8" role="treeitem" aria-selected={tab === item.tab} id="creation-{item.id}" style="--TreeView-itemDepth: 0;">
          <div class="MuiTreeItem-content web-blox-css-tss-1s01nad-Typography-largeLabel2-Typography-largeLabel1-TreeItem-content MuiSimpleTreeView-itemContent {tab === item.tab ? 'Mui-selected' : ''} web-blox-css-mui-4fovw5">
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
