<script>
  // The rail's workspace switcher: the hub's trigger (avatar or group icon, name, chevron) opening its Foundation menu of
  // workspaces — you first with the "You" badge, then your groups, a gear on the current group, and "Create a group".
  // Class sets are the ones the hub's WorkspaceSwitcher, Menu, MenuItem, Badge and Avatar components compose.
  import { session } from './lib/session.svelte.js';
  import { workspace, setWorkspace } from './lib/workspace.svelte.js';
  import { go } from './lib/router.svelte.js';
  import { mainUrl } from './lib/site.js';
  import Avatar from './ui/Avatar.svelte';
  import Button from './ui/Button.svelte';
  import IconButton from './ui/IconButton.svelte';

  // icon: the hub's compact rail (the modal drawer on phones), where the switcher is just the avatar, centred.
  let { icon = false } = $props();
  let open = $state(false);
  let search = $state('');
  let root = $state();
  let trigger = $state();
  let pos = $state({ top: 0, left: 0 });
  // Like the hub's Radix popover (portalled, side bottom, align start, offset 4), placed against the viewport so the rail's scroll area doesn't clip it.
  const place = () => { const r = trigger.getBoundingClientRect(); pos = { top: r.bottom + 4, left: Math.max(8, r.left) }; };
  const outside = e => { if (open && root && !root.contains(e.target)) close(); };
  const close = () => { open = false; search = ''; };
  const onkey = e => { if (open && e.key === 'Escape') close(); };

  let current = $derived(session.groups.find(g => g.id === workspace.groupId) ?? null);
  let all = $derived([{ type: 'User', id: session.user?.id, name: session.user?.name }, ...session.groups.map(g => ({ type: 'Group', id: g.id, name: g.name }))]);
  let shown = $derived(search ? all.filter(w => (w.name ?? '').toLowerCase().includes(search.toLowerCase())) : all);
  const isCurrent = w => w.type === 'User' ? !workspace.groupId : w.id === workspace.groupId;

  function select(w) {
    if (isCurrent(w)) return close();
    close();
    setWorkspace(w.type === 'Group' ? w.id : null);
    go('/dashboard/creations');
  }

  const item = 'relative clip group/interactable focus-visible:outline-focus disabled:outline-none foundation-web-menu-item flex content-default text-truncate-split focus-visible:hover:outline-none cursor-pointer stroke-none bg-none text-align-x-left width-full [box-sizing:border-box] items-center text-body-medium min-height-1000 padding-left-none padding-right-[var(--size-250)] padding-y-small radius-medium';
</script>

<svelte:window onclick={outside} onkeydown={onkey} onresize={() => open && place()} />

