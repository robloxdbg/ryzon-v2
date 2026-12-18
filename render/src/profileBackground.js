'use strict';
const assets = require('./assets');
const {parse} = require('./rbxm');
const maxBytes = 12 * 1024 * 1024;
function imageId(model) {
  const ids = [...new Set(parse(model).all
    .filter(x => x.ClassName === 'IntValue' && x.Name === 'ImageId')
    .map(x => Number(x.props.Value)))];
  if (ids.length !== 1 || !Number.isSafeInteger(ids[0]) || ids[0] <= 0)
    throw new Error('Background model has no unique valid ImageId');
  return ids[0];
}
async function originalImage(assetId, get = assets.get) {
  if (!Number.isSafeInteger(assetId) || assetId <= 0) {
    const error = new Error('Invalid background asset id'); error.statusCode = 400; throw error;
  }
  const model = await get(String(assetId));
  const bytes = await get(String(imageId(model)));
  let contentType;
  if (bytes.subarray(0, 8).equals(Buffer.from([137,80,78,71,13,10,26,10]))) contentType = 'image/png';
  else if (bytes[0] === 255 && bytes[1] === 216 && bytes[2] === 255) contentType = 'image/jpeg';
  else if (bytes.toString('ascii',0,4) === 'RIFF' && bytes.toString('ascii',8,12) === 'WEBP') contentType = 'image/webp';
  if (!contentType || bytes.length < 12 || bytes.length > maxBytes)
    throw new Error('Original background image is unavailable or invalid');
  return {bytes, contentType};
}
module.exports = {imageId, originalImage};
