'use strict';
                                                                                                                    
                                                                                                                       
                                                                                                                     
                                                                                                        
  
                                                                                                                  
                                                                                                       
                                                     
const TTL = 6 * 60 * 60 * 1000, MISS_TTL = 30 * 60 * 1000;
const UA = 'Roblox/WinInetRobloxApp/0.726.0.7261140 (GlobalDist; RobloxDirectDownload)';

const places = new Map();                                   
const creators = new Map();                                 
const details = new Map();                                  

function override() {
  const id = Number(process.env.RBX_PLACE_ID || 0);
  return id > 0 ? id : null;
}

async function json(url) {
  const res = await fetch(url, { headers: { 'User-Agent': UA, Accept: 'application/json' } });
  if (!res.ok) throw new Error(`${new URL(url).pathname} http ${res.status}`);
  return res.json();
}

                                                                                                    
async function detailsOf(assetId) {
  const hit = details.get(assetId); if (hit && hit.until > Date.now()) return hit.value;
  let value = null;
  try { value = await json(`https://economy.roblox.com/v2/assets/${assetId}/details`); } catch { value = null; }
  if (details.size > 5000) details.clear();
  details.set(assetId, { value, until: Date.now() + (value ? TTL : MISS_TTL) });
  return value;
}

async function placeOfCreator(type, id) {
  const key = type + ':' + id;
  const hit = creators.get(key); if (hit && hit.until > Date.now()) return hit.place;
  let place = 0;
  try {
    const path = String(type).toLowerCase() === 'group' ? 'groups' : 'users';
    const games = await json(`https://games.roblox.com/v2/${path}/${id}/games?accessFilter=Public&limit=10&sortOrder=Desc`);
    const universeIds = (games.data || []).map(g => Number(g.id)).filter(x => x > 0).slice(0, 10);
    if (universeIds.length) {
      const meta = await json('https://games.roblox.com/v1/games?universeIds=' + universeIds.join(','));
      const best = (meta.data || [])
        .filter(g => Number(g.rootPlaceId) > 0)
        .sort((a, b) => (b.playing || 0) - (a.playing || 0) || (b.visits || 0) - (a.visits || 0))[0];
      place = best ? Number(best.rootPlaceId) : 0;
    }
  } catch { place = 0; }
  if (creators.size > 5000) creators.clear();
  creators.set(key, { place, until: Date.now() + (place > 0 ? TTL : MISS_TTL) });
  return place;
}

async function forAsset(assetId) {
  if (override()) return override();
  const hit = places.get(assetId); if (hit && hit.until > Date.now()) return hit.place;
  let place = 0;
  const d = await detailsOf(assetId);
  const creator = d?.Creator;
  if (creator && Number(creator.CreatorTargetId) > 0) place = await placeOfCreator(creator.CreatorType || 'User', Number(creator.CreatorTargetId));
  if (places.size > 20000) places.clear();
  places.set(assetId, { place, until: Date.now() + (place > 0 ? TTL : MISS_TTL) });
  return place;
}

module.exports = { forAsset, details: detailsOf };
