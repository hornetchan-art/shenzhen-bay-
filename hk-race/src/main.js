// Peak Road time trial on the Hong Kong Lands Department photomesh.
//
// World frame (three.js, Y-up): x = east, y = up, z = -north, in metres from the
// track origin. The LandsD tiles are in ECEF; tiles.group carries ECEF -> local.
//
// Layers:
//   1. a clean, freshly laid road mesh (drivable surface + collision reference)
//   2. the photomesh on both sides, with the strip under the new road cut away
//   3. guardrails as hard collision walls
//   4. detail: lines, kerbs, posts, street lamps, gates

import * as THREE from 'three';
import { TilesRenderer } from '3d-tiles-renderer';
import { GLTFExtensionsPlugin } from '3d-tiles-renderer/plugins';
import { KTX2Loader } from 'three/examples/jsm/loaders/KTX2Loader.js';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';

const TILESET = 'https://data.map.gov.hk/api/3d-data/3dtiles/f2/tileset.json';
const API_KEY = '3967f8f365694e0798af3e7678509421'; // public example key from the CSDI API page

const ROAD_HALF = 3.8;        // carriageway half width (m)
const KERB = 0.45;            // kerb strip outside the edge line
const RAIL_OFF = ROAD_HALF + KERB + 0.15;
const CAR_HALF_W = 1.02;
const START_S = 24;
const isPhone = matchMedia('(pointer: coarse)').matches || innerWidth < 820;

const $ = id => document.getElementById(id);
const hud = { speed: $('speed'), time: $('time'), cp: $('cp'), best: $('best'), msg: $('msg'), load: $('load') };

// ---------------------------------------------------------------- renderer
const renderer = new THREE.WebGLRenderer({ antialias: !isPhone, powerPreference: 'high-performance' });
renderer.setPixelRatio(Math.min(devicePixelRatio, isPhone ? 1.5 : 2));
renderer.setSize(innerWidth, innerHeight);
document.body.prepend(renderer.domElement);

const SKY = new THREE.Color('#bcd2e3');
const scene = new THREE.Scene();
scene.background = SKY;
scene.fog = new THREE.Fog(SKY, 350, isPhone ? 2200 : 3200);
scene.add(new THREE.HemisphereLight(0xeef4ff, 0x5d6b52, 2.2));
const sun = new THREE.DirectionalLight(0xfff3e0, 1.6);
sun.position.set(-300, 500, 200);
scene.add(sun);

{
  const pm = new THREE.PMREMGenerator(renderer);
  scene.environment = pm.fromScene(new RoomEnvironment(), 0.04).texture; // reflections for the car paint
}

// Cache every 3D tile on the phone (Service Worker + Cache Storage): the first drive
// downloads, later drives load from local storage.
if ('serviceWorker' in navigator) {
  navigator.serviceWorker.register('sw.js').catch(e => console.warn('sw', e));
  navigator.storage?.persist?.();
}

const camera = new THREE.PerspectiveCamera(62, innerWidth / innerHeight, 0.3, 12000);
addEventListener('resize', () => {
  camera.aspect = innerWidth / innerHeight; camera.updateProjectionMatrix();
  renderer.setSize(innerWidth, innerHeight);
});

// ---------------------------------------------------------------- geodesy
const A = 6378137, F = 1 / 298.257223563, E2 = F * (2 - F);
function ecefFrame(latDeg, lonDeg) {
  const la = latDeg * Math.PI / 180, lo = lonDeg * Math.PI / 180;
  const n = A / Math.sqrt(1 - E2 * Math.sin(la) ** 2);
  const o = [n * Math.cos(la) * Math.cos(lo), n * Math.cos(la) * Math.sin(lo), n * (1 - E2) * Math.sin(la)];
  const e = [-Math.sin(lo), Math.cos(lo), 0];
  const nn = [-Math.sin(la) * Math.cos(lo), -Math.sin(la) * Math.sin(lo), Math.cos(la)];
  const u = [Math.cos(la) * Math.cos(lo), Math.cos(la) * Math.sin(lo), Math.sin(la)];
  // local = S * R * (ecef - o), S: (e, n, u) -> (x=e, y=u, z=-n)
  const rows = [e, u, nn.map(v => -v)];
  const t = rows.map(r => -(r[0] * o[0] + r[1] * o[1] + r[2] * o[2]));
  return new THREE.Matrix4().set(
    rows[0][0], rows[0][1], rows[0][2], t[0],
    rows[1][0], rows[1][1], rows[1][2], t[1],
    rows[2][0], rows[2][1], rows[2][2], t[2],
    0, 0, 0, 1);
}

// ---------------------------------------------------------------- track
const track = await (await fetch('track.json')).json();
const STEP = track.step;
const P = track.points.map(([e, n, u]) => new THREE.Vector3(e, u, -n)); // world coords
const N = P.length;
const S = new Float32Array(N);
for (let i = 1; i < N; i++) S[i] = S[i - 1] + Math.hypot(P[i].x - P[i - 1].x, P[i].z - P[i - 1].z);
const LENGTH = S[N - 1];
const FINISH_S = LENGTH - 24;
const CHECKPOINTS = [1000, 2000, 3000].filter(s => s < FINISH_S - 200);

