<script>
  // The experience's icon and thumbnail gallery, as uploaded images (and YouTube links).
  import { api, upload } from '../lib/api.js';
  import Section from './Section.svelte';
  import TextInput from './TextInput.svelte';
  import Button from './Button.svelte';
  import Banner from './Banner.svelte';
  let { game } = $props();

  const base = `/creator-hub/api/projects/${game.id}/media`;
  let media = $state({ items: [], icon: null, max: 10 });
  let busy = $state('');
  let note = $state(null);
  let video = $state('');
  api(base).then(r => media = r).catch(e => note = { tone: 'Alert', text: e.message });

  async function run(what, task, done) {
    busy = what; note = null;
    try { media = await task(); note = { tone: 'Success', text: done }; }
    catch (e) { note = { tone: 'Alert', text: e.message }; api(base).then(r => media = r).catch(() => {}); }
    busy = '';
  }
  function check(file) {
    if (!/^image\/(png|jpe?g)$/.test(file.type)) throw new Error(`${file.name} is not a PNG or JPEG image.`);
    if (file.size > 5 * 1024 * 1024) throw new Error(`${file.name} is larger than 5 MB.`);
  }
  function send(path, file) {
    check(file);
    const form = new FormData();
    form.append('file', file);
    return upload(path, form);
  }
  function pickIcon(files) {
    if (files[0]) run('icon', () => send(`${base}/icon`, files[0]), 'Icon updated.');
  }
  function pickImages(files) {
    if (!files.length) return;
    run('images', async () => {
      let last = media;
      for (const file of files) last = await send(`${base}/images`, file);
      return last;
    }, files.length > 1 ? 'Thumbnails added.' : 'Thumbnail added.');
  }
  const remove = item => run('images', () => api(`${base}/${item.id}`, { method: 'DELETE' }), 'Thumbnail removed.');
  const addVideo = () => run('video', async () => {
    const r = await api(`${base}/videos`, { method: 'POST', body: { url: video.trim() } });
    video = '';
    return r;
  }, 'Video added.');
  function move(index, by) {
    const ids = media.items.map(i => i.id);
    [ids[index], ids[index + by]] = [ids[index + by], ids[index]];
    run('images', () => api(`${base}/order`, { method: 'PUT', body: { ids } }), 'Order saved.');
  }
  const drop = handler => ({
    ondragover: e => e.preventDefault(),
    ondrop: e => { e.preventDefault(); handler([...e.dataTransfer.files]); },
  });
  const chosen = handler => e => { handler([...e.target.files]); e.target.value = ''; };
</script>

<Section title="Icon" description="The square picture for your experience. PNG or JPEG, 512×512 works best, up to 5 MB.">
  <div class="flex items-center gap-large" role="group" aria-label="Icon" {...drop(pickIcon)}>
    <img src={media.icon ?? '/thumbs/default/game-icon.png'} alt="Current icon" width="128" height="128" style="object-fit: cover; border-radius: 8px;">
    <div class="flex flex-col gap-small">
      <label class="ryz-mui-contained" style="cursor: pointer;">{busy === 'icon' ? 'Uploading…' : media.icon ? 'Change icon' : 'Upload icon'}
        <input type="file" accept="image/png,image/jpeg" hidden disabled={!!busy} onchange={chosen(pickIcon)}>
      </label>
      {#if media.icon}<Button variant="Standard" disabled={!!busy} onclick={() => run('icon', () => api(`${base}/icon`, { method: 'DELETE' }), 'Icon removed.')}>Remove icon</Button>{/if}
    </div>
  </div>
</Section>

<Section title="Thumbnails" description="Shown on your experience's page; the first one is the cover. PNG or JPEG, 1920×1080 works best, up to 5 MB each, {media.max} at most.">
  <div class="flex flex-col gap-medium" role="group" aria-label="Thumbnails" {...drop(pickImages)}>
    {#each media.items as item, i (item.id)}
      <div class="flex items-center gap-medium">
        <img src={item.imageUrl} alt="Thumbnail {i + 1}" width="192" height="108" style="object-fit: cover; border-radius: 8px;">
        <span class="text-body-small content-default">{i === 0 ? 'Cover' : `#${i + 1}`}{item.type === 'youtube' ? ' · video' : ''}</span>
        <Button variant="Standard" disabled={!!busy || i === 0} onclick={() => move(i, -1)}>Up</Button>
        <Button variant="Standard" disabled={!!busy || i === media.items.length - 1} onclick={() => move(i, 1)}>Down</Button>
        <Button variant="Standard" disabled={!!busy} onclick={() => remove(item)}>Remove</Button>
      </div>
    {:else}
      <p class="text-body-medium content-default margin-none">No thumbnails yet. Drop images here or use the button.</p>
    {/each}
    {#if media.items.length < media.max}
      <label class="ryz-mui-contained" style="cursor: pointer; width: fit-content;">{busy === 'images' ? 'Working…' : 'Upload thumbnails'}
        <input type="file" accept="image/png,image/jpeg" multiple hidden disabled={!!busy} onchange={chosen(pickImages)}>
      </label>
      <TextInput label="YouTube video link" bind:value={video} />
      <Button variant="Standard" disabled={!video.trim() || !!busy} loading={busy === 'video'} onclick={addVideo}>Add video</Button>
    {/if}
  </div>
  {#if note}<Banner tone={note.tone}>{note.text}</Banner>{/if}
</Section>
