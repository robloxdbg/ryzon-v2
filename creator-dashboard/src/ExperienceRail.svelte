<script>
  // The experience menu: the game's card on top, then the collapsible groups of pages.
  import { href } from './lib/router.svelte.js';
  import { experienceNav } from './lib/nav.js';
  import { mainUrl } from './lib/site.js';
  import Menu from './ui/Menu.svelte';
  let { game, icon, page } = $props();
  const saved = JSON.parse(localStorage.getItem('ryzon-create-groups') ?? '{}');
  let open = $state(Object.fromEntries(experienceNav.filter(n => n.group).map(n => [n.group, saved[n.group] ?? true])));
  const flip = g => { open[g] = !open[g]; localStorage.setItem('ryzon-create-groups', JSON.stringify(open)); };
  const link = slug => href(`/dashboard/creations/experiences/${game.id}/${slug}`);
  const itemContent = 'MuiTreeItem-content web-blox-css-tss-1ldp7io-Typography-largeLabel2-Typography-largeLabel1-TreeItem-content-Typography-body2-treeItemContent MuiSimpleTreeView-itemContent';
  const parentContent = 'MuiTreeItem-content web-blox-css-tss-pc31r7-Typography-largeLabel2-Typography-largeLabel1-TreeItem-content-Typography-body2-treeParentItemContent MuiSimpleTreeView-itemContent';
  const anchor = 'MuiTypography-root MuiTypography-inherit MuiLink-root web-blox-css-tss-qgkpeh-Link-colorPrimary-Link-root-root-root MuiLink-underlineNone web-blox-css-mui-ub1lrk';
  const copy = text => navigator.clipboard?.writeText(String(text));
</script>

