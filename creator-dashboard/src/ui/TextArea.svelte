<script>
  let { label = '', value = $bindable(''), placeholder = '', rows = 4, maxlength, helper = '', id = 't' + Math.random().toString(36).slice(2, 8) } = $props();
</script>

<div class="flex fill flex-col width-full gap-small">
  {#if label}<label for={id} class="text-title-small content-emphasis">{label}</label>{/if}
  <textarea {id} {rows} {maxlength} {placeholder} bind:value data-testid="text-area-container"
    class="foundation-web-text-area foundation-web-input outline-none radius-medium content-emphasis placeholder:content-muted stroke-standard stroke-contrast-alpha focus-within:stroke-system-emphasis padding-x-medium padding-y-small text-body-medium"
    style="background:none;font:inherit;color:inherit;resize:vertical"></textarea>
  <div class="flex justify-between text-caption-medium content-default">
    <span>{helper}</span>{#if maxlength}<span>{(value ?? '').length}/{maxlength}</span>{/if}
  </div>
</div>
