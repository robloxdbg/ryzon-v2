<script>
  import { session } from '../lib/session.svelte.js';
  let { user, rail = false } = $props();
</script>

<div class="MuiAvatar-root {rail ? 'web-blox-css-tss-111my5-avatar ' : ''}MuiAvatar-circular MuiAvatar-colorDefault web-blox-css-tss-xt058o-Typography-avatarLetter web-blox-css-mui-nuznfe">
  {#if session.headshot}
    <span class="web-blox-css-tss-1vsl1o8-container"><img class="web-blox-css-tss-fscy7s-img-completed" alt={user?.name ?? ''} src={session.headshot}></span>
  {:else}
    {(user?.name ?? '?').slice(0, 1).toUpperCase()}
  {/if}
</div>