<div class="MuiGrid-root web-blox-css-tss-1qi4i9u-Grid-root-secondaryRail-experienceSecondaryRail web-blox-css-mui-rfnosa">
  <div class="MuiGrid-root web-blox-css-tss-183e6zd-Grid-root MuiGrid-container MuiGrid-item MuiGrid-direction-xs-column web-blox-css-mui-128emgq">
    <ul class="MuiList-root web-blox-css-tss-329gto-fullWidth web-blox-css-mui-1uzmcsd">
      <li class="MuiListItem-container web-blox-css-mui-79elbk">
        <div class="MuiListItem-root MuiListItem-padding MuiListItem-secondaryAction web-blox-css-mui-imd2hn">
          <div class="MuiListItemAvatar-root web-blox-css-tss-1lagh8a-listItemAvatar web-blox-css-mui-a5kqs7">
            <div class="MuiAvatar-root web-blox-css-tss-dge8m-avatar MuiAvatar-rounded web-blox-css-tss-z3pqox-Avatar-rounded MuiAvatar-colorDefault web-blox-css-tss-xt058o-Typography-avatarLetter web-blox-css-mui-swptqz">
              <span class="web-blox-css-tss-1vsl1o8-container"><img class="web-blox-css-tss-fscy7s-img-completed" alt="" src={icon ?? '/thumbs/default/game-icon.png'}></span>
            </div>
          </div>
          <div class="MuiListItemText-root web-blox-css-mui-1tsvksn">
            <span class="MuiTypography-root MuiTypography-body1 MuiListItemText-primary web-blox-css-tss-lq4fel-Typography-body1-overflowText web-blox-css-mui-3kd37e-Typography-body1" title={game.name}>{game.name}</span>
          </div>
        </div>
        <div class="MuiListItemSecondaryAction-root MuiListItemSecondaryAction-disableGutters web-blox-css-mui-1ezyabs">
          <Menu label="more" icon="icon-filled-three-dots-vertical" variant="Utility" items={[
            { label: 'View on Ryzon', icon: 'icon-regular-arrow-up-right-from-square', onclick: () => open_(mainUrl(`/games/${game.placeId}/`)) },
            { label: 'Copy Universe ID', icon: 'icon-regular-two-stacked-squares', onclick: () => copy(game.id) },
            { label: 'Copy Start Place ID', icon: 'icon-regular-two-stacked-squares', onclick: () => copy(game.placeId) },
          ]} />
        </div>
      </li>
    </ul>
    <hr class="MuiDivider-root web-blox-css-tss-1x8edd3-Divider-root margin-y-[16px] MuiDivider-fullWidth web-blox-css-mui-t2tbpp">
  </div>
  <div class="MuiGrid-root web-blox-css-tss-183e6zd-Grid-root MuiGrid-container MuiGrid-item MuiGrid-direction-xs-column web-blox-css-mui-128emgq">
    <ul class="web-blox-css-tss-d6aj4r-TreeView-root-treeViewRoot MuiSimpleTreeView-root web-blox-css-mui-z2w8mv" role="tree" style="--TreeView-itemChildrenIndentation: 12px;">
      {#each experienceNav as node}
        {#if node.group}
          <li class="MuiTreeItem-root web-blox-css-tss-1exweos-TreeItem-root MuiSimpleTreeView-root web-blox-css-mui-105mfs8" role="treeitem" aria-expanded={open[node.group]} aria-selected="false" style="--TreeView-itemDepth: 0;">
            <div class="{parentContent} {open[node.group] ? 'Mui-expanded' : ''} web-blox-css-mui-4fovw5" role="button" tabindex="0" onclick={() => flip(node.group)} onkeydown={e => (e.key === 'Enter' || e.key === ' ') && (e.preventDefault(), flip(node.group))}>
              <div class="MuiTreeItem-iconContainer MuiSimpleTreeView-itemIconContainer web-blox-css-mui-1ag0joa">
                <svg class="MuiSvgIcon-root MuiSvgIcon-colorDisabled MuiSvgIcon-fontSizeMedium web-blox-css-mui-1hdnob9" focusable="false" aria-hidden="true" viewBox="0 0 24 24" style={open[node.group] ? 'transform: rotate(180deg);' : ''}><path d="m8.71 11.71 2.59 2.59c.39.39 1.02.39 1.41 0l2.59-2.59c.63-.63.18-1.71-.71-1.71H9.41c-.89 0-1.33 1.08-.7 1.71"></path></svg>
              </div>
              <div class="MuiTreeItem-label MuiSimpleTreeView-itemLabel web-blox-css-mui-10gad4h-Typography-body1">
                <span class="MuiTypography-root web-blox-css-tss-1yrem7o-Typography-smallLabel2-Typography-colorPrimary-Typography-root MuiTypography-inherit web-blox-css-mui-1de74pe">{node.label}</span>
              </div>
            </div>
            {#if open[node.group]}
              <ul class="MuiCollapse-root MuiCollapse-vertical MuiTreeItem-groupTransition web-blox-css-tss-atxppo-TreeItem-groupTransition MuiSimpleTreeView-itemGroupTransition MuiCollapse-entered web-blox-css-mui-1nlxn2v" role="group" style="min-height: 0px; height: auto;">
                <div class="MuiCollapse-wrapper MuiCollapse-vertical web-blox-css-mui-hboir5"><div class="MuiCollapse-wrapperInner MuiCollapse-vertical web-blox-css-mui-8atqhb">
                  {#each node.items as item}
                    <li class="MuiTreeItem-root web-blox-css-tss-1exweos-TreeItem-root MuiSimpleTreeView-root web-blox-css-mui-105mfs8" role="treeitem" aria-selected={page === item.slug} style="--TreeView-itemDepth: 1;">
                      <div class="{itemContent} {page === item.slug ? 'Mui-selected' : ''} web-blox-css-mui-4fovw5">
                        <div class="MuiTreeItem-iconContainer MuiSimpleTreeView-itemIconContainer web-blox-css-mui-1ag0joa"></div>
                        <div class="MuiTreeItem-label MuiSimpleTreeView-itemLabel web-blox-css-mui-10gad4h-Typography-body1"><a class={anchor} href={link(item.slug)}>{item.label}</a></div>
                      </div>
                    </li>
                  {/each}
                </div></div>
              </ul>
            {/if}
          </li>
        {:else}
          <li class="MuiTreeItem-root web-blox-css-tss-1exweos-TreeItem-root MuiSimpleTreeView-root web-blox-css-mui-105mfs8" role="treeitem" aria-selected={page === node.slug} style="--TreeView-itemDepth: 0;">
            <div class="{parentContent} {page === node.slug ? 'Mui-selected' : ''} web-blox-css-mui-4fovw5">
              <div class="MuiTreeItem-iconContainer MuiSimpleTreeView-itemIconContainer web-blox-css-mui-1ag0joa"></div>
              <div class="MuiTreeItem-label MuiSimpleTreeView-itemLabel web-blox-css-mui-10gad4h-Typography-body1">
                <span class="MuiTypography-root width-full web-blox-css-tss-1yrem7o-Typography-smallLabel2-Typography-colorPrimary-Typography-root MuiTypography-inherit web-blox-css-mui-1de74pe"><a class={anchor} href={link(node.slug)}>{node.label}</a></span>
              </div>
            </div>
          </li>
        {/if}
      {/each}
    </ul>
  </div>
</div>

<script module>
  const open_ = url => window.open(url, '_blank', 'noopener');
</script>
