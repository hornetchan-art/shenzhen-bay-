// Real building models for the corridor map (Hong Kong side) from the LandsD photomesh.
//
// For each tile of the selection (plan along the route, see README "Corridor buildings"):
//   decode (decode.mjs, Hong Kong frame: x east, y up, z north)
//   pass 1: the street level next to each building, from the photomesh itself (10th percentile
//   height of the triangles 1.5-6 m outside its footprint; the DTM is metres off in the city)
//   pass 2: keep the triangles inside an OSM building footprint (dilated 1.2 m) and above that
//   street level (+0.6 m: drops pavements and courtyards), so only buildings remain - no ground,
//   roads, trees or bridges, which the game draws itself - and move each building vertically so
//   its street level sits on the game's terrain (base + shift from corridor_build.py)
//   simplify, write PRT1 tiles + JPEG textures + tiles.json (format as bake.mjs)
// and photo_buildings.json: the buildings that got a model, with their height (97th percentile of
// the model above the street) and wall and roof colours (median texels of vertical and of upward
// faces near the top); the game draws clean boxes with these near the car and the photomesh
// further away (per-building cross-fade, PRT2 carries each vertex's building centre).
//
// usage: TILE_CACHE=<cache> TRACK=../../track.json node bake_buildings.mjs selection.json buildings_bake.json <outDir>
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import jpeg from 'jpeg-js';
import { MeshoptSimplifier as S } from 'meshoptimizer';
import { decodeTile } from './decode.mjs';

const require = createRequire(import.meta.url);
const [selPath, bldPath, outDir] = process.argv.slice(2);
const BAND = [
  { cap: 5000, err: 0.03, tex: 512 },   // <= 90 m from the route
  { cap: 2500, err: 0.05, tex: 256 },   // <= 200 m
];
const DILATE = 1.2, ABOVE = 0.6, MIN_TRIS = 40, RING0 = 1.5, RING1 = 6.0;

// ------------------------------------------------------------ footprints
const B = JSON.parse(fs.readFileSync(bldPath, 'utf8')).buildings;
const CELL = 24, grid = new Map();
for (const [k, b] of B.entries()) {
  let x0 = Infinity, x1 = -Infinity, z0 = Infinity, z1 = -Infinity;
  for (const [x, z] of b.p) { x0 = Math.min(x0, x); x1 = Math.max(x1, x); z0 = Math.min(z0, z); z1 = Math.max(z1, z); }
  for (let gx = Math.floor((x0 - RING1) / CELL); gx <= Math.floor((x1 + RING1) / CELL); gx++)
    for (let gz = Math.floor((z0 - RING1) / CELL); gz <= Math.floor((z1 + RING1) / CELL); gz++) {
      const key = gx + ',' + gz; if (!grid.has(key)) grid.set(key, []); grid.get(key).push(k);
    }
}
function inside(p, x, z) {
  let c = false;
  for (let i = 0, j = p.length - 1; i < p.length; j = i++)
    if ((p[i][1] > z) !== (p[j][1] > z) && x < (p[j][0] - p[i][0]) * (z - p[i][1]) / (p[j][1] - p[i][1]) + p[i][0]) c = !c;
  return c;
}
function edgeDist(p, x, z) {
  let best = Infinity;
  for (let i = 0, j = p.length - 1; i < p.length; j = i++) {
    const ax = p[j][0], az = p[j][1], ex = p[i][0] - ax, ez = p[i][1] - az;
    let t = ((x - ax) * ex + (z - az) * ez) / Math.max(1e-6, ex * ex + ez * ez); t = Math.max(0, Math.min(1, t));
    best = Math.min(best, Math.hypot(x - ax - ex * t, z - az - ez * t));
  }
  return best;
}
function buildingAt(x, z) {
  const list = grid.get(Math.floor(x / CELL) + ',' + Math.floor(z / CELL));
  if (!list) return -1;
  let best = -1, bestD = DILATE;
  for (const k of list) {
    const p = B[k].p;
    if (inside(p, x, z)) return k;
    const d = edgeDist(p, x, z);
    if (d < bestD) { bestD = d; best = k; }
  }
  return best;
}

// the building whose ring (RING0..RING1 outside the footprint) contains (x, z), not inside any building
function ringAt(x, z) {
  const list = grid.get(Math.floor(x / CELL) + ',' + Math.floor(z / CELL));
  if (!list) return -1;
  let best = -1, bestD = RING1;
  for (const k of list) {
    const p = B[k].p;
    if (inside(p, x, z)) return -1;
    const d = edgeDist(p, x, z);
    if (d >= RING0 && d < bestD) { bestD = d; best = k; }
  }
  return best;
}

