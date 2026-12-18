<script>
  import Button from '../ui/Button.svelte';
  import { href } from '../lib/router.svelte.js';
</script>

<div class="flex flex-col items-center gap-large padding-y-xxlarge text-align-x-center">
  <span class="icon icon-regular-circle-question size-1200 content-default" aria-hidden="true"></span>
  <h2 class="text-heading-medium content-emphasis margin-none">This page isn't available</h2>
  <p class="text-body-large content-default margin-none">The link may be broken, or the page may have moved.</p>
  <Button href={href('/dashboard/creations')}>Go to Creations</Button>
</div>
