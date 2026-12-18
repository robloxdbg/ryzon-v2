// The asset types the dashboard uploads, with what the server accepts for each (CreatorUploadController.Validate):
// images are PNG up to 6 MB, backgrounds up to 10 MB, everything else up to 20 MB.
export const assetTypes = {
  TShirt: { label: 'T-Shirt', plural: 'T-Shirts', formats: ['png'], maxMB: 6, group: 'AvatarItems', image: true,
    hint: 'A PNG image, up to 4096 × 4096. It is shown on the front of the torso.' },
  Shirt: { label: 'Shirt', plural: 'Shirts', formats: ['png'], maxMB: 6, group: 'AvatarItems', image: true,
    hint: 'A PNG on the 585 × 559 shirt template. Clothing is reviewed before it goes on sale.' },
  Pants: { label: 'Pants', plural: 'Pants', formats: ['png'], maxMB: 6, group: 'AvatarItems', image: true,
    hint: 'A PNG on the 585 × 559 pants template. Clothing is reviewed before it goes on sale.' },
  // Accessories are UGC submissions (UgcController): a .rbxm up to 5 MB, or a copy of a Roblox item from its link.
  Accessory: { label: 'Accessory', plural: 'Accessories', formats: ['rbxm'], maxMB: 5, group: 'AvatarItems', ugc: true },
  // Avatar backgrounds (asset type 92): shown behind the avatar in the editor and on the profile. Animated GIF, APNG and
  // WebP files play. Reviewed like clothing.
  Background: { label: 'Background', plural: 'Backgrounds', formats: ['png', 'jpg', 'jpeg', 'webp', 'gif'], maxMB: 10, group: 'AvatarItems', image: true, whitelist: true,
    hint: 'A PNG, JPG, WebP or GIF. Animated GIFs and WebPs play behind your avatar. Backgrounds are reviewed before they go on sale.' },
  Decal: { label: 'Decal', plural: 'Decals', formats: ['png'], maxMB: 6, group: 'Model', image: true,
    hint: 'A PNG image, up to 4096 × 4096.' },
  Audio: { label: 'Audio', plural: 'Audio', formats: ['mp3', 'ogg', 'wav'], maxMB: 20, group: 'Model' },
  Model: { label: 'Model', plural: 'Models', formats: ['rbxm', 'rbxmx'], maxMB: 20, group: 'Model' },
};

// Accessory asset type names ("HairAccessory", "Hat", ...) as the hub writes them ("Hair Accessory").
export const isAccessory = kind => kind === 'Hat' || /Accessory$/.test(kind ?? '');
export const accessoryLabel = kind => kind === 'Hat' ? 'Hat' : (kind ?? '').replace(/([a-z])([A-Z])/g, '$1 $2').replace('T Shirt', 'T-Shirt');

// The type a file's extension fits, preferring the given tab's types (a .rbxm is a model on Development items).
export const typeOfFile = (name, group) => {
  const ext = (name.split('.').pop() ?? '').toLowerCase();
  const fits = Object.keys(assetTypes).filter(t => assetTypes[t].formats.includes(ext));
  return fits.find(t => assetTypes[t].group === group) ?? fits[0];
};

// A file dropped on the creations page, handed to the upload page (the hub's CreateAssetForm context does the same).
export const dropped = { file: null };
