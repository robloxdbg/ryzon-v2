// What the server accepts as a place (StudioPlaces.Save): a Roblox binary or XML place of up to 200 MB. Checked here
// first so a wrong file is refused before it is sent.
export const MAX_PLACE_BYTES = 200 * 1024 * 1024;
// Cloudflare, in front of the site, refuses request bodies over 100 MB.
export const EDGE_LIMIT_BYTES = 100 * 1000 * 1000;

export async function checkPlaceFile(file) {
  if (!file) return 'Choose a file.';
  if (!/\.rbxlx?$/i.test(file.name)) return 'Choose a .rbxl or .rbxlx file saved from Studio.';
  if (!file.size) return 'That file is empty.';
  if (file.size > MAX_PLACE_BYTES) return 'Place files can be up to 200 MB.';
  if (file.size > EDGE_LIMIT_BYTES) return 'Uploads through the website are limited to 100 MB. Save the place as .rbxl (smaller than .rbxlx) and try again.';
  const head = new TextDecoder().decode(await file.slice(0, 64).arrayBuffer()).replace(/^﻿/, '').trimStart();
  if (!head.startsWith('<roblox') && !head.startsWith('<?xml')) return "That doesn't look like a Roblox place file.";
  return null;
}
