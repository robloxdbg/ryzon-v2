<script>
  // The Creator Hub frame: top bar, primary rail, secondary rail (creations or experience menu), scroll area and footer.
  // Markup and class names are the hub's own, taken from its rendered DOM.
  import { href, route } from './lib/router.svelte.js';
  import { mainUrl } from './lib/site.js';
  import { session } from './lib/session.svelte.js';
  import Avatar from './ui/Avatar.svelte';
  import WorkspaceSwitcher from './WorkspaceSwitcher.svelte';
  let { title = '', secondary, children } = $props();
  let hidden = $state(localStorage.getItem('ryzon-create-rail') === 'hidden');
  // Like the hub: below its lg breakpoint (1200px) the rails are not docked; the menu button opens them as a modal
  // drawer over a backdrop (MuiDrawer-modal), which closes on the backdrop, Escape, or moving to another page.
  const compactQuery = window.matchMedia('(max-width: 1199.95px)');
  let compact = $state(compactQuery.matches);
  let drawer = $state(false);
  $effect(() => {
    const change = e => { compact = e.matches; drawer = false; };
    compactQuery.addEventListener('change', change);
    return () => compactQuery.removeEventListener('change', change);
  });
  $effect(() => { route.path; drawer = false; });
  const toggle = () => {
    if (compact) { drawer = !drawer; return; }
    hidden = !hidden; localStorage.setItem('ryzon-create-rail', hidden ? 'hidden' : 'shown');
  };
  let onAnalytics = $derived(route.path.startsWith('/dashboard/analytics'));
  let onFinances = $derived(route.path.startsWith('/dashboard/transactions'));
  let account = $state(false);
  let accountRoot = $state();
  const outside = e => { if (account && accountRoot && !accountRoot.contains(e.target)) account = false; };
  const railLink = 'MuiButtonBase-root MuiButton-root web-blox-css-tss-kjw14g-Typography-buttonMedium-railItem-railItemNoHover MuiButton-text web-blox-css-tss-1hdmce7-Button-text MuiButton-textInherit MuiButton-sizeMedium MuiButton-textSizeMedium MuiButton-colorInherit MuiButton-root web-blox-css-tss-kjw14g-Typography-buttonMedium-railItem-railItemNoHover MuiButton-text web-blox-css-tss-1hdmce7-Button-text MuiButton-textInherit MuiButton-sizeMedium MuiButton-textSizeMedium MuiButton-colorInherit web-blox-css-mui-1clmvol-Typography-button';
  // The compact (icon) rail of the modal drawer: the hub's railItemLabels/railItemCaption classes, a caption under each icon.
  const railLinkSmall = railLink.replaceAll('web-blox-css-tss-kjw14g-Typography-buttonMedium-railItem-railItemNoHover', 'web-blox-css-tss-1qnm8dx-Typography-buttonMedium-railItem-railItemLabels-railItemCaption-railItemNoHover');
  const railLabelSmall = 'MuiTypography-root web-blox-css-tss-jjyszp-Typography-smallLabel2-Typography-root-label-labelTransition-labelHidden-labelInIconRow MuiTypography-inherit web-blox-css-mui-1de74pe';
  const railCaption = 'text-caption-small text-align-x-center text-truncate-end text-no-wrap web-blox-css-tss-rsj49r-caption-captionTransition';
  const muiIconButton = 'MuiButtonBase-root MuiIconButton-root web-blox-css-tss-18yk7yi-IconButton-root MuiIconButton-colorSecondary web-blox-css-tss-15358yi-IconButton-colorSecondary MuiIconButton-sizeMedium web-blox-css-mui-1h2q8ec';
</script>

<svelte:window onclick={outside} onkeydown={e => { if (e.key === 'Escape') drawer = false; }} />