// horizontal tangent / right vectors per point
const TAN = [], RIGHT = [];
for (let i = 0; i < N; i++) {
  const a = P[Math.max(0, i - 2)], b = P[Math.min(N - 1, i + 2)];
  const t = new THREE.Vector3(b.x - a.x, 0, b.z - a.z).normalize();
  TAN.push(t); RIGHT.push(new THREE.Vector3(-t.z, 0, t.x));
}

function edgePoint(i, off, dy = 0) {
  return new THREE.Vector3(P[i].x + RIGHT[i].x * off, P[i].y + dy, P[i].z + RIGHT[i].z * off);
}

// ---- 1. road surface texture (procedural asphalt + HK markings)
function roadTexture() {
  const c = document.createElement('canvas'); c.width = 256; c.height = 512;
  const g = c.getContext('2d');
  g.fillStyle = '#4a4b4d'; g.fillRect(0, 0, 256, 512);
  const img = g.getImageData(0, 0, 256, 512);
  for (let k = 0; k < img.data.length; k += 4) {
    const v = (Math.random() - 0.5) * 34 + (Math.random() < 0.02 ? 25 : 0);
    img.data[k] += v; img.data[k + 1] += v; img.data[k + 2] += v + 1;
  }
  g.putImageData(img, 0, 0);
  // tyre tracks (slightly darker, smoother)
  g.fillStyle = 'rgba(25,25,28,0.18)';
  for (const x of [48, 88, 168, 208]) g.fillRect(x - 10, 0, 20, 512);
  const W = 256 / (2 * (ROAD_HALF + KERB));
  const X = m => (m + ROAD_HALF + KERB) * W;
  // yellow kerb lines (no stopping) and white edge lines
  g.fillStyle = '#d8b23a'; g.fillRect(X(-ROAD_HALF) - 4, 0, 3, 512); g.fillRect(X(ROAD_HALF) + 1, 0, 3, 512);
  g.fillStyle = '#e9e9e6'; g.fillRect(X(-ROAD_HALF) + 2, 0, 4, 512); g.fillRect(X(ROAD_HALF) - 6, 0, 4, 512);
  // double white centre line (no overtaking on Peak Road)
  g.fillRect(X(0) - 6, 0, 4, 512); g.fillRect(X(0) + 2, 0, 4, 512);
  // kerb stones
  g.fillStyle = '#9a9890'; g.fillRect(0, 0, X(-ROAD_HALF) - 5, 512); g.fillRect(X(ROAD_HALF) + 5, 0, 256, 512);
  for (let y = 0; y < 512; y += 32) { g.fillStyle = '#7d7b74'; g.fillRect(0, y, X(-ROAD_HALF) - 5, 2); g.fillRect(X(ROAD_HALF) + 5, y, 256, 2); }
  const t = new THREE.CanvasTexture(c);
  t.wrapS = THREE.ClampToEdgeWrapping; t.wrapT = THREE.RepeatWrapping;
  t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = renderer.capabilities.getMaxAnisotropy();
  return t;
}

