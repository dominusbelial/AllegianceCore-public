#!/usr/bin/env node
// br1-web-site.cjs: finishes a published web client. Adds the game's files as content-addressed packs, the index and the version.
//   --site PUBLISHED_WWWROOT --artwork DIR --content DESKTOP_CONTENT --shaders WEBGL2_XNB_DIR --store DIR --lists DIR --version X
// Lists are text files, one path a line: menu.txt becomes the pack "menu". Everything else stays a single file that the page
// fetches when the game opens it. The store keeps finished files between runs (same disk as the site: files are linked).
const fs = require('fs'), path = require('path'), zlib = require('zlib'), crypto = require('crypto'), { promisify } = require('util');
const options = Object.fromEntries(process.argv.slice(2).join('\n').split(/^--/m).slice(1).map(o => o.trimEnd().split('\n')));
for (const name of ['site', 'artwork', 'content', 'shaders', 'store', 'lists', 'version']) if (!options[name]) throw Error('--' + name + ' is missing');
const brotli = promisify(zlib.brotliCompress);

function walk(root, folder = '') {
  return fs.readdirSync(path.join(root, folder), { withFileTypes: true }).flatMap(e =>
    e.isDirectory() ? walk(root, folder + e.name + '/') : e.isFile() ? [folder + e.name] : []);
}
/** The bytes of the one effect in an uncompressed .xnb file. */
function effect(xnb) {
  const start = xnb.indexOf('MGFX');
  if (xnb.toString('latin1', 0, 3) !== 'XNB' || start + xnb.readInt32LE(start - 4) !== xnb.length) throw Error('Expected an uncompressed effect');
  return xnb.subarray(start);
}

(async () => {
  const files = new Map();   // path in the page -> function that reads it
  const artwork = /\.(mdl|igc|cvh|png|ogg|mml|x)$/i;
  for (const f of walk(options.artwork)) if (artwork.test(f)) files.set('Artwork/' + f, path.join(options.artwork, f));
  for (const f of walk(options.content)) if (!f.startsWith('Shaders/')) files.set(f, path.join(options.content, f));
  for (const f of walk(options.shaders)) if (f.endsWith('.xnb')) files.set(`Shaders/${path.basename(f, '.xnb')}.ogl.mgfxo`, effect(fs.readFileSync(path.join(options.shaders, f))));
  if (options.planets) for (const f of walk(options.planets)) if (f.endsWith('.dds')) files.set('planets/' + f, path.join(options.planets, f));
  // Made by tools/br1-ready-looks.
  if (options.remodel) for (const f of walk(options.remodel)) files.set('remodel/' + f, path.join(options.remodel, f));
  // These two are written without a shader compiler (derive.py), as GLSL that a page takes too.
  for (const n of ['ShotLook', 'AlephLook']) files.set(`Shaders/${n}.ogl.mgfxo`, path.join(options.content, `Shaders/${n}.ogl.mgfxo`));
  const read = f => { const from = files.get(f); return typeof from === 'string' ? fs.readFileSync(from) : from; };

  fs.mkdirSync(path.join(options.store, 'packs'), { recursive: true }); fs.rmSync(path.join(options.site, 'packs'), { recursive: true, force: true });
  fs.mkdirSync(path.join(options.site, 'packs'), { recursive: true });
  const link = (from, to) => { try { fs.linkSync(from, to); } catch (e) { if (e.code !== 'EEXIST') throw e; } };
  let packed = 0;
  async function keep(bytes, best) {
    const hash = crypto.createHash('sha256').update(bytes).digest('hex'), stored = path.join(options.store, 'packs', hash);
    if (!fs.existsSync(stored)) { fs.writeFileSync(stored + '.new', bytes); fs.renameSync(stored + '.new', stored); }
    const small = stored + (best ? '.best' : '.br');
    if (!fs.existsSync(small)) {
      const done = await brotli(bytes, { params: { [zlib.constants.BROTLI_PARAM_QUALITY]: best ? 11 : 5, [zlib.constants.BROTLI_PARAM_LGWIN]: 24, [zlib.constants.BROTLI_PARAM_SIZE_HINT]: bytes.length } });
      fs.writeFileSync(small + '.new', done); fs.renameSync(small + '.new', small);
    }
    link(stored, path.join(options.site, 'packs', hash)); link(small, path.join(options.site, 'packs', hash + '.br'));
    packed += fs.statSync(small).size;
    return { hash, sent: fs.statSync(small).size };
  }

  const index = { version: options.version, files: [], packs: {} }, numbers = new Map(), names = [...files.keys()].sort();
  let next = 0;
  const rows = new Array(names.length);
  await Promise.all(Array.from({ length: 8 }, async () => {
    while (next < names.length) { const i = next++, bytes = read(names[i]); rows[i] = [names[i], bytes.length, (await keep(bytes)).hash]; }
  }));
  rows.forEach((row, i) => { index.files.push(row); numbers.set(row[0], i); });
  for (const list of fs.readdirSync(options.lists).filter(f => f.endsWith('.txt')).sort()) {
    const wanted = [...new Set(fs.readFileSync(path.join(options.lists, list), 'utf8').split('\n').map(l => l.trim()).filter(l => l && !l.startsWith('#')))];
    const missing = wanted.filter(f => !numbers.has(f));
    if (missing.length) throw Error(`${list}: no such file: ${missing.slice(0, 5).join(', ')}`);
    const bytes = Buffer.concat(wanted.map(read)), pack = await keep(bytes, !process.env.FAST);
    index.packs[path.basename(list, '.txt')] = { hash: pack.hash, files: wanted.map(f => numbers.get(f)) };
    console.log(`pack ${list}: ${wanted.length} files, ${bytes.length} bytes, sent ${pack.sent}`);
  }
  const write = (name, value) => {
    const bytes = Buffer.from(JSON.stringify(value)), file = path.join(options.site, name);
    fs.writeFileSync(file, bytes); fs.writeFileSync(file + '.br', zlib.brotliCompressSync(bytes)); fs.rmSync(file + '.gz', { force: true });
    return fs.statSync(file + '.br').size;
  };
  console.log(`index: ${names.length} files, sent ${write('content.json', index)}; all files ${packed} bytes compressed`);
  write('client-version.json', { version: options.version });
  // A chat shows the picture of a link only from a whole address. Without --address https://HOST/play/ there is no picture.
  const page = path.join(options.site, 'index.html'), html = fs.readFileSync(page, 'utf8')
    .replace(/^.*\{server-(name|route)\}.*\n/gm, (line, what) => { const value = what === 'name' ? options.server : options.route; return value ? line.replace(`{server-${what}}`, () => value.replace(/[&"<>]/g, c => `&#${c.charCodeAt(0)};`)) : ''; });
  fs.writeFileSync(page, options.address ? html.replaceAll('{page-address}', options.address.replace(/\/*$/, '/')) : html.replace(/^.*\{page-address\}.*\n/gm, ''));
  for (const old of ['index.html.br', 'index.html.gz']) fs.rmSync(path.join(options.site, old), { force: true });
})().catch(e => { console.error(e.message); process.exit(1); });
