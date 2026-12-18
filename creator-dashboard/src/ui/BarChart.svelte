<script>
  // A simple daily bar chart in the dashboard's colors (one series, labels on the x axis, gridlines on the y axis).
  let { labels = [], values = [], name = '' } = $props();
  const W = 720, H = 220, pad = { l: 36, r: 8, t: 12, b: 28 };
  let max = $derived(Math.max(1, ...values));
  let step = $derived(max <= 4 ? 1 : Math.ceil(max / 4));
  let top = $derived(step * Math.ceil(max / step));
  let bw = $derived((W - pad.l - pad.r) / Math.max(1, values.length));
  const y = v => pad.t + (H - pad.t - pad.b) * (1 - v / top);
  let hover = $state(-1);
</script>

<svg viewBox="0 0 {W} {H}" width="100%" role="img" aria-label={name} style="max-width:{W}px;display:block">
  {#each Array.from({ length: top / step + 1 }, (_, i) => i * step) as t}
    <line x1={pad.l} x2={W - pad.r} y1={y(t)} y2={y(t)} stroke="var(--color-stroke-muted)" stroke-width="1" />
    <text x={pad.l - 6} y={y(t) + 4} text-anchor="end" font-size="11" fill="var(--color-content-default)">{t}</text>
  {/each}
  {#each values as v, i}
    <rect x={pad.l + i * bw + bw * 0.15} y={y(v)} width={bw * 0.7} height={Math.max(0, H - pad.b - y(v))} rx="2"
      fill={hover === i ? 'var(--color-content-emphasis)' : 'var(--color-system-emphasis)'} role="presentation"
      onmouseenter={() => hover = i} onmouseleave={() => hover = -1}><title>{labels[i]}: {v}</title></rect>
    {#if values.length <= 14 || i % Math.ceil(values.length / 10) === 0}
      <text x={pad.l + i * bw + bw / 2} y={H - 8} text-anchor="middle" font-size="11" fill="var(--color-content-default)">{labels[i]}</text>
    {/if}
  {/each}
</svg>