function stripMesh(offsets, dys, material, vScale) {
  // generic ribbon along the track: offsets[k], dys[k] define the cross-section
  const cols = offsets.length, pos = [], uv = [], idx = [];
  for (let i = 0; i < N; i++) for (let k = 0; k < cols; k++) {
    const p = edgePoint(i, offsets[k], dys[k]);
    pos.push(p.x, p.y, p.z); uv.push(k / (cols - 1), S[i] / vScale);
  }
  for (let i = 0; i < N - 1; i++) for (let k = 0; k < cols - 1; k++) {
    const a = i * cols + k, b = a + 1, c = a + cols, d = c + 1;
    idx.push(a, b, c, b, d, c); // counter-clockwise seen from above (normal up)
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setIndex(idx); g.computeVertexNormals();
  return new THREE.Mesh(g, material);
}

const ROAD_LIFT = 0.12;
const road = stripMesh(
  [-(ROAD_HALF + KERB), -ROAD_HALF, 0, ROAD_HALF, ROAD_HALF + KERB],
  [ROAD_LIFT + 0.12, ROAD_LIFT, ROAD_LIFT + 0.06, ROAD_LIFT, ROAD_LIFT + 0.12],
  new THREE.MeshLambertMaterial({ map: roadTexture(), color: 0xd8d8d8 }), 9);
// fix uv.x so the texture maps by metres across, not by column
{
  const uv = road.geometry.attributes.uv, offs = [-(ROAD_HALF + KERB), -ROAD_HALF, 0, ROAD_HALF, ROAD_HALF + KERB];
  for (let i = 0; i < uv.count; i++) uv.setX(i, (offs[i % 5] + ROAD_HALF + KERB) / (2 * (ROAD_HALF + KERB)));
}
scene.add(road);
// skirts hide any gap between the new road and the photomesh below it
for (const side of [-1, 1]) {
  const o = side * (ROAD_HALF + KERB);
  scene.add(stripMesh([o, o], [ROAD_LIFT + 0.12, -4], new THREE.MeshLambertMaterial({ color: 0x6f6d66, side: THREE.DoubleSide }), 10));
}

// ---- 3. guardrails (collision walls) + posts
const railMat = new THREE.MeshLambertMaterial({ color: 0xc9ccd0, side: THREE.DoubleSide });
for (const side of [-1, 1]) {
  const o = side * RAIL_OFF;
  scene.add(stripMesh([o, o, o], [0.45, 0.62, 0.85], railMat, 4));
}
{
  const post = new THREE.BoxGeometry(0.12, 0.95, 0.12); post.translate(0, 0.47, 0);
  const every = 2; // samples (= 4 m)
  const count = Math.ceil(N / every) * 2;
  const im = new THREE.InstancedMesh(post, new THREE.MeshLambertMaterial({ color: 0x8b8f94 }), count);
  const m = new THREE.Matrix4(); let k = 0;
  for (let i = 0; i < N; i += every) for (const side of [-1, 1]) {
    const p = edgePoint(i, side * (RAIL_OFF + 0.08));
    im.setMatrixAt(k++, m.makeTranslation(p.x, p.y, p.z));
  }
  im.count = k; scene.add(im);
}

// ---- 4. street lamps every ~36 m, alternating sides
{
  const pole = new THREE.CylinderGeometry(0.08, 0.12, 7.5, 6); pole.translate(0, 3.75, 0);
  const arm = new THREE.BoxGeometry(0.1, 0.1, 1.6); arm.translate(0, 7.4, -0.8);
  const head = new THREE.BoxGeometry(0.35, 0.16, 0.6); head.translate(0, 7.3, -1.55);
  const ims = [[pole, 0x6d7278], [arm, 0x6d7278], [head, 0xfff2c0]].map(([g, c]) =>
    new THREE.InstancedMesh(g, new THREE.MeshLambertMaterial({ color: c, emissive: c === 0xfff2c0 ? 0x554a20 : 0 }), Math.ceil(N / 18)));
  const m = new THREE.Matrix4(), q = new THREE.Quaternion(), up = new THREE.Vector3(0, 1, 0); let k = 0;
  for (let i = 9, n = 0; i < N - 9; i += 18, n++) {
    const side = n % 2 ? 1 : -1;
    const p = edgePoint(i, side * (RAIL_OFF + 0.6));
    // arm points toward the road centre
    const toRoad = RIGHT[i].clone().multiplyScalar(-side);
    q.setFromAxisAngle(up, Math.atan2(-toRoad.x, -toRoad.z));
    m.compose(p, q, new THREE.Vector3(1, 1, 1));
    ims.forEach(im => im.setMatrixAt(k, m)); k++;
  }
  ims.forEach(im => { im.count = k; scene.add(im); });
}

// ---- 4. gates: start, checkpoints, finish
function label(text, bg, fg = '#fff') {
  const c = document.createElement('canvas'); c.width = 512; c.height = 96;
  const g = c.getContext('2d'); g.fillStyle = bg; g.fillRect(0, 0, 512, 96);
  g.fillStyle = fg; g.font = 'bold 54px system-ui, "PingFang SC", "Noto Sans CJK SC", sans-serif';
  g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText(text, 256, 50);
  const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; return t;
}
const gates = [];
function gate(s, text, color) {
  const i = Math.min(N - 1, Math.round(s / STEP));
  const grp = new THREE.Group();
  const w = 2 * RAIL_OFF + 0.6, h = 5.2;
  const pm = new THREE.MeshLambertMaterial({ color });
  for (const side of [-1, 1]) {
    const pil = new THREE.Mesh(new THREE.BoxGeometry(0.4, h, 0.4), pm);
    pil.position.set(side * w / 2, h / 2, 0); grp.add(pil);
  }
  const ban = new THREE.Mesh(new THREE.BoxGeometry(w + 0.4, 1.1, 0.25),
    [pm, pm, pm, pm, new THREE.MeshBasicMaterial({ map: label(text, '#' + new THREE.Color(color).getHexString()) }),
      new THREE.MeshBasicMaterial({ map: label(text, '#' + new THREE.Color(color).getHexString()) })]);
  ban.position.y = h - 0.3; grp.add(ban);
  grp.position.copy(P[i]); grp.position.y += ROAD_LIFT;
  grp.rotation.y = Math.atan2(-TAN[i].x, -TAN[i].z);
  scene.add(grp); gates.push(grp);
  return grp;
}
gate(START_S, '起点 START · 山顶道', 0x1d4f7a);
CHECKPOINTS.forEach((s, k) => gate(s, `检查点 ${k + 1}`, 0x0f8a74));
gate(FINISH_S, '终点 FINISH · 山顶', 0xb3262c);

// ---------------------------------------------------------------- 2. photomesh with the road strip cut out
// Top-down mask (1 px = 1 m): R = inside carriageway, G = road height (8 bit over the track range).
let minE = Infinity, maxE = -Infinity, minN = Infinity, maxN = -Infinity, minZ = Infinity, maxZ = -Infinity;
for (const p of P) {
  minE = Math.min(minE, p.x); maxE = Math.max(maxE, p.x);
  minN = Math.min(minN, -p.z); maxN = Math.max(maxN, -p.z);
  minZ = Math.min(minZ, p.y); maxZ = Math.max(maxZ, p.y);
}
minE -= 20; maxE += 20; minN -= 20; maxN += 20;
const MW = Math.ceil(maxE - minE), MH = Math.ceil(maxN - minN);
const maskCanvas = document.createElement('canvas'); maskCanvas.width = MW; maskCanvas.height = MH;
{
  const g = maskCanvas.getContext('2d');
  const hc = document.createElement('canvas'); hc.width = MW; hc.height = MH;
  const h = hc.getContext('2d');
  const XY = p => [p.x - minE, maxN - (-p.z)];
  h.lineCap = 'round'; h.lineWidth = 2 * RAIL_OFF + 8;
  for (let i = 0; i < N - 1; i++) {
    const v = Math.round(255 * ((P[i].y + P[i + 1].y) / 2 - minZ) / (maxZ - minZ));
    h.strokeStyle = `rgb(0,${v},0)`; h.beginPath(); h.moveTo(...XY(P[i])); h.lineTo(...XY(P[i + 1])); h.stroke();
  }
  g.fillStyle = '#000'; g.fillRect(0, 0, MW, MH);
  g.strokeStyle = '#f00'; g.lineCap = 'round'; g.lineJoin = 'round'; g.lineWidth = 2 * RAIL_OFF - 0.6;
  g.beginPath(); g.moveTo(...XY(P[0])); for (let i = 1; i < N; i++) g.lineTo(...XY(P[i])); g.stroke();
  const a = g.getImageData(0, 0, MW, MH), b = h.getImageData(0, 0, MW, MH);
  for (let k = 0; k < a.data.length; k += 4) a.data[k + 1] = b.data[k + 1];
  g.putImageData(a, 0, 0);
}
const maskTex = new THREE.CanvasTexture(maskCanvas);
maskTex.minFilter = maskTex.magFilter = THREE.LinearFilter; maskTex.generateMipmaps = false;
const carveUniforms = {
  uMask: { value: maskTex },
  uMaskMin: { value: new THREE.Vector2(minE, minN) },
  uMaskSize: { value: new THREE.Vector2(MW, MH) },
  uZ: { value: new THREE.Vector2(minZ, maxZ - minZ) },
};
function carve(material) {
  if (material.userData.carved) return;
  material.userData.carved = true;
  material.onBeforeCompile = sh => {
    Object.assign(sh.uniforms, carveUniforms);
    sh.vertexShader = sh.vertexShader
      .replace('void main() {', 'varying vec3 vCarveW;\nvoid main() {')
      .replace('#include <project_vertex>', '#include <project_vertex>\n vCarveW = (modelMatrix * vec4(transformed, 1.0)).xyz;');
    sh.fragmentShader = sh.fragmentShader
      .replace('void main() {', `varying vec3 vCarveW;
uniform sampler2D uMask; uniform vec2 uMaskMin; uniform vec2 uMaskSize; uniform vec2 uZ;
void main() {
  vec2 muv = (vec2(vCarveW.x, -vCarveW.z) - uMaskMin) / uMaskSize;
  if (all(greaterThan(muv, vec2(0.0))) && all(lessThan(muv, vec2(1.0)))) {
    vec4 m = texture2D(uMask, muv);
    float rz = uZ.x + m.g * uZ.y;
    // clear the whole column over the carriageway (parked cars, signs, overhanging canopy)
    if (m.r > 0.5 && vCarveW.y < rz + 16.0) discard;
  }`);
  };
  material.customProgramCacheKey = () => 'peak-carve';
  material.needsUpdate = true;
}

const tiles = new TilesRenderer(TILESET);
tiles.registerPlugin({ name: 'CSDI_KEY', preprocessURL: url => {
  const u = new URL(url); if (!u.searchParams.has('key')) u.searchParams.set('key', API_KEY); return u.toString();
} });
const ktx = new KTX2Loader().setTranscoderPath('basis/').detectSupport(renderer);
// The LandsD tiles reference KTX2 images by mimeType only (no KHR_texture_basisu),
// which three's GLTFLoader would hand to the browser image decoder. Route them to KTX2Loader.
class KTX2MimeTexture {
  constructor(parser) { this.parser = parser; this.name = 'LANDSD_ktx2_mime'; }
  loadTexture(textureIndex) {
    const json = this.parser.json, tex = json.textures[textureIndex];
    const img = tex && json.images[tex.source];
    if (!img || img.mimeType !== 'image/ktx2' || !this.parser.options.ktx2Loader) return null;
    return this.parser.loadTextureImage(textureIndex, tex.source, this.parser.options.ktx2Loader);
  }
}
tiles.registerPlugin(new GLTFExtensionsPlugin({ ktxLoader: ktx, plugins: [p => new KTX2MimeTexture(p)] }));
// Some mid-level LandsD tiles are enormous (6-96 MB, up to 2.5 M triangles each) and were
// the main reason the road took so long to appear. heavy.json lists the ones along Peak Road;
// we drop their content so the renderer goes straight to their (small) children.
const HEAVY = new Set(await (await fetch('heavy.json')).json());
tiles.registerPlugin({ name: 'SKIP_HEAVY', preprocessNode(tile) {
  const uri = tile.content?.uri;
  if (!uri || !tile.children?.length) return;
  const abs = new URL(uri, tile.internal.basePath + '/').toString().split('?')[0];
  const rel = abs.split('/3dtiles/f2/')[1];
  if (rel && HEAVY.has(rel)) {
    delete tile.content;
    Object.assign(tile.internal, { hasContent: false, hasRenderableContent: false, hasUnrenderableContent: false });
  }
} });
tiles.errorTarget = isPhone ? 14 : 8;
tiles.lruCache.maxBytesSize = (isPhone ? 260 : 600) * 1024 * 1024;
tiles.lruCache.minBytesSize = (isPhone ? 160 : 400) * 1024 * 1024;
tiles.displayActiveTiles = true;   // keep coarse parents visible while children stream in (no holes)
tiles.loadSiblings = true;
tiles.downloadQueue.maxJobs = isPhone ? 16 : 24;
tiles.group.matrixAutoUpdate = false;
tiles.group.matrix.copy(ecefFrame(track.origin.lat, track.origin.lon));
tiles.group.updateMatrixWorld(true);
tiles.setCamera(camera);
tiles.setResolutionFromRenderer(camera, renderer);
let tilesLoaded = 0;
tiles.addEventListener('load-model', ({ scene: s }) => {
  tilesLoaded++;
  s.traverse(o => { if (o.material) (Array.isArray(o.material) ? o.material : [o.material]).forEach(carve); });
});
scene.add(tiles.group);

// ---------------------------------------------------------------- car: U9 Xtreme-style hypercar
// Hand-built stylised model from public dimensions (L 4966 / W 2029 / H 1295 mm, wheelbase
// 2900 mm, 20" wheels). No manufacturer meshes or logos are used.
function makeHypercar() {
  const g = new THREE.Group();
  const paint = new THREE.MeshStandardMaterial({ color: 0x0d0f12, metalness: 0.6, roughness: 0.28 });
  const accent = new THREE.MeshStandardMaterial({ color: 0xff6a13, metalness: 0.3, roughness: 0.35 });
  const carbon = new THREE.MeshStandardMaterial({ color: 0x1c1e22, metalness: 0.2, roughness: 0.55 });
  const glass = new THREE.MeshStandardMaterial({ color: 0x0a1218, metalness: 0.9, roughness: 0.08 });
  const tyre = new THREE.MeshStandardMaterial({ color: 0x111111, roughness: 0.9 });
  const rim = new THREE.MeshStandardMaterial({ color: 0x9aa0a6, metalness: 0.85, roughness: 0.3 });
  const L = 4.966, W = 2.029;

  // body: side silhouette extruded across the width (built along +x = rear, then rotated)
  const side = new THREE.Shape([
    [-2.48, 0.16], [-2.50, 0.36], [-2.42, 0.47], [-1.95, 0.60], [-1.30, 0.74], [-0.95, 0.80],
    [-0.15, 1.10], [0.55, 1.12], [1.35, 1.00], [2.05, 0.93], [2.48, 0.90], [2.50, 0.55],
    [2.40, 0.30], [2.05, 0.16],
  ].map(([x, y]) => new THREE.Vector2(x, y)));
  const bodyGeo = new THREE.ExtrudeGeometry(side, { depth: W - 0.24, bevelEnabled: true, bevelThickness: 0.12,
    bevelSize: 0.1, bevelSegments: 3, curveSegments: 4 });
  bodyGeo.translate(0, 0, -(W - 0.24) / 2);
  const body = new THREE.Mesh(bodyGeo, paint); g.add(body);

  // glass canopy (narrower, sits on the body)
  const cano = new THREE.Shape([[-0.98, 0.79], [-0.15, 1.15], [0.55, 1.17], [1.30, 1.01], [1.30, 0.92], [-0.98, 0.74]]
    .map(([x, y]) => new THREE.Vector2(x, y)));
  const canoGeo = new THREE.ExtrudeGeometry(cano, { depth: 1.42, bevelEnabled: true, bevelThickness: 0.06, bevelSize: 0.06, bevelSegments: 2 });
  canoGeo.translate(0, 0.02, -0.71);
  g.add(new THREE.Mesh(canoGeo, glass));

  // side intakes, splitter, diffuser
  for (const s of [-1, 1]) {
    const intake = new THREE.Mesh(new THREE.BoxGeometry(0.9, 0.28, 0.06), carbon);
    intake.position.set(0.55, 0.52, s * (W / 2 + 0.005)); intake.rotation.z = -0.18; g.add(intake);
    const stripe = new THREE.Mesh(new THREE.BoxGeometry(3.4, 0.04, 0.02), accent);
    stripe.position.set(0.1, 0.34, s * (W / 2 + 0.01)); g.add(stripe);
  }
  const splitter = new THREE.Mesh(new THREE.BoxGeometry(0.35, 0.04, W + 0.04), carbon); splitter.position.set(-2.42, 0.14, 0); g.add(splitter);
  const diff = new THREE.Mesh(new THREE.BoxGeometry(0.5, 0.12, W - 0.3), carbon); diff.position.set(2.42, 0.2, 0); g.add(diff);
  for (let k = -3; k <= 3; k++) { // diffuser fins
    const fin = new THREE.Mesh(new THREE.BoxGeometry(0.4, 0.16, 0.025), carbon); fin.position.set(2.5, 0.24, k * 0.24); g.add(fin);
  }

  // Xtreme rear wing on swan-neck struts
  const wing = new THREE.Mesh(new THREE.BoxGeometry(0.42, 0.05, W + 0.08), carbon);
  wing.position.set(2.18, 1.42, 0); wing.rotation.z = 0.12; g.add(wing);
  for (const s of [-1, 1]) {
    const plate = new THREE.Mesh(new THREE.BoxGeometry(0.5, 0.26, 0.03), accent); plate.position.set(2.18, 1.38, s * (W / 2 + 0.05)); g.add(plate);
    const strut = new THREE.Mesh(new THREE.BoxGeometry(0.08, 0.5, 0.05), carbon); strut.position.set(2.05, 1.16, s * 0.45); strut.rotation.z = 0.35; g.add(strut);
  }

  // lights: thin X-shaped daytime running lights at the front, full-width bar at the rear
  const drl = new THREE.MeshBasicMaterial({ color: 0xeaf6ff });
  for (const s of [-1, 1]) for (const a of [0.45, -0.45]) {
    const l = new THREE.Mesh(new THREE.BoxGeometry(0.03, 0.03, 0.42), drl);
    l.position.set(-2.38, 0.5, s * 0.68); l.rotation.x = a; g.add(l);
  }
  // the extrude bevel pushes the tail out to x ~= 2.6, so the light bar sits just behind it
  const tail = new THREE.Mesh(new THREE.BoxGeometry(0.03, 0.07, W - 0.1), new THREE.MeshBasicMaterial({ color: 0xff2a2a }));
  tail.position.set(2.63, 0.78, 0); g.add(tail);
  const plate = new THREE.Mesh(new THREE.BoxGeometry(0.02, 0.12, 0.44), new THREE.MeshBasicMaterial({ color: 0xffd400 }));
  plate.position.set(2.63, 0.45, 0); g.add(plate); // HK rear plates are yellow

  // 20" wheels, wide tyres, orange calipers
  const tg = new THREE.CylinderGeometry(0.355, 0.355, 0.32, 20); tg.rotateX(Math.PI / 2);
  const rg = new THREE.CylinderGeometry(0.26, 0.26, 0.33, 10); rg.rotateX(Math.PI / 2);
  const cg = new THREE.BoxGeometry(0.16, 0.2, 0.06);
  g.userData.wheels = [];
  for (const [x, s] of [[-1.45, -1], [-1.45, 1], [1.45, -1], [1.45, 1]]) {
    const wgp = new THREE.Group(); wgp.position.set(x, 0.355, s * (W / 2 - 0.17));
    wgp.add(new THREE.Mesh(tg, tyre), new THREE.Mesh(rg, rim));
    const cal = new THREE.Mesh(cg, accent); cal.position.set(0.12, 0.08, -s * 0.05); wgp.add(cal);
    g.add(wgp); g.userData.wheels.push(wgp);
  }
  // model is built nose toward -x; the game uses local -z as forward
  const root = new THREE.Group(); g.rotation.y = -Math.PI / 2; root.add(g);
  root.userData.wheels = g.userData.wheels;
  return root;
}
const car = makeHypercar();
scene.add(car);
// a soft blob shadow keeps the car visually on the road
{
  const c = document.createElement('canvas'); c.width = c.height = 64;
  const x = c.getContext('2d'), gr = x.createRadialGradient(32, 32, 4, 32, 32, 32);
  gr.addColorStop(0, 'rgba(0,0,0,.55)'); gr.addColorStop(1, 'rgba(0,0,0,0)'); x.fillStyle = gr; x.fillRect(0, 0, 64, 64);
  const sh = new THREE.Mesh(new THREE.PlaneGeometry(2.6, 5.6), new THREE.MeshBasicMaterial({ map: new THREE.CanvasTexture(c), transparent: true, depthWrite: false }));
  sh.rotation.x = -Math.PI / 2; sh.position.y = 0.03; car.add(sh);
}

// ---------------------------------------------------------------- physics (arcade)
const st = { x: 0, z: 0, yaw: 0, v: 0, steer: 0, idx: 0, s: 0, d: 0, y: 0, grade: 0, shake: 0 };
function trackQuery(x, z, hint) {
  let best = null;
  const lo = Math.max(0, hint - 25), hi = Math.min(N - 2, hint + 25);
  for (let i = lo; i <= hi; i++) {
    const a = P[i], b = P[i + 1];
    const ex = b.x - a.x, ez = b.z - a.z, L2 = ex * ex + ez * ez;
    let t = ((x - a.x) * ex + (z - a.z) * ez) / L2; t = Math.max(0, Math.min(1, t));
    const px = a.x + ex * t, pz = a.z + ez * t, dd = (x - px) ** 2 + (z - pz) ** 2;
    if (!best || dd < best.dd) best = { i, t, dd, px, pz };
  }
  const { i, t } = best;
  const r = RIGHT[i].clone().lerp(RIGHT[i + 1], t).normalize();
  return {
    idx: i, s: S[i] + (S[i + 1] - S[i]) * t,
    d: (x - best.px) * r.x + (z - best.pz) * r.z,
    y: P[i].y + (P[i + 1].y - P[i].y) * t,
    grade: (P[i + 1].y - P[i].y) / Math.max(0.01, S[i + 1] - S[i]),
    tan: TAN[i].clone().lerp(TAN[i + 1], t).normalize(),
  };
}
function reset(sPos = 8) {
  const i = Math.round(sPos / STEP);
  st.x = P[i].x; st.z = P[i].z; st.idx = i; st.v = 0; st.steer = 0;
  st.yaw = Math.atan2(-TAN[i].x, -TAN[i].z);
  race.state = 'ready'; race.t = 0; race.cp = 0;
  hud.msg.textContent = '踩油门出发'; hud.msg.style.display = 'block';
}

const input = { gas: false, brake: false, left: false, right: false };
const keys = { ArrowUp: 'gas', KeyW: 'gas', ArrowDown: 'brake', KeyS: 'brake', Space: 'brake',
  ArrowLeft: 'left', KeyA: 'left', ArrowRight: 'right', KeyD: 'right' };
addEventListener('keydown', e => { if (keys[e.code]) { input[keys[e.code]] = true; e.preventDefault(); } if (e.code === 'KeyR') reset(); });
addEventListener('keyup', e => { if (keys[e.code]) input[keys[e.code]] = false; });
for (const [id, k] of [['bl', 'left'], ['br', 'right'], ['bg', 'gas'], ['bb', 'brake']]) {
  const el = $(id);
  const on = e => { e.preventDefault(); input[k] = true; el.classList.add('on'); };
  const off = e => { e.preventDefault(); input[k] = false; el.classList.remove('on'); };
  el.addEventListener('pointerdown', on); el.addEventListener('pointerup', off);
  el.addEventListener('pointercancel', off); el.addEventListener('pointerleave', off);
}
$('reset').onclick = () => reset();

const race = { state: 'ready', t: 0, cp: 0, best: +localStorage.getItem('peakroad.best') || 0 };
const fmt = t => `${Math.floor(t / 60)}:${(t % 60).toFixed(2).padStart(5, '0')}`;
if (race.best) hud.best.textContent = '最佳 ' + fmt(race.best);

// hypercar on a mountain road: ~2.4 s to 100 km/h, limited to ~250 km/h by drag
const VMAX = 72, VREV = 7;
function step(dt) {
  // steering: smoothed, less lock at speed
  const target = (input.left ? 1 : 0) - (input.right ? 1 : 0);
  st.steer += (target - st.steer) * Math.min(1, dt * (target ? 5 : 8));
  const fwd = new THREE.Vector3(-Math.sin(st.yaw), 0, -Math.cos(st.yaw));
  const q0 = trackQuery(st.x, st.z, st.idx);
  const slope = q0.grade * fwd.dot(q0.tan); // + when climbing in the driving direction

  let a = 0;
  if (input.gas) a += st.v < 0 ? 16 : 13 * (1 - Math.max(0, st.v) / VMAX) + 2.5;
  if (input.brake) a -= st.v > 0.5 ? 19 : (st.v > -VREV ? 4 : 0);
  a -= Math.sign(st.v) * (0.3 + 0.0016 * st.v * st.v);
  a -= 9.81 * slope * 0.55; // the climb is felt but softened for fun
  st.v += a * dt;
  if (!input.gas && !input.brake && Math.abs(st.v) < 0.25) st.v = 0;

  const maxSteer = 0.55 / (1 + Math.abs(st.v) / 14);
  st.yaw += st.v * Math.tan(st.steer * maxSteer) / 2.7 * dt;
  st.x += -Math.sin(st.yaw) * st.v * dt;
  st.z += -Math.cos(st.yaw) * st.v * dt;

  // guardrail collision: hard wall at RAIL_OFF
  let q = trackQuery(st.x, st.z, st.idx);
  const lim = RAIL_OFF - CAR_HALF_W - 0.05;
  if (Math.abs(q.d) > lim) {
    const r = RIGHT[q.idx], sgn = Math.sign(q.d), over = Math.abs(q.d) - lim;
    st.x -= r.x * sgn * over; st.z -= r.z * sgn * over;
    const tanYaw = Math.atan2(-q.tan.x, -q.tan.z);
    let rel = Math.atan2(Math.sin(st.yaw - tanYaw), Math.cos(st.yaw - tanYaw));
    const into = -Math.sin(rel) * Math.sign(st.v) * sgn; // > 0 when heading into this wall
    if (into > 0) {
      // speed loss scales with how square the hit is; grazing the rail costs little
      const impact = Math.abs(Math.sin(rel));
      st.v *= 1 - Math.min(0.65, impact * 1.4);
      rel *= 0.3; st.yaw = tanYaw + rel;
      if (impact > 0.08) st.shake = Math.min(1, 0.2 + impact * 2);
    }
    st.v *= 1 - 0.6 * dt; // scraping along the rail
    q = trackQuery(st.x, st.z, st.idx);
  }
  // off either end of the road
  if (q.s <= 0.5 && st.v < 0) st.v = 0;
  if (q.s >= LENGTH - 1 && st.v > 0) st.v = Math.min(st.v, 2);
  Object.assign(st, { idx: q.idx, s: q.s, d: q.d, y: q.y, grade: slope });

  // race logic
  const tanYaw = Math.atan2(-q.tan.x, -q.tan.z);
  const wrongWay = Math.cos(st.yaw - tanYaw) < -0.3 && st.v > 3;
  if (race.state === 'ready' && st.s > START_S && st.s < START_S + 30) { race.state = 'run'; race.t = 0; hud.msg.style.display = 'none'; }
  if (race.state === 'run') {
    race.t += dt;
    if (race.cp < CHECKPOINTS.length && st.s > CHECKPOINTS[race.cp]) {
      race.cp++; flash(`检查点 ${race.cp} · ${fmt(race.t)}`);
    }
    if (st.s > FINISH_S && race.cp === CHECKPOINTS.length) {
      race.state = 'done';
      const pb = !race.best || race.t < race.best;
      if (pb) { race.best = race.t; localStorage.setItem('peakroad.best', race.t); hud.best.textContent = '最佳 ' + fmt(race.best); }
      hud.msg.innerHTML = `到达山顶！<br>${fmt(race.t)}${pb ? '<br><small>新纪录</small>' : ''}<br><small>点「重来」再跑一次</small>`;
      hud.msg.style.display = 'block';
    }
  }
  if (race.state !== 'done') {
    if (wrongWay) { hud.msg.textContent = '逆行！掉头'; hud.msg.style.display = 'block'; }
    else if (race.state === 'run' && hud.msg.textContent === '逆行！掉头') hud.msg.style.display = 'none';
  }
}
let flashTimer = 0;
function flash(text) { hud.msg.textContent = text; hud.msg.style.display = 'block'; flashTimer = 1.8; }

// ---------------------------------------------------------------- camera + loop
const camPos = new THREE.Vector3(), camLook = new THREE.Vector3();
function placeCar(dt, snap) {
  car.position.set(st.x, st.y + ROAD_LIFT + 0.02, st.z);
  const pitch = Math.atan(st.grade);
  car.rotation.set(0, 0, 0); car.rotateY(st.yaw); car.rotateX(pitch);
  car.rotateZ(-st.steer * Math.min(1, Math.abs(st.v) / 25) * 0.05);
  const fwd = new THREE.Vector3(-Math.sin(st.yaw), 0, -Math.cos(st.yaw));
  const back = 7.2 + Math.abs(st.v) * 0.05;
  for (const w of car.userData.wheels) w.children[1].rotation.z -= st.v * dt / 0.355; // spin rims
  const want = car.position.clone().addScaledVector(fwd, -back); want.y += 2.9;
  const look = car.position.clone().addScaledVector(fwd, 6); look.y += 1.1;
  const k = snap ? 1 : 1 - Math.exp(-dt * 6);
  camPos.lerp(want, k); camLook.lerp(look, snap ? 1 : 1 - Math.exp(-dt * 10));
  if (snap) { camPos.copy(want); camLook.copy(look); }
  // keep the camera above the road it hovers over
  const cq = trackQuery(camPos.x, camPos.z, st.idx);
  camPos.y = Math.max(camPos.y, cq.y + 1.6);
  camera.position.copy(camPos);
  if (st.shake > 0) { camera.position.x += (Math.random() - 0.5) * st.shake * 0.25; camera.position.y += (Math.random() - 0.5) * st.shake * 0.25; st.shake = Math.max(0, st.shake - dt * 2.5); }
  camera.lookAt(camLook);
  camera.fov = 62 + Math.max(0, st.v) * 0.25; camera.updateProjectionMatrix();
}

reset();
placeCar(0, true);
let last = performance.now();
renderer.setAnimationLoop(now => {
  const dt = Math.min(0.1, (now - last) / 1000); last = now;
  const sub = Math.ceil(dt / 0.012);
  for (let i = 0; i < sub; i++) step(dt / sub);
  placeCar(dt, false);
  if (flashTimer > 0 && (flashTimer -= dt) <= 0 && race.state === 'run') hud.msg.style.display = 'none';
  camera.updateMatrixWorld();
  tiles.setResolutionFromRenderer(camera, renderer);
  tiles.update();
  renderer.render(scene, camera);
  hud.speed.textContent = `${Math.round(Math.abs(st.v) * 3.6)} km/h`;
  hud.time.textContent = race.state === 'ready' ? '0:00.00' : fmt(race.t);
  hud.cp.textContent = `${(st.s / 1000).toFixed(2)} / ${(LENGTH / 1000).toFixed(2)} km · 检查点 ${race.cp}/${CHECKPOINTS.length}`;
  const st8 = tiles.stats;
  hud.load.style.display = (st8.downloading + st8.parsing > 0 && tilesLoaded < 40) ? 'block' : 'none';
});

// debug/testing hook
window.__peak = { st, input, race, tiles, reset, LENGTH, teleport: s => { reset(s); race.state = 'free'; hud.msg.style.display = 'none'; placeCar(0, true); } };
