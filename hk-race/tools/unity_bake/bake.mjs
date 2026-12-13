// Bake LandsD photomesh tiles along Peak Road into Unity Resources.
//
// Per tile (from plan2.py's selection.json):
//   decode + carve the carriageway (decode.mjs)
//   simplify with UVs as attributes (meshoptimizer, Permissive so UV seams can collapse)
//   transcode KTX2 -> RGBA, downscale, JPEG
//   write <id>.bytes: "PRT1", nv, ni, centre[3], scale[3], wide, int16 pos[nv*3], uint16 uv[nv*2], idx[ni]
// Then tiles.json (streaming index) and track.json.
//
// usage: TILE_CACHE=../cache TRACK=../track.json node bake.mjs ../selection.json <outDir>
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import jpeg from 'jpeg-js';
import { MeshoptSimplifier as S } from 'meshoptimizer';
import { decodeTile, TRACK } from './decode.mjs';

const require = createRequire(import.meta.url);
const [selPath, outDir] = process.argv.slice(2);

// triangle cap per tile and texture size, by distance band (see plan2.py)
const BAND = [
  { cap: 6000, err: 0.03, tex: 1024 },  // <= 70 m from the road
  { cap: 3000, err: 0.05, tex: 512 },   // <= 300 m
  { cap: 2500, err: 0.08, tex: 512 },   // <= 1.2 km
  { cap: 4000, err: 0.10, tex: 512 },   // <= 4.5 km (already coarse)
];

const BASIS = require('./basis_transcoder.cjs');
const basis = await BASIS({ wasmBinary: fs.readFileSync(require.resolve('three/examples/jsm/libs/basis/basis_transcoder.wasm')) });
basis.initializeBasis();
function ktx2ToRGBA(bytes) {
  const f = new basis.KTX2File(new Uint8Array(bytes));
  try {
    if (!f.isValid() || !f.startTranscoding()) throw new Error('bad ktx2');
    const w = f.getWidth(), h = f.getHeight();
    const dst = new Uint8Array(f.getImageTranscodedSizeInBytes(0, 0, 0, 13)); // cTFRGBA32
    if (!f.transcodeImage(dst, 0, 0, 0, 13, 0, -1, -1)) throw new Error('transcode failed');
    return { w, h, data: dst };
  } finally { f.close(); f.delete(); }
}
function downscale({ w, h, data }, maxDim) {
  while (Math.max(w, h) > maxDim) {
    const nw = Math.max(1, w >> 1), nh = Math.max(1, h >> 1), out = new Uint8Array(nw * nh * 4);
    for (let y = 0; y < nh; y++) for (let x = 0; x < nw; x++) for (let c = 0; c < 4; c++) {
      const i = (y * 2 * w + x * 2) * 4 + c;
      out[(y * nw + x) * 4 + c] = (data[i] + data[i + 4] + data[i + w * 4] + data[i + w * 4 + 4] + 2) >> 2;
    }
    w = nw; h = nh; data = out;
  }
  return { w, h, data };
}

await S.ready;
fs.mkdirSync(outDir, { recursive: true });
const sel = JSON.parse(fs.readFileSync(selPath, 'utf8'));
const stats = { tiles: 0, trisIn: 0, trisOut: 0, carved: 0, geo: 0, tex: 0 };
const index = [];

for (const [ti, t] of sel.entries()) {
  const d = decodeTile(t);
  stats.trisIn += d.trisIn; stats.carved += d.carved;
  if (d.idx.length === 0) continue;
  const bud = BAND[t.band];
  let ind = d.idx;
  if (ind.length / 3 > bud.cap) {
    [ind] = S.simplifyWithAttributes(ind, d.local, 3, d.uv, 2, [1, 1], null, bud.cap * 3, bud.err, ['Permissive']);
  }
  // compact vertices, flip winding (ENU (e,u,n) is a mirror of the right-handed frame -> Unity left-handed)
  const remap = new Int32Array(d.local.length / 3).fill(-1), vp = [], vu = [], ii = new Uint32Array(ind.length);
  for (let k = 0; k < ind.length; k++) {
    const v = ind[k];
    if (remap[v] < 0) { remap[v] = vp.length / 3; vp.push(d.local[v * 3], d.local[v * 3 + 1], d.local[v * 3 + 2]); vu.push(d.uv[v * 2], d.uv[v * 2 + 1]); }
    ii[k] = remap[v];
  }
  for (let k = 0; k < ii.length; k += 3) { const tmp = ii[k + 1]; ii[k + 1] = ii[k + 2]; ii[k + 2] = tmp; }
  const nv = vp.length / 3, ni = ii.length, wide = nv > 65535;
  const ext = [0, 1, 2].map(k => Math.max(1e-3, (d.mx[k] - d.mn[k]) / 2));
  const buf = Buffer.alloc(4 + 8 + 24 + 4 + nv * 6 + nv * 4 + ni * (wide ? 4 : 2)); let o = 0;
  o = buf.write('PRT1', o);
  o = buf.writeUInt32LE(nv, o); o = buf.writeUInt32LE(ni, o);
  for (let k = 0; k < 3; k++) o = buf.writeFloatLE(d.ctr[k], o);
  for (let k = 0; k < 3; k++) o = buf.writeFloatLE(ext[k] / 32767, o);
  o = buf.writeUInt32LE(wide ? 1 : 0, o);
  for (let k = 0; k < vp.length; k++) o = buf.writeInt16LE(Math.max(-32767, Math.min(32767, Math.round(vp[k] / ext[k % 3] * 32767))), o);
  for (let k = 0; k < vu.length; k++) {
    const v = k % 2 ? 1 - vu[k] : vu[k]; // glTF UV origin is top-left, Unity's bottom-left
    o = buf.writeUInt16LE(Math.max(0, Math.min(65535, Math.round(v * 65535))), o);
  }
  for (let k = 0; k < ni; k++) o = wide ? buf.writeUInt32LE(ii[k], o) : buf.writeUInt16LE(ii[k], o);
  const id = 't' + String(ti).padStart(4, '0');
  fs.writeFileSync(path.join(outDir, id + '.bytes'), buf);
  stats.geo += buf.length; stats.trisOut += ni / 3;

  let tex = null;
  if (d.texImage) {
    const img = downscale(ktx2ToRGBA(d.texImage), bud.tex);
    const jpg = jpeg.encode({ width: img.w, height: img.h, data: img.data }, 82).data;
    tex = id + 'c';
    fs.writeFileSync(path.join(outDir, tex + '.jpg'), jpg);
    stats.tex += jpg.length;
  }
  index.push({ id, tex, band: t.band, c: d.ctr.map(v => +v.toFixed(2)), r: +Math.hypot(...ext).toFixed(1), tris: ni / 3 });
  stats.tiles++;
  if (ti % 100 === 0) console.log(`${ti}/${sel.length}`, JSON.stringify(stats));
}
fs.writeFileSync(path.join(outDir, 'tiles.json'), JSON.stringify({ tiles: index }));
console.log('done', JSON.stringify(stats), `geo ${(stats.geo / 1e6).toFixed(1)} MB tex ${(stats.tex / 1e6).toFixed(1)} MB`);
for (let b = 0; b < 4; b++) {
  const r = index.filter(t => t.band === b);
  console.log(`band ${b}: tiles ${r.length} tris ${(r.reduce((a, t) => a + t.tris, 0) / 1e6).toFixed(2)} M`);
}