{#snippet railText(label, small)}
  {#if small}
    <span class="web-blox-css-tss-1283320-Button-textContainer"><span class={railLabelSmall}>{label}</span><span aria-hidden="true" class={railCaption}>{label}</span></span>
  {:else}
    <span class="web-blox-css-tss-1283320-Button-textContainer"><span class="MuiTypography-root web-blox-css-tss-1hji7lw-Typography-smallLabel2-Typography-root-label-labelTransition MuiTypography-inherit web-blox-css-mui-1de74pe">{label}</span></span>
  {/if}
{/snippet}

{#snippet railItem(active, icon, label, link, small)}
  <div class="{small ? 'web-blox-css-tss-1y0a3do-railItemWrapper-railItemWrapperLabels-railItemWrapperCaption' : 'web-blox-css-tss-17uoli9-railItemWrapper'} {active ? 'bg-shift-200 hover:bg-shift-300 active:bg-shift-300 content-emphasis' : 'hover:bg-shift-200 active:bg-shift-300 content-default'}">
    <a class={small ? railLinkSmall : railLink} tabindex="0" href={link}>
      <span class="MuiButton-icon MuiButton-startIcon web-blox-css-tss-1dtmiv5-Button-startIcon-startIcon MuiButton-iconSizeMedium web-blox-css-mui-6xugel"><span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon {icon} size-[var(--icon-size-medium)]"></span></span>
      {@render railText(label, small)}
    </a>
  </div>
{/snippet}

<div class="MuiGrid-root web-blox-css-tss-fx5h99-Grid-root-container web-blox-css-mui-rfnosa">
  <div class="MuiGrid-root web-blox-css-tss-teh46y-Grid-root-header web-blox-css-mui-rfnosa">
    <div class="MuiGrid-root web-blox-css-tss-5zsjs6-Grid-root-container web-blox-css-mui-rfnosa">
      <div class="MuiGrid-root web-blox-css-tss-1pkvqxa-Grid-root-title web-blox-css-mui-rfnosa">
        <button class={muiIconButton} tabindex="0" type="button" aria-label="menu" onclick={toggle}>
          {#if compact}
            <svg class="MuiSvgIcon-root MuiSvgIcon-fontSizeMedium web-blox-css-mui-12kqpzp" focusable="false" aria-hidden="true" viewBox="0 0 24 24"><path d="M3 18h18v-2H3zm0-5h18v-2H3zm0-7v2h18V6z"></path></svg>
          {:else}
            <svg class="MuiSvgIcon-root MuiSvgIcon-fontSizeMedium web-blox-css-mui-12kqpzp" focusable="false" aria-hidden="true" viewBox="0 0 24 24" style={hidden ? 'transform: scaleX(-1);' : ''}><path d="M3 18h13v-2H3zm0-5h10v-2H3zm0-7v2h13V6zm18 9.59L17.42 12 21 8.41 19.59 7l-5 5 5 5z"></path></svg>
          {/if}
        </button>
        <span class="MuiTypography-root web-blox-css-tss-70egxs-Typography-h3-Typography-root MuiTypography-inherit web-blox-css-mui-1de74pe">
          <div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root MuiGrid-container web-blox-css-mui-1rr0jkq"><h1 class="text-heading-large margin-none">{title}</h1></div>
        </span>
      </div>
      <div class="MuiGrid-root web-blox-css-tss-eq21un-Grid-root-subItem web-blox-css-mui-rfnosa">
        <div class="flex justify-center items-center min-width-1900 min-height-1200 relative" bind:this={accountRoot}>
          <button type="button" aria-haspopup="dialog" aria-expanded={account} onclick={() => account = !account}
            class="foundation-web-button relative clip group/interactable focus-visible:outline-focus disabled:outline-none cursor-pointer relative flex items-center justify-center stroke-none padding-y-none select-none radius-medium text-label-large height-1200 padding-x-medium bg-action-subtle content-action-standard" style="text-decoration: none;">
            <div aria-hidden="true" data-testid="foundation-web-state-layer" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none"></div>
            <span class="flex items-center min-width-0 gap-small"><span class="padding-y-xsmall text-truncate-end text-no-wrap"><Avatar user={session.user} /></span></span>
          </button>
          {#if account}
            <div role="dialog" class="absolute radius-large bg-surface-100 stroke-muted stroke-standard shadow-transient-high padding-medium flex flex-col gap-small foundation-web-portal-zindex" style="right:0;top:calc(100% + 8px);min-width:240px">
              <div class="flex items-center gap-small padding-bottom-small">
                <Avatar user={session.user} />
                <div class="flex flex-col min-width-0">
                  <span class="text-title-medium content-emphasis text-truncate-end">{session.user?.displayName}</span>
                  <span class="text-body-small content-default text-truncate-end">@{session.user?.name}</span>
                </div>
              </div>
              <a class="text-body-medium content-emphasis padding-y-xsmall" href={mainUrl(`/users/${session.user?.id}/profile`)}>View profile</a>
              <a class="text-body-medium content-emphasis padding-y-xsmall" href={mainUrl('/home')}>Back to Ryzon</a>
            </div>
          {/if}
        </div>
      </div>
    </div>
  </div>
  <div class="MuiGrid-root web-blox-css-tss-rayexu-Grid-root-container web-blox-css-mui-rfnosa">
    {#if compact && drawer}
      <div role="presentation" class="MuiDrawer-root web-blox-css-tss-5kj3cx-Drawer-root MuiDrawer-modal MuiModal-root web-blox-css-mui-y28f86">
        <!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -->
        <div aria-hidden="true" class="MuiBackdrop-root MuiModal-backdrop web-blox-css-mui-919eu4" style="opacity: 1; transition: opacity 225ms cubic-bezier(0.4, 0, 0.2, 1);" onclick={() => drawer = false}></div>
        <div class="MuiPaper-root web-blox-css-tss-1rbsorm-drawerPaper MuiPaper-elevation MuiPaper-elevation16 MuiDrawer-paper MuiDrawer-paperAnchorLeft web-blox-css-mui-gvqg33" tabindex="-1">
          {@render rails(true)}
        </div>
      </div>
    {:else if !compact && !hidden}
      <div class="MuiDrawer-root web-blox-css-tss-5kj3cx-Drawer-root MuiDrawer-docked web-blox-css-tss-153pc9n-docked web-blox-css-mui-1tu59u4">
        <div class="MuiPaper-root web-blox-css-tss-1rbsorm-drawerPaper MuiPaper-elevation MuiPaper-elevation0 MuiDrawer-paper MuiDrawer-paperAnchorLeft MuiDrawer-paperAnchorDockedLeft web-blox-css-mui-fsm09i">
          {@render rails(false)}
        </div>
      </div>
    {/if}
  </div>
  {#snippet rails(small)}
          <div class="MuiGrid-root web-blox-css-tss-1opofp4-Grid-root-rails web-blox-css-mui-rfnosa">
            <div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root web-blox-css-mui-rfnosa">
              <div class="MuiGrid-root {small ? 'web-blox-css-tss-d0srv3-Grid-root-railContainer-railContainerSticky-railContainerTransition-railContainerIconOnly-railContainerLabeledCollapse-railContainerLabels' : 'web-blox-css-tss-ephhve-Grid-root-scroll-railContainer-railContainerTransition'} web-blox-css-mui-rfnosa">
                {#if small}
                  <div style="align-self: center; width: var(--size-1400);"><WorkspaceSwitcher icon /></div>
                {:else}
                  <WorkspaceSwitcher />
                {/if}
                {@render railItem(!onAnalytics && !onFinances, onAnalytics || onFinances ? 'icon-regular-folder' : 'icon-filled-folder', 'Creations', href('/dashboard/creations'), small)}
                {@render railItem(onAnalytics, onAnalytics ? 'icon-filled-chart-three-vertical-bars' : 'icon-regular-chart-three-vertical-bars', 'Analytics', href('/dashboard/analytics'), small)}
                {@render railItem(onFinances, onFinances ? 'icon-filled-circle-dollar-sign' : 'icon-regular-circle-dollar-sign', 'Finances', href('/dashboard/transactions'), small)}
                <div class="hover:bg-shift-200 active:bg-shift-300 content-default {small ? 'web-blox-css-tss-fo0ihs-railItemWrapper-railItemWrapperLabels-railItemWrapperCaption-railItemBottom' : 'web-blox-css-tss-11nj47j-railItemWrapper-railItemBottom'}">
                  <a class={small ? railLinkSmall : railLink} tabindex="0" href={mainUrl('/home')}>
                    <span class="MuiButton-icon MuiButton-startIcon web-blox-css-tss-1dtmiv5-Button-startIcon-startIcon MuiButton-iconSizeMedium web-blox-css-mui-6xugel"><img alt="" src="/_h/create-brand/system-mark-white.png" style="width: 24px; height: 24px; display: block;"></span>
                    {@render railText('Ryzon', small)}
                  </a>
                </div>
                {#if !small}
                <div class="web-blox-css-tss-17uoli9-railItemWrapper hover:bg-shift-200 active:bg-shift-300 content-default">
                  <button class={railLink} tabindex="0" type="button" onclick={toggle}>
                    <span class="MuiButton-icon MuiButton-startIcon web-blox-css-tss-1dtmiv5-Button-startIcon-startIcon MuiButton-iconSizeMedium web-blox-css-mui-6xugel"><span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon icon-filled-sidebar size-[var(--icon-size-medium)]"></span></span>
                    <span class="web-blox-css-tss-1283320-Button-textContainer"><span class="MuiTypography-root web-blox-css-tss-1hji7lw-Typography-smallLabel2-Typography-root-label-labelTransition MuiTypography-inherit web-blox-css-mui-1de74pe">Hide sidebar</span></span>
                  </button>
                </div>
                {/if}
              </div>
            </div>
            {@render secondary?.()}
          </div>
  {/snippet}
  <div class="MuiGrid-root web-blox-css-tss-1q4jvbw-Grid-root-root-scroll web-blox-css-mui-rfnosa" id="applayout-scroll-container">
      <div class="MuiGrid-root web-blox-css-tss-1enerw4-Grid-root-content web-blox-css-mui-rfnosa" id="creator-hub-main-content">
        <div class="width-full height-full">{@render children?.()}</div>
      </div>
      <div class="MuiGrid-root web-blox-css-tss-1vldyil-Grid-root-root MuiGrid-container web-blox-css-mui-1cn3yto">
        <div class="MuiGrid-root web-blox-css-tss-hfzkng-Grid-root-container MuiGrid-container web-blox-css-mui-1d3bbye">
          <div class="MuiGrid-root web-blox-css-tss-1xxjdvu-Grid-root-companyInfo web-blox-css-mui-rfnosa">
            <span class="MuiTypography-root web-blox-css-tss-19cr4ba-Typography-footer-Typography-colorSecondary-Typography-root-copyright MuiTypography-inherit web-blox-css-mui-1de74pe">©{new Date().getFullYear()} Ryzon. All rights reserved.</span>
            <div class="MuiGrid-root web-blox-css-tss-8h7h1s-Grid-root-links web-blox-css-mui-rfnosa">
              {#each [['Terms', '/info/terms'], ['Privacy', '/info/privacy'], ['Support', '/help/']] as [label, path], i}
                {#if i > 0}<span class="MuiTypography-root web-blox-css-tss-1hzc3ve-Typography-footer-Typography-colorSecondary-Typography-root-separator MuiTypography-inherit web-blox-css-mui-1de74pe">·</span>{/if}
                <a class="MuiTypography-root MuiTypography-inherit MuiLink-root web-blox-css-tss-quks9y-Link-colorInherit-Link-root MuiLink-underlineHover web-blox-css-mui-1iptdx1" href={mainUrl(path)}><span class="MuiTypography-root web-blox-css-tss-uarcuy-Typography-footer-Typography-colorSecondary-Typography-root MuiTypography-inherit web-blox-css-mui-1de74pe">{label}</span></a>
              {/each}
            </div>
          </div>
        </div>
      </div>
    </div>
</div>
