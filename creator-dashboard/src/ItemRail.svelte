<script>
  // The catalog / Creator Store item menu (the hub's AssetSideNav): back link, the item's card with its actions, then
  // "Details" with Configure. Markup follows ExperienceRail, which was taken from the hub's rendered DOM.
  import { href } from './lib/router.svelte.js';
  import { mainUrl } from './lib/site.js';
  import Menu from './ui/Menu.svelte';
  let { item, icon, avatar } = $props();
  const back = href(`/dashboard/creations?activeTab=${avatar ? 'AvatarItems' : 'Model'}`);
  const configure = href(`/dashboard/creations/${avatar ? 'catalog' : 'store'}/${item.id}/configure`);
  const anchor = 'MuiTypography-root MuiTypography-inherit MuiLink-root web-blox-css-tss-qgkpeh-Link-colorPrimary-Link-root-root-root MuiLink-underlineNone web-blox-css-mui-ub1lrk';
  const parentContent = 'MuiTreeItem-content web-blox-css-tss-pc31r7-Typography-largeLabel2-Typography-largeLabel1-TreeItem-content-Typography-body2-treeParentItemContent MuiSimpleTreeView-itemContent';
  const itemContent = 'MuiTreeItem-content web-blox-css-tss-1ldp7io-Typography-largeLabel2-Typography-largeLabel1-TreeItem-content-Typography-body2-treeItemContent MuiSimpleTreeView-itemContent';
</script>

<div class="MuiGrid-root web-blox-css-tss-1qi4i9u-Grid-root-secondaryRail-experienceSecondaryRail web-blox-css-mui-rfnosa">
  <div class="MuiGrid-root web-blox-css-tss-183e6zd-Grid-root MuiGrid-container MuiGrid-item MuiGrid-direction-xs-column web-blox-css-mui-128emgq">
    <a class="{anchor} flex items-center gap-xsmall padding-y-small text-label-medium content-emphasis" href={back}>
      <span aria-hidden="true" class="icon icon-regular-chevron-large-left size-400"></span>{avatar ? 'Back to Avatar Items' : 'Back to Development Items'}
    </a>
    <ul class="MuiList-root web-blox-css-tss-329gto-fullWidth web-blox-css-mui-1uzmcsd">
      <li class="MuiListItem-container web-blox-css-mui-79elbk">
        <div class="MuiListItem-root MuiListItem-padding MuiListItem-secondaryAction web-blox-css-mui-imd2hn">
          <div class="MuiListItemAvatar-root web-blox-css-tss-1lagh8a-listItemAvatar web-blox-css-mui-a5kqs7">
            <div class="MuiAvatar-root web-blox-css-tss-dge8m-avatar MuiAvatar-rounded web-blox-css-tss-z3pqox-Avatar-rounded MuiAvatar-colorDefault web-blox-css-tss-xt058o-Typography-avatarLetter web-blox-css-mui-swptqz">
              {#if icon}<span class="web-blox-css-tss-1vsl1o8-container"><img class="web-blox-css-tss-fscy7s-img-completed" alt={item.name} src={icon}></span>{:else}{item.name.slice(0, 1).toUpperCase()}{/if}
            </div>
          </div>
          <div class="MuiListItemText-root web-blox-css-mui-1tsvksn">
            <span class="MuiTypography-root MuiTypography-body1 MuiListItemText-primary web-blox-css-tss-lq4fel-Typography-body1-overflowText web-blox-css-mui-3kd37e-Typography-body1" title={item.name}>{item.name}</span>
          </div>
        </div>
        <div class="MuiListItemSecondaryAction-root MuiListItemSecondaryAction-disableGutters web-blox-css-mui-1ezyabs">
          <Menu label="more" icon="icon-filled-three-dots-vertical" variant="Utility" items={[
            { label: 'Copy Asset ID', icon: 'icon-regular-two-stacked-squares', onclick: () => navigator.clipboard?.writeText(String(item.id)) },
            { label: 'Open on Ryzon', icon: 'icon-regular-arrow-up-right-from-square', onclick: () => window.open(mainUrl(`/catalog/${item.id}/`), '_blank', 'noopener') },
          ]} />
        </div>
      </li>
    </ul>
    <hr class="MuiDivider-root web-blox-css-tss-1x8edd3-Divider-root margin-y-[16px] MuiDivider-fullWidth web-blox-css-mui-t2tbpp">
  </div>
  <div class="MuiGrid-root web-blox-css-tss-183e6zd-Grid-root MuiGrid-container MuiGrid-item MuiGrid-direction-xs-column web-blox-css-mui-128emgq">
    <ul class="web-blox-css-tss-d6aj4r-TreeView-root-treeViewRoot MuiSimpleTreeView-root web-blox-css-mui-z2w8mv" role="tree" style="--TreeView-itemChildrenIndentation: 12px;">
      <li class="MuiTreeItem-root web-blox-css-tss-1exweos-TreeItem-root MuiSimpleTreeView-root web-blox-css-mui-105mfs8" role="treeitem" aria-expanded="true" aria-selected="false" style="--TreeView-itemDepth: 0;">
        <div class="{parentContent} Mui-expanded web-blox-css-mui-4fovw5">
          <div class="MuiTreeItem-iconContainer MuiSimpleTreeView-itemIconContainer web-blox-css-mui-1ag0joa"></div>
          <div class="MuiTreeItem-label MuiSimpleTreeView-itemLabel web-blox-css-mui-10gad4h-Typography-body1">
            <span class="MuiTypography-root web-blox-css-tss-1yrem7o-Typography-smallLabel2-Typography-colorPrimary-Typography-root MuiTypography-inherit web-blox-css-mui-1de74pe">Details</span>
          </div>
        </div>
        <ul class="MuiCollapse-root MuiCollapse-vertical MuiTreeItem-groupTransition web-blox-css-tss-atxppo-TreeItem-groupTransition MuiSimpleTreeView-itemGroupTransition MuiCollapse-entered web-blox-css-mui-1nlxn2v" role="group" style="min-height: 0px; height: auto;">
          <div class="MuiCollapse-wrapper MuiCollapse-vertical web-blox-css-mui-hboir5"><div class="MuiCollapse-wrapperInner MuiCollapse-vertical web-blox-css-mui-8atqhb">
            <li class="MuiTreeItem-root web-blox-css-tss-1exweos-TreeItem-root MuiSimpleTreeView-root web-blox-css-mui-105mfs8" role="treeitem" aria-selected="true" style="--TreeView-itemDepth: 1;">
              <div class="{itemContent} Mui-selected web-blox-css-mui-4fovw5">
                <div class="MuiTreeItem-iconContainer MuiSimpleTreeView-itemIconContainer web-blox-css-mui-1ag0joa"></div>
                <div class="MuiTreeItem-label MuiSimpleTreeView-itemLabel web-blox-css-mui-10gad4h-Typography-body1"><a class={anchor} href={configure}>Configure</a></div>
              </div>
            </li>
          </div></div>
        </ul>
      </li>
    </ul>
  </div>
</div>
