// Shared tile decoding for the Peak Road bake: b3dm -> Unity-space triangles with the
// carriageway carved out. Unity frame: x = east, y = up, z = north (metres from origin).
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';

const BASE = 'https://data.map.gov.hk/api/3d-data/3dtiles/f2/';
export const CACHE = process.env.TILE_CACHE || '../cache';
export const TRACK = JSON.parse(fs.readFileSync(process.env.TRACK || '../track.json', 'utf8'));
const CARVE_HALF = 4.4 - 0.3;  // hk-race RAIL_OFF minus margin
const CARVE_UP = 16.0;
// CARVE_RADIUS > 0: drop everything within this distance of the centreline (the near-road
// scenery is rebuilt from models: terrain, trees, buildings). 0: only the carriageway.
const CARVE_RADIUS = +(process.env.CARVE_RADIUS || 0);
const PADDING = Math.max(30, CARVE_RADIUS + 8);

const A = 6378137, F = 1 / 298.257223563, E2 = F * (2 - F);
const la = TRACK.origin.lat * Math.PI / 180, lo = TRACK.origin.lon * Math.PI / 180;
const N0 = A / Math.sqrt(1 - E2 * Math.sin(la) ** 2);
const O = [N0 * Math.cos(la) * Math.cos(lo), N0 * Math.cos(la) * Math.sin(lo), N0 * (1 - E2) * Math.sin(la)];
const RE = [-Math.sin(lo), Math.cos(lo), 0];
const RN = [-Math.sin(la) * Math.cos(lo), -Math.sin(la) * Math.sin(lo), Math.cos(la)];
const RU = [Math.cos(la) * Math.cos(lo), Math.cos(la) * Math.sin(lo), Math.sin(la)];

const P = TRACK.points; // [east, north, up]
const CELL = 20, segGrid = new Map();
for (let i = 0; i < P.length - 1; i++) {
  const x0 = Math.min(P[i][0], P[i + 1][0]) - PADDING, x1 = Math.max(P[i][0], P[i + 1][0]) + PADDING;
  const z0 = Math.min(P[i][1], P[i + 1][1]) - PADDING, z1 = Math.max(P[i][1], P[i + 1][1]) + PADDING;
  for (let gx = Math.floor(x0 / CELL); gx <= Math.floor(x1 / CELL); gx++)
    for (let gz = Math.floor(z0 / CELL); gz <= Math.floor(z1 / CELL); gz++) {
      const k = gx + ',' + gz; if (!segGrid.has(k)) segGrid.set(k, []); segGrid.get(k).push(i);
    }
}
export function roadAt(x, z) { // -> [distance to centreline, road height] or null
  const segs = segGrid.get(Math.floor(x / CELL) + ',' + Math.floor(z / CELL));
  if (!segs) return null;
  let best = null;
  for (const i of segs) {
    const a = P[i], b = P[i + 1], ex = b[0] - a[0], ez = b[1] - a[1];
    let t = ((x - a[0]) * ex + (z - a[1]) * ez) / (ex * ex + ez * ez); t = Math.max(0, Math.min(1, t));
    const d = Math.hypot(x - a[0] - ex * t, z - a[1] - ez * t);
    if (!best || d < best[0]) best = [d, a[2] + (b[2] - a[2]) * t];
  }
  return best;
}

export function cacheRead(rel) {
  return fs.readFileSync(path.join(CACHE, crypto.createHash('sha1').update(BASE + rel).digest('hex')));
}
function parseB3dm(buf) {
  const ftj = buf.readUInt32LE(12), ftb = buf.readUInt32LE(16), btj = buf.readUInt32LE(20), btb = buf.readUInt32LE(24);
  const glb = buf.subarray(28 + ftj + ftb + btj + btb);
  const jl = glb.readUInt32LE(12);
  return { g: JSON.parse(glb.subarray(20, 20 + jl).toString('utf8')), bin: glb.subarray(20 + jl + 8) };
}
function accessor(g, bin, i) {
  const a = g.accessors[i], bv = g.bufferViews[a.bufferView];
  const n = { SCALAR: 1, VEC2: 2, VEC3: 3 }[a.type];
  const T = { 5126: Float32Array, 5125: Uint32Array, 5123: Uint16Array, 5121: Uint8Array }[a.componentType];
  const off = (bv.byteOffset || 0) + (a.byteOffset || 0);
  return new T(new Uint8Array(bin.subarray(off, off + a.count * n * T.BYTES_PER_ELEMENT)).buffer);
}