// ------------------------------------------------------------ textures (as bake.mjs)
const BASIS = require('./basis_transcoder.cjs');
const basis = await BASIS({ wasmBinary: fs.readFileSync(require.resolve('three/examples/jsm/libs/basis/basis_transcoder.wasm')) });
basis.initializeBasis();
function ktx2ToRGBA(bytes) {
  const f = new basis.KTX2File(new Uint8Array(bytes));
  try {
    if (!f.isValid() || !f.startTranscoding()) throw new Error('bad ktx2');
    const w = f.getWidth(), h = f.getHeight();
    const dst = new Uint8Array(f.getImageTranscodedSizeInBytes(0, 0, 0, 13));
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

// ------------------------------------------------------------ bake
await S.ready;
fs.mkdirSync(outDir, { recursive: true });
const sel = JSON.parse(fs.readFileSync(selPath, 'utf8'));

// pass 1: street level around each building (reservoir of up to 256 heights per building)
const ringH = new Map(); let seen = 0;
for (const t of sel) {
  let d; try { d = decodeTile(t); } catch (e) { continue; }
  for (let k = 0; k < d.idx.length; k += 6) {          // every 2nd triangle is plenty
    const a = d.idx[k], b = d.idx[k + 1], c = d.idx[k + 2];
    const cx = (d.local[a * 3] + d.local[b * 3] + d.local[c * 3]) / 3 + d.ctr[0];
    const cz = (d.local[a * 3 + 2] + d.local[b * 3 + 2] + d.local[c * 3 + 2]) / 3 + d.ctr[2];
    const bi = ringAt(cx, cz);
    if (bi < 0) continue;
    const cy = (d.local[a * 3 + 1] + d.local[b * 3 + 1] + d.local[c * 3 + 1]) / 3 + d.ctr[1];
    let r = ringH.get(bi); if (!r) ringH.set(bi, r = { h: [], n: 0 });
    r.n++; seen++;
    if (r.h.length < 256) r.h.push(cy); else { const j = Math.floor(Math.random() * r.n); if (j < 256) r.h[j] = cy; }
  }
}
// street level (HK frame y) and the shift onto the game's ground (base + shift = game ground)
let fromRing = 0;
for (const [k, b] of B.entries()) {
  const game = b.base + b.shift, r = ringH.get(k);
  b.street = b.base;
  if (r && r.h.length >= 8) { r.h.sort((x, y) => x - y); b.street = r.h[Math.floor(r.h.length * 0.1)]; fromRing++; }
  b.shift = game - b.street;
}
console.log(`street level from the photomesh for ${fromRing} of ${B.length} buildings (${seen} samples)`);
const stats = { tiles: 0, empty: 0, trisIn: 0, kept: 0, trisOut: 0, geo: 0, tex: 0 };
const perBuilding = new Map(), index = [], footY = new Map();   // lowest kept vertex per building, vs its base
const tops = new Map(), walls = new Map(), ups = new Map();     // reservoirs per building: heights, wall texels, upward texels
function reservoir(map, k, item, cap) {
  let r = map.get(k); if (!r) map.set(k, r = { a: [], n: 0 });
  r.n++; if (r.a.length < cap) r.a.push(item); else { const j = Math.floor(Math.random() * r.n); if (j < cap) r.a[j] = item; }
}
const centre = B.map(b => { let x = 0, z = 0; for (const [px, pz] of b.p) { x += px; z += pz; } return [x / b.p.length, z / b.p.length]; });
for (const [ti, t] of sel.entries()) {
  let d;
  try { d = decodeTile(t); } catch (e) { console.log('skip', t.url, e.message); continue; }
  stats.trisIn += d.trisIn;
  // full-resolution texture for the colour samples
  let rgba = null;
  if (d.texImage) { try { rgba = ktx2ToRGBA(d.texImage); } catch (e) { rgba = null; } }
  const texel = (u, v) => {
    if (!rgba) return null;
    const x = Math.min(rgba.w - 1, Math.max(0, Math.floor(u * rgba.w))), y = Math.min(rgba.h - 1, Math.max(0, Math.floor(v * rgba.h)));
    const o = (y * rgba.w + x) * 4; return [rgba.data[o], rgba.data[o + 1], rgba.data[o + 2]];
  };
  // triangles of buildings, vertices duplicated per building (each building gets its own shift)
  const vp = [], vu = [], vb = [], ii = [], remap = new Map();
  for (let k = 0; k < d.idx.length; k += 3) {
    const a = d.idx[k], b = d.idx[k + 1], c = d.idx[k + 2];
    const cx = (d.local[a * 3] + d.local[b * 3] + d.local[c * 3]) / 3 + d.ctr[0];
    const cy = (d.local[a * 3 + 1] + d.local[b * 3 + 1] + d.local[c * 3 + 1]) / 3 + d.ctr[1];
    const cz = (d.local[a * 3 + 2] + d.local[b * 3 + 2] + d.local[c * 3 + 2]) / 3 + d.ctr[2];
    const bi = buildingAt(cx, cz);
    if (bi < 0) continue;
    const bd = B[bi];
    if (cy < bd.street + ABOVE || cy > bd.street + Math.max(60, bd.h * 2.5)) continue;
    for (const v of [a, b, c]) {
      const key = v * 8192 + bi;   // vertex x building
      let n = remap.get(key);
      if (n === undefined) {
        n = vp.length / 3; remap.set(key, n);
        vp.push(d.local[v * 3], d.local[v * 3 + 1] + bd.shift, d.local[v * 3 + 2]); vu.push(d.uv[v * 2], d.uv[v * 2 + 1]); vb.push(bi);
        reservoir(tops, bi, d.local[v * 3 + 1] + d.ctr[1] - bd.street, 512);
        const yy = d.local[v * 3 + 1] + d.ctr[1] - bd.street;
        if (!footY.has(bi) || yy < footY.get(bi)) footY.set(bi, yy);
      }
      ii.push(n);
    }
    perBuilding.set(bi, (perBuilding.get(bi) || 0) + 1);
    // face normal (Hong Kong frame, y up) and the texel at the triangle's UV centre
    const ax = d.local[a * 3], ay = d.local[a * 3 + 1], az = d.local[a * 3 + 2];
    const ux = d.local[b * 3] - ax, uy = d.local[b * 3 + 1] - ay, uz = d.local[b * 3 + 2] - az;
    const wx = d.local[c * 3] - ax, wy = d.local[c * 3 + 1] - ay, wz = d.local[c * 3 + 2] - az;
    const nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx, nl = Math.hypot(nx, ny, nz) || 1;
    const t3 = texel((d.uv[a * 2] + d.uv[b * 2] + d.uv[c * 2]) / 3, (d.uv[a * 2 + 1] + d.uv[b * 2 + 1] + d.uv[c * 2 + 1]) / 3);
    if (t3) {
      const cosUp = Math.abs(ny / nl);
      if (cosUp < 0.35) reservoir(walls, bi, t3, 256);
      else if (cosUp > 0.85) reservoir(ups, bi, [cy - bd.street, ...t3], 256);
    }
  }
  if (ii.length === 0) { stats.empty++; continue; }
  stats.kept += ii.length / 3;
  const bud = BAND[Math.min(t.band, BAND.length - 1)];
  const pos = new Float32Array(vp), uv = new Float32Array(vu), vbld = new Int32Array(vb);
  let ind = new Uint32Array(ii);
  if (ind.length / 3 > bud.cap) [ind] = S.simplifyWithAttributes(ind, pos, 3, uv, 2, [1, 1], null, bud.cap * 3, bud.err, ['Permissive']);
  // compact, bounds of what is left, flip winding (ENU (e,u,n) mirrors the right-handed frame)
  const rm = new Int32Array(pos.length / 3).fill(-1), cp = [], cu = [], cb = [], ci = new Uint32Array(ind.length);
  const blocal = new Map(), btab = [];
  for (let k = 0; k < ind.length; k++) {
    const v = ind[k];
    if (rm[v] < 0) {
      rm[v] = cp.length / 3; cp.push(pos[v * 3], pos[v * 3 + 1], pos[v * 3 + 2]); cu.push(uv[v * 2], uv[v * 2 + 1]);
      let li = blocal.get(vbld[v]); if (li === undefined) { li = btab.length; blocal.set(vbld[v], li); btab.push(vbld[v]); }
      cb.push(li);
    }
    ci[k] = rm[v];
  }
  for (let k = 0; k < ci.length; k += 3) { const tmp = ci[k + 1]; ci[k + 1] = ci[k + 2]; ci[k + 2] = tmp; }
  const mn = [Infinity, Infinity, Infinity], mx = [-Infinity, -Infinity, -Infinity];
  for (let k = 0; k < cp.length; k += 3) for (let q = 0; q < 3; q++) { mn[q] = Math.min(mn[q], cp[k + q]); mx[q] = Math.max(mx[q], cp[k + q]); }
  const mid = [0, 1, 2].map(q => (mn[q] + mx[q]) / 2), ext = [0, 1, 2].map(q => Math.max(1e-3, (mx[q] - mn[q]) / 2));
  const ctr = [0, 1, 2].map(q => d.ctr[q] + mid[q]);
  const nv = cp.length / 3, ni = ci.length, wide = nv > 65535;
  // PRT2 = PRT1 + u32 nb after 'wide', u16 building per vertex after the UVs, f32 (x, z) centre per building
  const nb = btab.length;
  const buf = Buffer.alloc(4 + 8 + 24 + 4 + 4 + nv * 6 + nv * 4 + nv * 2 + nb * 8 + ni * (wide ? 4 : 2)); let o = 0;
  o = buf.write('PRT2', o);
  o = buf.writeUInt32LE(nv, o); o = buf.writeUInt32LE(ni, o);
  for (let q = 0; q < 3; q++) o = buf.writeFloatLE(ctr[q], o);
  for (let q = 0; q < 3; q++) o = buf.writeFloatLE(ext[q] / 32767, o);
  o = buf.writeUInt32LE(wide ? 1 : 0, o);
  o = buf.writeUInt32LE(nb, o);
  for (let k = 0; k < cp.length; k++) o = buf.writeInt16LE(Math.max(-32767, Math.min(32767, Math.round((cp[k] - mid[k % 3]) / ext[k % 3] * 32767))), o);
  for (let k = 0; k < cu.length; k++) {
    const v = k % 2 ? 1 - cu[k] : cu[k];
    o = buf.writeUInt16LE(Math.max(0, Math.min(65535, Math.round(v * 65535))), o);
  }
  for (let k = 0; k < nv; k++) o = buf.writeUInt16LE(cb[k], o);
  for (const bi of btab) { o = buf.writeFloatLE(centre[bi][0], o); o = buf.writeFloatLE(centre[bi][1], o); }
  for (let k = 0; k < ni; k++) o = wide ? buf.writeUInt32LE(ci[k], o) : buf.writeUInt16LE(ci[k], o);
  const id = 'b' + String(ti).padStart(4, '0');
  fs.writeFileSync(path.join(outDir, id + '.bytes'), buf);
  stats.geo += buf.length; stats.trisOut += ni / 3;
  let tex = null;
  if (rgba) {
    const img = downscale(rgba, bud.tex);
    const jpg = jpeg.encode({ width: img.w, height: img.h, data: img.data }, 80).data;
    tex = id + 'c';
    fs.writeFileSync(path.join(outDir, tex + '.jpg'), jpg);
    stats.tex += jpg.length;
  }
  index.push({ id, tex, band: t.band, c: ctr.map(v => +v.toFixed(2)), r: +Math.hypot(...ext).toFixed(1), tris: ni / 3 });
  stats.tiles++;
  if (ti % 200 === 0) console.log(`${ti}/${sel.length}`, JSON.stringify(stats));
}
const covered = [...perBuilding.entries()].filter(([, n]) => n >= MIN_TRIS).map(([k]) => B[k].id);
const fy = [...footY.values()].sort((a, b) => a - b), q = f => fy[Math.floor(f * (fy.length - 1))];
console.log(`lowest model vertex above the street level: p5 ${q(0.05).toFixed(2)} p50 ${q(0.5).toFixed(2)} p95 ${q(0.95).toFixed(2)} m`);
fs.writeFileSync(path.join(outDir, 'tiles.json'), JSON.stringify({ tiles: index }));
const med = (arr, k) => { const v = arr.map(x => x[k]).sort((p, q) => p - q); return v[Math.floor(v.length / 2)]; };
const info = {};
for (const k of perBuilding.keys()) {
  if ((perBuilding.get(k) || 0) < MIN_TRIS) continue;
  const t = (tops.get(k) || { a: [] }).a.slice().sort((p, q) => p - q);
  if (t.length < 4) continue;
  const h = Math.max(3, t[Math.floor(0.97 * (t.length - 1))]);
  const w = (walls.get(k) || { a: [] }).a, u = (ups.get(k) || { a: [] }).a.filter(x => x[0] > 0.7 * h);
  const wc = w.length >= 4 ? [med(w, 0), med(w, 1), med(w, 2)] : null;
  const rc = u.length >= 4 ? [med(u, 1), med(u, 2), med(u, 3)] : null;
  info[B[k].id] = [+h.toFixed(1), ...(wc || [-1, -1, -1]), ...(rc || [-1, -1, -1])];
}
fs.writeFileSync(path.join(outDir, 'photo_buildings.json'), JSON.stringify({ covered, info }));
console.log('done', JSON.stringify(stats), `geo ${(stats.geo / 1e6).toFixed(1)} MB tex ${(stats.tex / 1e6).toFixed(1)} MB`,
            `buildings with a model ${covered.length} of ${B.length}`);
