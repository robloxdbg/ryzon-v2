// A minimal Baseplate place (XML), so an experience made on the site is playable straight away. The API checks for
// Workspace and ReplicatedStorage; the rest are the services a new Studio place carries.
const service = (cls, inner = '') => `<Item class="${cls}" referent="R${cls}"><Properties><string name="Name">${cls}</string></Properties>${inner}</Item>`;
const cframe = (x, y, z) => `<CoordinateFrame name="CFrame"><X>${x}</X><Y>${y}</Y><Z>${z}</Z><R00>1</R00><R01>0</R01><R02>0</R02><R10>0</R10><R11>1</R11><R12>0</R12><R20>0</R20><R21>0</R21><R22>1</R22></CoordinateFrame>`;
const part = (cls, name, ref, pos, size, color, extra = '') => `<Item class="${cls}" referent="${ref}"><Properties><string name="Name">${name}</string><bool name="Anchored">true</bool>${cframe(...pos)}<Vector3 name="size"><X>${size[0]}</X><Y>${size[1]}</Y><Z>${size[2]}</Z></Vector3><Color3uint8 name="Color3uint8">${color}</Color3uint8><token name="Material">256</token><bool name="Locked">true</bool>${extra}</Properties></Item>`;

export function baseplate() {
  const workspace = `<Item class="Workspace" referent="RWorkspace"><Properties><string name="Name">Workspace</string><float name="Gravity">196.2</float></Properties>`
    + part('Part', 'Baseplate', 'RBase', [0, -8, 0], [2048, 16, 2048], 4284177243)
    + part('SpawnLocation', 'SpawnLocation', 'RSpawn', [0, 0.5, 0], [12, 1, 12], 4288914085, '<bool name="Neutral">true</bool><float name="Duration">0</float>')
    + `</Item>`;
  const services = ['Players', 'Lighting', 'ReplicatedFirst', 'ReplicatedStorage', 'ServerScriptService', 'ServerStorage', 'StarterGui', 'StarterPack', 'StarterPlayer', 'SoundService', 'Teams', 'TextChatService'];
  const xml = `<roblox version="4">${workspace}${services.map(s => service(s)).join('')}</roblox>`;
  return new File([xml], 'Baseplate.rbxlx', { type: 'application/xml' });
}