// t: selection entry {url, M (column-major ECEF matrix of the tile), band}
export function decodeTile(t) {
  const { g, bin } = parseB3dm(cacheRead(t.url));
  const m = (r, c) => t.M[c * 4 + r];
  const pos = [], uv = [], idx = [];
  let texImage = null;
  for (const node of g.nodes) {
    if (node.mesh === undefined) continue;
    for (const prim of g.meshes[node.mesh].primitives) {
      const p = accessor(g, bin, prim.attributes.POSITION);
      const q = prim.attributes.TEXCOORD_0 !== undefined ? accessor(g, bin, prim.attributes.TEXCOORD_0) : null;
      const ix = accessor(g, bin, prim.indices);
      const base = pos.length / 3;
      for (let k = 0; k < p.length; k += 3) {
        const x = p[k], y = -p[k + 2], z = p[k + 1]; // glTF y-up -> z-up
        const X = m(0, 0) * x + m(0, 1) * y + m(0, 2) * z + m(0, 3) - O[0];
        const Y = m(1, 0) * x + m(1, 1) * y + m(1, 2) * z + m(1, 3) - O[1];
        const Z = m(2, 0) * x + m(2, 1) * y + m(2, 2) * z + m(2, 3) - O[2];
        pos.push(RE[0] * X + RE[1] * Y + RE[2] * Z, RU[0] * X + RU[1] * Y + RU[2] * Z, RN[0] * X + RN[1] * Y + RN[2] * Z);
      }
      if (q) for (let k = 0; k < q.length; k++) uv.push(q[k]); else for (let k = 0; k < p.length / 3 * 2; k++) uv.push(0);
      for (let k = 0; k < ix.length; k++) idx.push(ix[k] + base);
      const ti = g.materials?.[prim.material]?.pbrMetallicRoughness?.baseColorTexture?.index;
      if (ti !== undefined) {
        const img = g.images[g.textures[ti].source], bv = g.bufferViews[img.bufferView];
        texImage = bin.subarray(bv.byteOffset || 0, (bv.byteOffset || 0) + bv.byteLength);
      }
    }
  }
  const trisIn = idx.length / 3;
  const kept = [];
  for (let k = 0; k < idx.length; k += 3) {
    const a = idx[k] * 3, b = idx[k + 1] * 3, c = idx[k + 2] * 3;
    const cx = (pos[a] + pos[b] + pos[c]) / 3, cy = (pos[a + 1] + pos[b + 1] + pos[c + 1]) / 3, cz = (pos[a + 2] + pos[b + 2] + pos[c + 2]) / 3;
    const r = roadAt(cx, cz);
    if (r && (r[0] < CARVE_RADIUS || (r[0] < CARVE_HALF && cy < r[1] + CARVE_UP))) continue;
    kept.push(idx[k], idx[k + 1], idx[k + 2]);
  }
  const mn = [Infinity, Infinity, Infinity], mx = [-Infinity, -Infinity, -Infinity];
  for (let k = 0; k < pos.length; k += 3) for (let d = 0; d < 3; d++) { mn[d] = Math.min(mn[d], pos[k + d]); mx[d] = Math.max(mx[d], pos[k + d]); }
  const ctr = mn.map((v, d) => (v + mx[d]) / 2);
  const local = new Float32Array(pos.length);
  for (let k = 0; k < pos.length; k++) local[k] = pos[k] - ctr[k % 3];
  return { local, uv: new Float32Array(uv), idx: new Uint32Array(kept), ctr, mn, mx, texImage, trisIn, carved: trisIn - kept.length / 3 };
}
