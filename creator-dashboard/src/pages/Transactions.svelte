<script>
  // Finances > Transactions, rebuilt from the Creator Hub's own page (its rendered DOM and classes): the transaction
  // tabs, the player-transactions banner, the date range picker and export, then the Virtual tab's sales table
  // (Date issued, From, Type, Status, Amount) with Rows per page. Sales come from /creator-hub/api/transactions; a sale
  // is Pending while its Robux are held and Paid once released.
  import { api, assetThumbs } from '../lib/api.js';
  import { mainUrl } from '../lib/site.js';
  import { workspace } from '../lib/workspace.svelte.js';

  const tabs = ['Virtual', 'Creator Store', 'Paid Access in Local Currency', 'Audience reach'];
  let tab = $state('Virtual');
  let tabEls = $state([]);
  let indicator = $derived.by(() => { const el = tabEls[tabs.indexOf(tab)]; return el ? `left: ${el.offsetLeft}px; width: ${el.offsetWidth}px;` : 'left: 0px; width: 0px;'; });
  let measured = $state(0);
  $effect(() => { const r = () => measured++; addEventListener('resize', r); return () => removeEventListener('resize', r); });

  let banner = $state(true);

  // Dates: the range is whole local days, the last 30 by default (today included).
  const day = d => new Date(d.getFullYear(), d.getMonth(), d.getDate());
  const today = day(new Date());
  const addDays = (d, n) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n);
  const same = (a, b) => a && b && a.getTime() === b.getTime();
  const lastDays = n => ({ start: addDays(today, -(n - 1)), end: today });
  let range = $state(lastDays(30));
  const short = d => `${d.getMonth() + 1}/${d.getDate()}/${d.getFullYear()}`;
  const padded = d => `${String(d.getMonth() + 1).padStart(2, '0')}/${String(d.getDate()).padStart(2, '0')}/${d.getFullYear()}`;

  // Sales
  let rows = $state(null);
  let next = $state(null);
  let error = $state('');
  let perPage = $state(10);
  let page = $state(0);
  let thumbs = $state({});
  let heads = $state({});

  async function fetchPage(cursor) {
    const start = range.start.getTime(), end = addDays(range.end, 1).getTime() - 1;
    return api(`/creator-hub/api/transactions?limit=100&startTimeMillis=${start}&endTimeMillis=${end}${cursor ? `&cursor=${cursor}` : ''}`);
  }
  async function load() {
    rows = null; error = ''; page = 0;
    try { const r = await fetchPage(null); rows = r.transactions; next = r.nextCursor; }
    catch (e) { error = e.message; rows = []; }
  }
  $effect(() => { range.start; range.end; workspace.groupId; load(); });
  // Fetch further records once the shown page runs past what is loaded.
  $effect(() => {
    if (rows && next && (page + 1) * perPage >= rows.length)
      fetchPage(next).then(r => { rows = [...rows, ...r.transactions]; next = r.nextCursor; }).catch(() => {});
  });

  let shown = $derived(rows ? rows.slice(page * perPage, (page + 1) * perPage) : []);
  $effect(() => {
    const items = shown.filter(r => r.item && !r.item.bundle).map(r => r.item.id).filter(id => !(id in thumbs));
    if (items.length) assetThumbs(items).then(t => thumbs = { ...thumbs, ...Object.fromEntries(items.map(id => [id, t[id] ?? null])) });
    const users = [...new Set(shown.map(r => r.counterParty.id))].filter(id => !(id in heads));
    if (users.length) api(`/_h/thumbnails/v1/users/avatar-headshot?userIds=${users.join(',')}&size=150x150&format=Png&isCircular=false`)
      .then(r => { const m = Object.fromEntries((r?.data ?? []).map(x => [x.targetId, x.imageUrl ?? null])); heads = { ...heads, ...Object.fromEntries(users.map(id => [id, m[id] ?? null])) }; })
      .catch(() => heads = { ...heads, ...Object.fromEntries(users.map(id => [id, null])) });
  });

  const dateText = d => new Date(d).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' });
  const timeText = d => new Date(d).toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' });
  const status = r => (r.holdStatus ?? '').toLowerCase() === 'released' || (r.holdStatus ?? '').toLowerCase() === 'settled' ? 'paid' : ['cancelled', 'canceled'].includes((r.holdStatus ?? '').toLowerCase()) ? 'refunded' : 'pending';

  function exportCsv() {
    const q = v => `"${String(v).replaceAll('"', '""')}"`;
    const lines = [['Date issued', 'From', 'Type', 'Item', 'Status', 'Amount'].join(',')];
    for (const r of rows ?? []) lines.push([new Date(r.createdTime).toISOString(), r.counterParty.name, 'Item Sale', r.item?.name ?? '', { paid: 'Paid', pending: 'Pending', refunded: 'Refunded' }[status(r)], r.amount].map(q).join(','));
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([lines.join('\n')], { type: 'text/csv' }));
    a.download = `transactions_${padded(range.start).replaceAll('/', '-')}_${padded(range.end).replaceAll('/', '-')}.csv`;
    a.click(); URL.revokeObjectURL(a.href);
  }

  // Popovers (the hub's Radix popovers: fixed under their trigger, closed by Escape or a click outside)
  let picker = $state(null);       // { right, top } while the date picker is open
  let rpp = $state(null);          // { left, top, width } while the Rows per page list is open
  let hover = $state(null);        // the highlighted option (the chosen one when the list opens)
  let dateBtn = $state(), rppBtn = $state(), pickerEl = $state(), rppEl = $state();
  function place() {
    if (picker && dateBtn) { const r = dateBtn.getBoundingClientRect(); picker = { right: innerWidth - r.right, top: r.bottom + 4 }; }
    if (rpp && rppBtn) { const r = rppBtn.getBoundingClientRect(); rpp = { left: r.left, top: r.bottom, width: r.width }; }
  }
  const outside = e => {
    if (picker && !pickerEl?.contains(e.target) && !dateBtn?.contains(e.target)) picker = null;
    if (rpp && !rppEl?.contains(e.target) && !rppBtn?.contains(e.target)) rpp = null;
  };
  const key = e => { if (e.key === 'Escape') { picker = null; rpp = null; } };

  // Date picker: two months, the right one ending at the range's end month; days after today can't be picked.
  let draft = $state({ start: null, end: null });
  let shownMonth = $state(new Date(today.getFullYear(), today.getMonth(), 1));
  function openPicker() {
    if (picker) { picker = null; return; }
    draft = { start: range.start, end: range.end };
    shownMonth = new Date(range.end.getFullYear(), range.end.getMonth(), 1);
    picker = { right: 0, top: 0 }; place();
  }
  const months = $derived([new Date(shownMonth.getFullYear(), shownMonth.getMonth() - 1, 1), shownMonth]);
  const atLatest = $derived(shownMonth.getFullYear() === today.getFullYear() && shownMonth.getMonth() === today.getMonth());
  function weeks(m) {
    const first = new Date(m.getFullYear(), m.getMonth(), 1), last = new Date(m.getFullYear(), m.getMonth() + 1, 0);
    const lead = first.getDay(), count = Math.ceil((lead + last.getDate()) / 7) * 7;
    const cells = Array.from({ length: count }, (_, i) => addDays(first, i - lead));
    return Array.from({ length: count / 7 }, (_, w) => cells.slice(w * 7, w * 7 + 7));
  }
  function pick(d) {
    if (!draft.start || draft.end) draft = { start: d, end: null };
    else if (d < draft.start) draft = { start: d, end: draft.start };
    else draft = { start: draft.start, end: d };
  }
  function strip(d, m) {
    const { start, end } = draft;
    if (!start || !end || same(start, end)) return null;
    if (same(d, start)) return 'inset: 0px 0px 0px 50%;';
    if (same(d, end)) return 'inset: 0px 50% 0px 0px;';
    if (d < start || d > end) return null;
    const left = d.getDay() === 0 || d.getDate() === 1, right = d.getDay() === 6 || d.getDate() === new Date(m.getFullYear(), m.getMonth() + 1, 0).getDate();
    return 'inset: 0px;' + (left && right ? ' border-radius: 9999px;' : left ? ' border-radius: 9999px 0px 0px 9999px;' : right ? ' border-radius: 0px 9999px 9999px 0px;' : '');
  }
  const presets = [['Last 7 days', 7], ['Last 30 days', 30], ['Last 90 days', 90]];
  function apply() { if (draft.start) range = { start: draft.start, end: draft.end ?? draft.start }; picker = null; }
  const monthName = m => m.toLocaleDateString('en-US', { month: 'long', year: 'numeric' });
  const label = d => d.toLocaleDateString('en-US', { month: 'long', day: 'numeric', year: 'numeric' });
  const dateKey = d => `${d.getFullYear()}-${d.getMonth()}-${d.getDate()}`;
  const SL = 'absolute inset-[0] transition-colors group-hover/interactable:bg-[var(--color-state-hover)] group-active/interactable:bg-[var(--color-state-press)] group-disabled/interactable:bg-none';
  const iconButton = 'foundation-web-icon-button relative clip group/interactable focus-visible:outline-focus disabled:outline-none cursor-pointer relative flex items-center justify-center padding-none stroke-none select-none size-800 radius-medium bg-action-link';
  const iconButtonOff = 'foundation-web-icon-button opacity-[0.5] relative flex items-center justify-center padding-none stroke-none select-none size-800 radius-medium bg-action-link';
  const button = 'foundation-web-button relative clip group/interactable focus-visible:outline-focus disabled:outline-none cursor-pointer relative flex items-center justify-center stroke-none padding-y-none select-none radius-medium text-label-medium height-1000 padding-x-medium';
  const link = 'foundation-web-link inline-flex items-center gap-xsmall content-emphasis no-underline motion-safe:transition-opacity hover:cursor-pointer hover:[opacity:0.8] radius-xsmall focus-visible:[outline-style:solid] focus-visible:[outline-width:var(--stroke-standard)] focus-visible:[outline-color:var(--color-system-emphasis)]';
  const cell = 'foundation-web-table-cell foundation-web-table-row-divider height-1500 padding-x-xlarge text-body-medium content-default padding-y-large';
  const brokenImage = 'M19 3H5c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2m0 16H5v-4.58l.99.99 4-4 4 4 4-3.99L19 12.43zm0-9.41-1.01-1.01-4 4.01-4-4-4 4-.99-1V5h14z';
