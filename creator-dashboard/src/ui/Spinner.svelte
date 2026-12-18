<script>
  let { size = 32 } = $props();
</script>

<svg class="foundation-web-loading-spinner" width={size} height={size} viewBox="0 0 50 50" role="progressbar" aria-label="Loading">
  <circle cx="25" cy="25" r="20" fill="none" stroke="currentColor" stroke-opacity="0.25" stroke-width="5"></circle>
  <circle cx="25" cy="25" r="20" fill="none" stroke="currentColor" stroke-width="5" stroke-linecap="round" stroke-dasharray="40 200">
    <animateTransform attributeName="transform" type="rotate" from="0 25 25" to="360 25 25" dur="0.9s" repeatCount="indefinite" />
  </circle>
</svg>
