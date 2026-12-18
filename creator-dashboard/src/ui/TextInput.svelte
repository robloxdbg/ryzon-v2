<script>
  // Foundation TextInput (Medium): label, the stroked input row and helper text.
  let { label = '', value = $bindable(''), placeholder = '', type = 'text', required = false, helper = '', error = '', maxlength, min, max, disabled = false, id = 'f' + Math.random().toString(36).slice(2, 8), leading = '', ...rest } = $props();
</script>

<div class="flex width-full flex-col gap-small">
  {#if label}<label for={id} class="text-title-small content-emphasis">{label}{#if required}{' '}<span class="content-default">*</span>{/if}</label>{/if}
  <div class="foundation-web-input flex items-center width-full relative clip group/interactable radius-medium stroke-standard height-1000 padding-x-medium gap-small text-body-medium content-emphasis {error ? 'stroke-system-alert focus-within:stroke-system-alert' : 'stroke-contrast-alpha focus-within:stroke-system-emphasis'} {disabled ? 'opacity-[0.5]' : ''}">
    {#if leading}<span class="icon {leading} size-500 content-default shrink-0"></span>{/if}
    <input {id} {type} bind:value {placeholder} {maxlength} {min} {max} {disabled} {required} {...rest}
      class="width-full bg-none stroke-none outline-none text-body-medium content-emphasis placeholder:content-muted padding-none" style="background:none;border:0;outline:0;color:inherit;font:inherit;min-width:0" />
  </div>
  {#if error}<span class="text-caption-medium content-system-alert">{error}</span>{:else if helper}<span class="text-caption-medium content-default">{helper}</span>{/if}
</div>