{#snippet groupIcon(id, name, cls)}
  <span class="inline-flex shrink-0 [overflow:hidden] radius-xsmall bg-shift-200 {cls}">
    {#if session.groupIcons[id]}<img alt={name} class="size-full [object-fit:cover]" src={session.groupIcons[id]}>{/if}
  </span>
{/snippet}

<div class="width-full relative" bind:this={root}>
  <button type="button" aria-haspopup="dialog" aria-expanded={open} data-state={open ? 'open' : 'closed'} bind:this={trigger} onclick={() => { if (open) close(); else { place(); open = true; } }}
    class="group/interactable clip radius-medium relative flex height-[40px] min-height-[40px] max-height-[40px] items-center padding-y-none stroke-none bg-none content-inherit cursor-pointer text-align-x-left [transition:padding-left_200ms_var(--ease-standard-out)] focus-visible:[outline:2px_solid_var(--color-system-emphasis)] focus-visible:[outline-offset:-2px] {icon ? 'width-full min-width-[0px] padding-left-[0px] padding-right-[0px] justify-center' : 'width-full padding-right-[28px] padding-left-[var(--size-350)]'}">
    <span aria-hidden="true" class="pointer-events-none absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)]"></span>
    <div class="MuiGrid-root web-blox-css-tss-xwp51v-Grid-root-root web-blox-css-mui-rfnosa">
      {#if current}
        <div class="MuiAvatar-root web-blox-css-tss-111my5-avatar MuiAvatar-rounded MuiAvatar-colorDefault web-blox-css-mui-nuznfe" style="border-radius: 4px">
          {#if session.groupIcons[current.id]}<span class="web-blox-css-tss-1vsl1o8-container"><img class="web-blox-css-tss-fscy7s-img-completed" alt={current.name} src={session.groupIcons[current.id]}></span>{:else}{current.name.slice(0, 1).toUpperCase()}{/if}
        </div>
      {:else}
        <Avatar user={session.user} rail />
      {/if}
      {#if !icon}
      <div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root web-blox-css-mui-110jt61" style="overflow: hidden; display: flex; flex-direction: column">
        <span class="MuiTypography-root web-blox-css-tss-tjdxmo-Typography-smallLabel2-Typography-root-label MuiTypography-inherit MuiTypography-noWrap web-blox-css-mui-qyhwwe" title={current?.name ?? session.user?.name}>{current?.name ?? session.user?.name}</span>
      </div>
      {/if}
    </div>
    {#if !icon}<span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon {open ? 'icon-filled-chevron-small-up' : 'icon-filled-chevron-small-down'} size-[var(--icon-size-small)] content-emphasis pointer-events-none absolute right-[12px] top-[50%] [transform:translateY(-50%)]"></span>{/if}
  </button>

  {#if open}
    <div role="dialog" aria-label={current?.name ?? session.user?.name} class="outline-none foundation-web-portal-zindex" style="position: fixed; top: {pos.top}px; left: {pos.left}px">
      <div class="shrink-0" style="width: min(262px, calc(100vw - 16px))">
        <div role="menu" tabindex="-1" class="foundation-web-menu bg-surface-200 stroke-standard stroke-default shadow-transient-high radius-large padding-small [box-sizing:border-box] flex width-full min-height-0 flex-col clip " style="max-height: min(450px, calc(100vh - {pos.top + 8}px))">
          {#if all.length >= 10}
            <div class="flex shrink-0 items-center gap-small padding-bottom-small">
              <div class="grow-1 min-width-0">
                <div class="foundation-web-input relative flex items-center radius-medium height-800 padding-x-small text-body-small stroke-contrast-alpha stroke-standard bg-none">
                  <input class="width-full bg-none stroke-none content-emphasis text-body-small [outline:none]" aria-label="Search" placeholder="Search" bind:value={search} />
                </div>
              </div>
            </div>
          {/if}
          <div class="[scrollbar-color:grey_transparent] [scrollbar-width:thin] scroll-y min-height-0 grow-1">
            {#each shown as w (w.type + '-' + w.id)}
              {@const checked = isCurrent(w)}
              <div class="relative">
                <button type="button" role="menuitemcheckbox" aria-checked={checked} class={item} style="outline-offset: 0" onclick={() => select(w)}>
                  <div aria-hidden="true" data-testid="foundation-web-state-layer" class="absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none"></div>
                  <span aria-hidden="true" data-testid="foundation-web-menu-item-check" class="flex items-center justify-center shrink-0 width-700 height-500">
                    {#if checked}<span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon icon-regular-check size-[var(--icon-size-medium)] content-emphasis"></span>{/if}
                  </span>
                  <div data-testid="foundation-web-menu-item-row" class="flex grow-1 min-width-0 items-center gap-x-[var(--size-150)]">
                    <span data-testid="foundation-web-menu-leading" class="inline-flex shrink-0 items-center justify-center size-500">
                      {#if w.type === 'Group'}
                        {@render groupIcon(w.id, w.name, 'size-500')}
                      {:else}
                        <span class="foundation-web-avatar relative inline-flex items-center justify-center shrink-0 select-none radius-circle size-500">
                          <span class="foundation-web-avatar-visual relative flex size-full radius-circle">
                            <span class="relative radius-circle flex items-center justify-center {session.headshot ? '' : 'bg-shift-200'}" style="width:100%;height:100%;overflow:hidden">
                              {#if session.headshot}<img src={session.headshot} alt={w.name} style="width:100%;height:100%;object-fit:cover;object-position:center">{/if}
                            </span>
                          </span>
                        </span>
                      {/if}
                    </span>
                    <div class="grow-1 min-width-0 flex flex-col gap-y-xsmall">
                      <span class="foundation-web-menu-item-title min-width-0 text-no-wrap text-truncate-split content-emphasis">{w.name}</span>
                    </div>
                    {#if w.type === 'User'}
                      <div class="foundation-web-badge flex items-center select-none gap-[var(--size-150)] radius-circle height-400 width-[fit-content] padding-x-xsmall bg-shift-200 content-emphasis stroke-none shrink-0" data-testid="foundation-web-menu-trailing-badge">
                        <span class="text-no-wrap text-truncate-split text-caption-small padding-y-none padding-x-xxsmall content-emphasis">You</span>
                      </div>
                    {:else if checked}
                      <span aria-hidden="true" class="inline-flex size-800 shrink-0"></span>
                    {/if}
                  </div>
                </button>
                {#if checked && w.type === 'Group'}
                  <span class="absolute right-[var(--size-200)] top-[50%] [transform:translateY(-50%)]">
                    <IconButton icon="icon-regular-gear" label="Settings" size="Small" variant="Utility" onclick={e => { e.stopPropagation(); close(); location.href = mainUrl(`/communities/configure?id=${w.id}`); }} />
                  </span>
                {/if}
              </div>
            {/each}
            {#if search && !shown.length}
              <div class="padding-small text-body-small content-muted"><span>No results found. Try again.</span></div>
            {/if}
          </div>
          <div class="shrink-0 padding-top-small">
            <Button class="width-full" size="Small" variant="Standard" onclick={() => { close(); location.href = mainUrl('/communities/create'); }}>Create a group</Button>
          </div>
        </div>
      </div>
    </div>
  {/if}
</div>
