// Recompress the four staged manifests and exact pack bodies fetched in the flight sample.
const {brotliCompressSync, constants} = require('node:zlib');
const fs = require('node:fs'), path = require('node:path');
const [root, file] = process.argv.slice(2);
const resources = JSON.parse(fs.readFileSync(file)).settled.resources;
const cache = new Map();
function compressedLength(file) {
  const body = fs.readFileSync(file);
  return brotliCompressSync(body, {params:{[constants.BROTLI_PARAM_QUALITY]:5}}).length;
}
for (const name of ['starter','join','sector','battle']) {
  const file = path.join(root, name + '-manifest.json');
  console.log(name, fs.statSync(file).size, compressedLength(file));
}
const totals = {requests:0, encoded:0, smallest:0, decoded:0};
for (const entry of resources.filter(r => r.path.includes('/packs/') && r.encoded > 0)) {
  const file = path.join(root, 'packs', path.basename(entry.path));
  if (!cache.has(file)) cache.set(file, compressedLength(file));
  totals.requests++;
  totals.encoded += entry.encoded;
  totals.smallest += Math.min(entry.encoded, cache.get(file));
  totals.decoded += entry.decoded;
}
console.log({...totals, unique:cache.size});