</script>

<svelte:window onclick={outside} onkeydown={key} onresize={place} />
<svelte:document onscrollcapture={place} />

{#snippet thumb(url, shape)}
  <span class="shrink-0 clip bg-shift-200 size-800 {shape}">
    <div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root MuiGrid-container MuiGrid-item MuiGrid-grid-XSmall-12 web-blox-css-mui-i5s64x">
      <div class="web-blox-css-tss-hgdf60-imageContainer">
        {#if url}<img class="web-blox-css-tss-1d36bcf-image" alt="" src={url}>
        {:else}
          <div class="web-blox-css-tss-wvwe17-imageWrapper">
            {#if url === undefined}<span class="MuiSkeleton-root web-blox-css-tss-r5mnnh-Skeleton-root-skeleton MuiSkeleton-rectangular web-blox-css-tss-vih37j-Skeleton-rectangular MuiSkeleton-wave web-blox-css-tss-190muag-Skeleton-wave web-blox-css-mui-78e9of"></span>
            {:else}<div class="MuiGrid-root web-blox-css-tss-1id35oa-Grid-root-imageStatusContainer MuiGrid-container web-blox-css-mui-tzs92q"><svg class="MuiSvgIcon-root MuiSvgIcon-colorSecondary MuiSvgIcon-fontSizeLarge web-blox-css-mui-1mbxtn9" focusable="false" aria-hidden="true" viewBox="0 0 24 24" data-testid="BrokenImageOutlinedIcon"><path d={brokenImage}></path></svg></div>{/if}
          </div>
        {/if}
      </div>
    </div>
  </span>
{/snippet}

<div class="MuiGrid-root web-blox-css-tss-183e6zd-Grid-root MuiGrid-container MuiGrid-spacing-xs-6 MuiGrid-direction-xs-column web-blox-css-mui-1m0w15o">
  <div class="MuiGrid-root web-blox-css-tss-229323-Grid-root-tabContainer MuiGrid-item web-blox-css-mui-1wxaqej">
    <div class="MuiTabs-root web-blox-css-tss-vqxu4l-Tabs-root web-blox-css-mui-1yxnrq4" data-testid="transactionTabsTestId">
      <div class="MuiTabs-scroller MuiTabs-hideScrollbar MuiTabs-scrollableX web-blox-css-mui-12qnib" style="margin-bottom: 0px;">
        <div class="MuiTabs-flexContainer web-blox-css-mui-k008qs" role="tablist">
          {#each tabs as t, i}
            <button bind:this={tabEls[i]} class="MuiButtonBase-root MuiTab-root web-blox-css-tss-teza0c-Typography-body1 MuiTab-textColorInherit {tab === t ? 'Mui-selected' : ''} web-blox-css-mui-1fihns4-Typography-button" tabindex={tab === t ? 0 : -1} type="button" role="tab" aria-selected={tab === t} onclick={() => tab = t}>
              <div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root MuiGrid-container MuiGrid-spacing-xs-1 MuiGrid-wrap-xs-nowrap web-blox-css-mui-dnlu2b"><div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root MuiGrid-item web-blox-css-mui-1wxaqej">{t}</div></div>
            </button>
          {/each}
          <button class="MuiButtonBase-root MuiTab-root web-blox-css-tss-teza0c-Typography-body1 MuiTab-textColorInherit web-blox-css-mui-1fihns4-Typography-button" tabindex="-1" type="button" role="tab" aria-selected="false" onclick={() => window.open(mainUrl('/transactions'), '_blank', 'noopener')}>
            <div class="MuiGrid-root web-blox-css-tss-1guy3p3-Grid-root-tabWithIcon MuiGrid-container MuiGrid-spacing-xs-1 MuiGrid-wrap-xs-nowrap web-blox-css-mui-dnlu2b">
              <div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root MuiGrid-item web-blox-css-mui-1wxaqej">Other Transactions</div>
              <div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root MuiGrid-item web-blox-css-mui-1wxaqej"><svg class="MuiSvgIcon-root MuiSvgIcon-fontSizeSmall web-blox-css-mui-f9vsc8" focusable="false" aria-hidden="true" viewBox="0 0 24 24" data-testid="LaunchIcon"><path d="M19 19H5V5h7V3H5c-1.11 0-2 .9-2 2v14c0 1.1.89 2 2 2h14c1.1 0 2-.9 2-2v-7h-2zM14 3v2h3.59l-9.83 9.83 1.41 1.41L19 6.41V10h2V3z"></path></svg></div>
            </div>
          </button>
        </div>
        {#key measured}<span class="MuiTabs-indicator web-blox-css-tss-5dwz2c-Tabs-indicator web-blox-css-mui-ag5ljt" style={indicator}></span>{/key}
      </div>
    </div>
    <hr class="MuiDivider-root web-blox-css-tss-1x8edd3-Divider-root MuiDivider-fullWidth web-blox-css-mui-t2tbpp">
  </div>
  <div class="MuiGrid-root web-blox-css-tss-229323-Grid-root-tabContainer MuiGrid-item web-blox-css-mui-1wxaqej">
    <div class="flex flex-col gap-xxlarge" data-testid="virtual-transactions-id">
      {#if banner}
        <div role="status" class="foundation-web-feedback-banner flex flex-col gap-small radius-medium padding-large stroke-standard bg-shift-100 stroke-default bg-none !stroke-system-emphasis" data-testid="virtual-transactions-banner-id">
          <div class="flex width-full gap-medium items-center wrap">
            <div class="flex grow-1 items-center gap-xsmall wrap basis-0 min-width-[min(200px,100%)]">
              <div class="flex min-width-0 gap-xsmall items-center wrap width-full">
                <div class="flex items-center gap-xsmall wrap">
                  <div class="flex items-center gap-medium grow-1 basis-0 min-width-[min(200px,100%)]">
                    <span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon icon-filled-circle-i size-[var(--icon-size-large)] shrink-0" style="color: var(--inverse-system-emphasis);"></span>
                    <span class="text-label-medium text-wrap content-emphasis [overflow-wrap:anywhere] block padding-y-xsmall min-width-0 grow-1 basis-0">Looking for your player transactions?</span>
                  </div>
                </div>
                <span class="text-body-medium text-wrap content-default block min-width-0 max-width-full [overflow-wrap:anywhere]"><a href={mainUrl('/transactions')} target="_blank" rel="noopener noreferrer" class={link}><span style="display: contents;">Click here</span></a></span>
              </div>
            </div>
            <div class="flex items-center justify-end gap-small wrap shrink-0 max-width-full margin-left-auto">
              <button type="button" class="foundation-web-close-affordance flex stroke-none bg-none cursor-pointer relative clip group/interactable focus-visible:outline-focus disabled:outline-none bg-action-link padding-xsmall radius-circle content-emphasis" aria-label="Dismiss banner" onclick={() => banner = false}>
                <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div>
                <span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon icon-regular-x size-[var(--icon-size-small)]"></span>
              </button>
            </div>
          </div>
        </div>
      {/if}
      <div class="flex items-center justify-end gap-large">
        <button bind:this={dateBtn} type="button" aria-label="Date range" data-testid="virtual-date-range-id" aria-haspopup="dialog" aria-expanded={!!picker} data-state={picker ? 'open' : 'closed'} onclick={openPicker}
          class="{button} bg-action-standard content-action-standard !bg-none stroke-standard stroke-emphasis" style="text-decoration: none;">
          <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div>
          <span class="flex items-center min-width-0 gap-small"><span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon icon-regular-calendar size-[var(--icon-size-medium)]"></span><span class="padding-y-xsmall text-truncate-end text-no-wrap">{short(range.start)} - {short(range.end)}</span></span>
        </button>
        <span data-state="closed" class="">
          <button type="button" aria-label="Export" class="foundation-web-icon-button relative clip group/interactable focus-visible:outline-focus disabled:outline-none cursor-pointer relative flex items-center justify-center padding-none stroke-none select-none size-1000 radius-medium bg-action-link" onclick={exportCsv} disabled={tab !== 'Virtual' || !rows?.length}>
            <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div>
            <span class="icon icon-regular-arrow-down-to-line size-600 content-emphasis"></span>
          </button>
        </span>
      </div>

      {#if tab !== 'Virtual' || (rows && rows.length === 0) || error}
        <div class="MuiPaper-root MuiPaper-elevation MuiPaper-rounded MuiPaper-elevation1 MuiCard-root web-blox-css-tss-1a3av96-Card-root-noResultsContainer web-blox-css-mui-1xb8tpm">
          <div class="MuiCardContent-root web-blox-css-mui-1qw96cp">
            <div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root MuiGrid-container web-blox-css-mui-tzs92q">
              <div class="MuiGrid-root web-blox-css-tss-spvy06-Grid-root MuiGrid-item web-blox-css-mui-1wxaqej">
                <span class="MuiTypography-root web-blox-css-tss-1yzo5g8-Typography-body2-Typography-root MuiTypography-inherit web-blox-css-mui-1de74pe">{error && tab === 'Virtual' ? 'Something went wrong loading your transactions. Please try again.' : 'No Results'}</span>
              </div>
            </div>
          </div>
        </div>
      {:else}
        <div class="width-full radius-medium clip stroke-standard stroke-default">
          <div class="pxW1OG_scrollX">
            <div class="width-full bg-surface-100">
              <table class="foundation-web-table width-full content-default">
                <thead class="foundation-web-table-header">
                  <tr class="foundation-web-table-row">
                    {#each ['Date issued', 'From', 'Type', 'Status', 'Amount'] as h}
                      <th scope="col" class="foundation-web-table-header-cell foundation-web-table-header-cell-divider padding-y-medium padding-x-xlarge {h === 'Amount' ? 'text-align-x-end' : 'text-align-x-start'} content-muted">
                        <div class="flex items-center gap-xsmall text-title-medium content-muted {h === 'Amount' ? 'justify-end' : 'justify-start'}"><span class="text-truncate-end"><span class="content-emphasis">{h}</span></span></div>
                      </th>
                    {/each}
                  </tr>
                </thead>
                <tbody class="foundation-web-table-body">
                  {#if rows !== null}
                    {#each shown as r (r.id)}
                      {@const s = status(r)}
                      <tr class="foundation-web-table-row" data-testid="table-row-id">
                        <td class="{cell} text-align-x-start"><span class="flex flex-col gap-xxsmall"><span class="text-body-medium content-default">{dateText(r.createdTime)}</span><span class="text-body-medium content-default">{timeText(r.createdTime)}</span></span></td>
                        <td class="{cell} text-align-x-start">
                          <span class="flex items-center gap-small min-width-0">
                            {@render thumb(heads[r.counterParty.id], 'radius-circle')}
                            <a href={mainUrl(`/users/${r.counterParty.id}/profile`)} target="_blank" rel="noopener noreferrer" class="{link} text-body-medium content-default text-truncate-end min-width-0">{r.counterParty.name}</a>
                          </span>
                        </td>
                        <td class="{cell} text-align-x-start">
                          {#if r.item}
                            <span class="flex items-center gap-small min-width-0">
                              {@render thumb(r.item.bundle ? null : thumbs[r.item.id], 'radius-small')}
                              <span class="flex flex-col gap-xxsmall min-width-0"><span class="text-body-medium content-default">Item Sale</span><a href={mainUrl(r.item.bundle ? `/bundles/${r.item.id}` : `/catalog/${r.item.id}`)} target="_blank" rel="noopener noreferrer" class="{link} text-body-medium content-default text-truncate-end min-width-0">{r.item.name}</a></span>
                            </span>
                          {:else}<span class="text-body-medium content-default">Item Sale</span>{/if}
                        </td>
                        <td class="{cell} text-align-x-start">
                          {#if s === 'refunded'}<div class="foundation-web-badge flex items-center select-none gap-[var(--size-150)] radius-circle height-600 width-[fit-content] padding-x-small bg-[rgb(from_var(--color-system-alert)_r_g_b_/_0.2)] content-emphasis stroke-none"><span class="text-no-wrap text-truncate-split text-label-small padding-y-xsmall padding-x-xxsmall content-emphasis">Refunded</span></div>
                          {:else if s === 'paid'}<div class="foundation-web-badge flex items-center select-none gap-[var(--size-150)] radius-circle height-600 width-[fit-content] padding-x-small bg-shift-200 content-emphasis stroke-none"><span class="text-no-wrap text-truncate-split text-label-small padding-y-xsmall padding-x-xxsmall content-emphasis">Paid</span></div>
                          {:else}<div class="foundation-web-badge flex items-center select-none gap-[var(--size-150)] radius-circle height-600 width-[fit-content] padding-x-small bg-system-contrast content-inverse-emphasis stroke-none"><span class="text-no-wrap text-truncate-split text-label-small padding-y-xsmall padding-x-xxsmall content-inverse-emphasis">Pending</span></div>{/if}
                        </td>
                        <td class="{cell} text-align-x-end">
                          {#if s === 'refunded'}—
                          {:else}<span class="flex items-center justify-end gap-xxsmall text-no-wrap">{r.amount < 0 ? '-' : '+'}<span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon icon-filled-robux size-[var(--icon-size-small)]"></span>{Math.abs(r.amount).toLocaleString('en-US')}<span style="position: absolute; border: 0px; width: 1px; height: 1px; padding: 0px; margin: -1px; overflow: hidden; clip: rect(0px, 0px, 0px, 0px); white-space: nowrap; overflow-wrap: normal;">Robux</span></span>{/if}
                        </td>
                      </tr>
                    {/each}
                  {/if}
                </tbody>
              </table>
            </div>
          </div>
        </div>
        <div class="flex items-center justify-end" data-testid="tablePagination">
          <div class="flex items-center gap-xlarge padding-x-medium padding-y-small text-body-medium content-default">
            <div class="flex items-center gap-small">
              <span>Rows per page:</span>
              <div class="flex flex-col gap-xsmall min-width-1600">
                <button bind:this={rppBtn} type="button" role="combobox" aria-expanded={!!rpp} aria-autocomplete="none" dir="ltr" data-state={rpp ? 'open' : 'closed'} aria-label="Rows per page:"
                  onclick={() => { if (rpp) rpp = null; else { hover = perPage; rpp = { left: 0, top: 0, width: 0 }; place(); } }}
                  class="relative clip group/interactable outline-none foundation-web-input flex items-center justify-between width-full cursor-pointer bg-none stroke-standard radius-small height-600 padding-x-medium text-body-small stroke-contrast-alpha content-emphasis">
                  <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div>
                  <div class="grow-1 text-truncate-split text-align-x-left"><span style="pointer-events: none;"><span class="foundation-web-menu-item-title min-width-0 text-no-wrap text-truncate-split content-emphasis">{perPage}</span></span></div>
                  <span aria-hidden="true" class="size-300 icon icon-regular-chevron-large-down">▼</span>
                </button>
              </div>
            </div>
            <span>{page * perPage + 1}-{(page + 1) * perPage}</span>
          </div>
          <div class="flex gap-small">
            <button type="button" aria-label="Previous page" disabled={page === 0} class={page === 0 ? iconButtonOff : iconButton} onclick={() => page--}>
              <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div><span class="icon icon-filled-chevron-large-left size-500 content-emphasis"></span>
            </button>
            <button type="button" aria-label="Next page" disabled={!rows || (page + 1) * perPage >= rows.length} class={!rows || (page + 1) * perPage >= rows.length ? iconButtonOff : iconButton} onclick={() => page++}>
              <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div><span class="icon icon-filled-chevron-large-right size-500 content-emphasis"></span>
            </button>
          </div>
        </div>
      {/if}
    </div>
  </div>
</div>

{#if rpp}
  <div bind:this={rppEl} style="position: fixed; left: 0px; top: 0px; transform: translate({rpp.left}px, {rpp.top}px); min-width: max-content; z-index: 1050;">
    <div data-side="bottom" data-align="start" role="listbox" data-state="open" dir="ltr" class="padding-y-small foundation-web-portal-zindex" tabindex="-1" style="box-sizing: border-box; display: flex; flex-direction: column; outline: none; pointer-events: auto;">
      <div class="foundation-web-menu bg-surface-200 stroke-standard stroke-default shadow-transient-high radius-medium padding-xsmall [box-sizing:border-box]" role="presentation" style="position: relative; flex: 1 1 0%; overflow: hidden auto; width: {rpp.width}px;">
        {#each [10, 25, 50, 100] as n}
          <button type="button" class="relative clip group/interactable focus-visible:outline-focus disabled:outline-none foundation-web-menu-item flex content-default text-truncate-split focus-visible:hover:outline-none cursor-pointer stroke-none bg-none text-align-x-left width-full [box-sizing:border-box] items-center focus-visible:outline-none text-body-small min-height-600 padding-left-none padding-right-small padding-y-xsmall radius-small" aria-selected={perPage === n} data-state={perPage === n ? 'checked' : 'unchecked'} data-highlighted={hover === n ? '' : undefined} tabindex="-1" style="outline-offset: 0px;" onmouseenter={() => hover = n} onclick={() => { perPage = n; page = 0; rpp = null; }}>
            <div aria-hidden="true" data-testid="foundation-web-state-layer" class="{SL} group-data-[highlighted]/interactable:bg-[var(--color-state-hover)]"></div>
            <span aria-hidden="true" data-testid="foundation-web-menu-item-check" class="flex items-center justify-center shrink-0 width-500 height-400">{#if perPage === n}<span aria-hidden="true" data-testid="foundation-web-icon" class="grow-0 shrink-0 basis-auto icon icon-regular-check size-[var(--icon-size-small)] content-emphasis"></span>{/if}</span>
            <div data-testid="foundation-web-menu-item-row" class="flex grow-1 min-width-0 items-center gap-x-[var(--size-150)]"><div class="grow-1 min-width-0 flex flex-col gap-y-xxsmall"><span class="foundation-web-menu-item-title min-width-0 text-no-wrap text-truncate-split content-emphasis">{n}</span></div></div>
          </button>
        {/each}
      </div>
    </div>
  </div>
{/if}

{#if picker}
  <div bind:this={pickerEl} style="position: fixed; right: {picker.right}px; top: {picker.top}px; min-width: max-content; z-index: 1050;">
    <div data-side="bottom" data-align="end" data-state="open" role="dialog" aria-label="Date range" class="foundation-web-portal-zindex scroll [overscroll-behavior:contain]" tabindex="-1">
      <div data-testid="date-time-picker" class="bg-surface-200 stroke-default stroke-standard radius-large clip flex flex-col shadow-transient-high" style="width: fit-content;">
        <div class="flex shrink-0 items-center gap-xsmall padding-x-large padding-y-medium" style="border-bottom: 1px solid var(--color-stroke-default);">
          <button type="button" aria-label="Previous month" class={iconButton} onclick={() => shownMonth = new Date(shownMonth.getFullYear(), shownMonth.getMonth() - 1, 1)}>
            <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div><span class="icon icon-filled-chevron-large-left size-500 content-emphasis"></span>
          </button>
          <div class="grow-1 basis-0 flex items-center">
            {#each months as m}<div class="grow-1 basis-0 flex items-center justify-center"><span class="text-title-medium content-default">{monthName(m)}</span></div>{/each}
          </div>
          <button type="button" aria-label="Next month" disabled={atLatest} class={atLatest ? iconButtonOff : iconButton} onclick={() => shownMonth = new Date(shownMonth.getFullYear(), shownMonth.getMonth() + 1, 1)}>
            <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div><span class="icon icon-filled-chevron-large-right size-500 content-emphasis"></span>
          </button>
        </div>
        <div data-testid="date-time-picker-calendars" class="flex padding-x-large padding-y-small gap-large">
          {#each months as m}
            <div role="grid" aria-label={monthName(m)} class="flex flex-col items-center clip shrink-0" style="width: 280px;">
              <div role="row" class="flex items-center justify-center w-full">
                {#each ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'] as d}<div role="columnheader" class="flex items-center justify-center size-1000 text-label-small content-emphasis">{d}</div>{/each}
              </div>
              {#each weeks(m) as week}
                <div role="row" class="flex items-center justify-center w-full">
                  {#each week as d}
                    {@const off = d.getMonth() !== m.getMonth() || d > today}
                    {@const on = same(d, draft.start) || same(d, draft.end)}
                    <div role="gridcell" class="relative size-1000">
                      {#if off}
                        <button type="button" disabled tabindex="-1" data-date-key={dateKey(d)} class="relative flex items-center justify-center size-1000 radius-circle padding-none stroke-none cursor-default bg-none opacity-[0.5] bg-none" aria-label={label(d)} aria-pressed="false"><span class="text-label-medium relative content-muted">{d.getDate()}</span></button>
                      {:else}
                        {@const st = strip(d, m)}
                        {#if st}<div class="bg-shift-300" style="position: absolute; {st}"></div>{/if}
                        <button type="button" tabindex={same(d, draft.start) ? 0 : -1} data-date-key={dateKey(d)} onclick={() => pick(d)}
                          class="relative flex items-center justify-center size-1000 radius-circle padding-none stroke-none relative clip group/interactable focus-visible:outline-focus disabled:outline-none cursor-pointer {on ? 'bg-inverse-surface-0' : 'bg-none'}" aria-label={label(d)} aria-pressed={on}>
                          <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div><span class="text-label-medium relative {on ? 'content-inverse-emphasis' : 'content-emphasis'}">{d.getDate()}</span>
                        </button>
                      {/if}
                    </div>
                  {/each}
                </div>
              {/each}
            </div>
          {/each}
        </div>
        <div data-testid="date-time-picker-selection" class="bg-surface-200 flex shrink-0 items-center justify-center padding-y-small padding-x-large gap-xsmall text-body-medium content-default" style="border-top: 1px solid var(--color-stroke-default);">
          <span>{draft.start ? padded(draft.start) : ''}</span><span class="content-muted">–</span><span>{draft.end ? padded(draft.end) : ''}</span>
        </div>
        <div data-testid="date-time-picker-presets" class="bg-surface-200 flex shrink-0 min-width-0 items-center gap-xsmall padding-x-large padding-y-medium" style="border-top: 1px solid var(--color-stroke-default); flex-wrap: wrap;">
          {#each presets as [name, n]}
            <button type="button" class="bg-shift-300 content-action-utility relative clip group/interactable focus-visible:outline-focus disabled:outline-none cursor-pointer relative flex justify-center items-center radius-circle stroke-none padding-left-small padding-right-small height-600 text-label-small shrink-0" aria-pressed="false" style="text-decoration: none;" onclick={() => { draft = lastDays(n); shownMonth = new Date(today.getFullYear(), today.getMonth(), 1); }}>
              <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div><span class="padding-y-xsmall text-no-wrap text-truncate-end">{name}</span>
            </button>
          {/each}
        </div>
        <div data-testid="date-time-picker-actions" class="bg-surface-200 flex shrink-0 items-center justify-between padding-large" style="border-top: 1px solid var(--color-stroke-default);">
          <button type="button" class="{button} bg-action-subtle content-action-standard" style="text-decoration: none;" onclick={() => { draft = lastDays(30); shownMonth = new Date(today.getFullYear(), today.getMonth(), 1); }}>
            <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div><span class="flex items-center min-width-0 gap-small"><span class="padding-y-xsmall text-truncate-end text-no-wrap">Reset</span></span>
          </button>
          <div class="flex items-center gap-small">
            <button type="button" class="{button} bg-action-emphasis content-action-emphasis grow-1" style="text-decoration: none;" onclick={apply} disabled={!draft.start}>
              <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div><span class="flex items-center min-width-0 gap-small"><span class="padding-y-xsmall text-truncate-end text-no-wrap">Apply</span></span>
            </button>
            <button type="button" class="{button} bg-action-standard content-action-standard grow-1" style="text-decoration: none;" onclick={() => picker = null}>
              <div aria-hidden="true" data-testid="foundation-web-state-layer" class={SL}></div><span class="flex items-center min-width-0 gap-small"><span class="padding-y-xsmall text-truncate-end text-no-wrap">Cancel</span></span>
            </button>
          </div>
        </div>
      </div>
    </div>
  </div>
{/if}
