using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;

// Runtime car import for the garage. Files the player drops into the app's
// Documents folder (iOS Files > On My iPhone > 湾区极速, enabled by
// IosFileSharing) show up in the garage list.
//
//  GLB : loaded with glTFast (com.unity.cloud.gltfast in the manifest),
//        called directly - reflection-only references get IL2CPP-stripped.
//        Embedded textures/materials come with it.
//  KN5 : Assetto Corsa model, parsed here in pure C# (unencrypted files only;
//        CSP-encrypted kn5 cannot be read and is reported as such). DDS
//        textures inside kn5 are not decoded - parts get flat colours from
//        their material names, so a kn5 car looks plain but drives.
//  FBX : native ufbx (Assets/Plugins/iOS/ufbx.c + CarFbx.c wrapper), iOS only.
//        Embedded textures load; external textures are looked up beside the file.
//  ZIP/7Z/RAR: extracted with SharpCompress (Assets/Plugins/*.dll) into
//        Documents/imported/<name>/, the biggest GLB/FBX/KN5 inside loads.
// Files arrive via the garage 选择文件 document picker, the iOS share sheet
// "Open in 湾区极速" (CarImport.mm), or dropping into Documents directly.
public static class ImportedCar {
    public static string Dir => Application.persistentDataPath;
    public static string Status = "";
    // path of the import that actually loaded ("" = none/fallback own car);
    // CarChoice.MotorcycleSelected keys off this, not just the selection
    public static string LoadedPath = "";

    // Import limits (lan 2026-12-22: imported cars kept freezing/crashing,
    // HUD showed 1592 MB / 5.26M tris on the circuit): there was NO size cap
    // on a direct GLB/FBX/KN5 (archive entries allowed 300 MB), embedded
    // textures were decoded at full size twice (once here, once by glTFast -
    // a 4K map is ~89 MB as RGBA32+mips), every re-import leaked the previous
    // car's meshes/materials/textures, and concurrent LoadInto calls raced
    // with no guard. Caps below keep one import inside the 1.9 GB budget;
    // oversized files are refused with a message instead of jetsam-killing
    // the app mid-parse.
    public const long MaxImportBytes = 160L * 1024 * 1024;
    public const long MaxImportTris = 3500000;
    public const int MaxImportTextureDim = 2048;
    const long MaxImportTexturePixels = 48L * 1024 * 1024;   // decoded, after capping
    const long ShadowOffTris = 700000;   // above this the shadow pass doubles a huge mesh

    public static bool CheckImportSize(string path, out string message) {
        message = "";
        try {
            long len = new FileInfo(path).Length;
            if (len > MaxImportBytes) {
                message = $"文件太大了（{len / 1048576} MB，上限 {MaxImportBytes / 1048576} MB），请减面/压缩贴图后再导入";
                return false;
            }
        } catch (Exception ex) { message = "读不到文件: " + ex.Message; return false; }
        return true;
    }

    // single-flight: every car request (import or bundled Valkyrie - they
    // share the garage holder and the glb texture state) bumps the
    // generation; an async load that finishes after a newer request is
    // stale and its holder is disposed instead of parented, so two cars
    // can never stack in the holder and a slow parse cannot overwrite a
    // newer selection
    static int loadGen;
    static bool Stale(int gen) => gen != loadGen;

    // Destroy a holder AND the runtime assets only it uses. Destroying the
    // GameObject alone leaked its meshes/materials/textures on every
    // re-import (Unity does not destroy assets with the object), so memory
    // grew until iOS killed the app. Assets shared with a keeper holder
    // (the other cached car) are left alone.
    static void DisposeHolder(GameObject holder, params GameObject[] keepers) {
        if (holder == null) return;
        var keep = new HashSet<UnityEngine.Object>();
        foreach (var k in keepers) CollectAssets(k, keep);
        var mine = new HashSet<UnityEngine.Object>();
        CollectAssets(holder, mine);
        holder.transform.SetParent(null, false);
        UnityEngine.Object.Destroy(holder);
        foreach (var a in mine)
            if (a != null && !keep.Contains(a)) UnityEngine.Object.Destroy(a);
        if (cached == holder) { cached = null; cachedKey = ""; }
        if (valkCached == holder) valkCached = null;
    }
    static void CollectAssets(GameObject root, HashSet<UnityEngine.Object> into) {
        if (root == null) return;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) {
            var mesh = MeshOf(r);
            if (mesh != null) into.Add(mesh);
            foreach (var m in r.sharedMaterials) {
                if (m == null) continue;
                into.Add(m);
                foreach (var n in m.GetTexturePropertyNames()) {
                    var t = m.GetTexture(n);
                    if (t != null) into.Add(t);
                }
            }
        }
    }
    static long CountTris(Transform root) {
        long tris = 0;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) {
            var mesh = MeshOf(r);
            if (mesh == null) continue;
            for (int i = 0; i < mesh.subMeshCount; i++)
                tris += (long)mesh.GetIndexCount(i) / 3;
        }
        return tris;
    }
    // huge imports: no shadow casting (the shadow pass re-renders every
    // triangle); the blob shadow still grounds the car
    static void ApplyTriBudget(GameObject holder, long tris) {
        if (tris <= ShadowOffTris) return;
        foreach (var r in holder.GetComponentsInChildren<Renderer>(true))
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Debug.Log($"ImportedCar: {tris} tris, shadow casting off for this car");
    }

    // Cap a decoded texture at MaxImportTextureDim and free its CPU copy.
    // GPU blit on device; CPU resample when there is no GPU (CI smoke).
    public static Texture2D CapTexture(Texture2D tex) {
        if (tex == null) return null;
        int w = tex.width, h = tex.height;
        if (Mathf.Max(w, h) <= MaxImportTextureDim) {
            try { tex.Apply(true, true); } catch { }
            return tex;
        }
        float scale = MaxImportTextureDim / (float)Mathf.Max(w, h);
        int w2 = Mathf.Max(1, Mathf.RoundToInt(w * scale));
        int h2 = Mathf.Max(1, Mathf.RoundToInt(h * scale));
        Texture2D small = null;
        try {
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null) {
                var rt = RenderTexture.GetTemporary(w2, h2, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(tex, rt);
                var prev = RenderTexture.active; RenderTexture.active = rt;
                small = new Texture2D(w2, h2, TextureFormat.RGBA32, true);
                small.ReadPixels(new Rect(0, 0, w2, h2), 0, 0);
                RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            } else {
                var src = tex.GetPixels32();
                var dst = new Color32[w2 * h2];
                for (int y = 0; y < h2; y++) {
                    int sy = Mathf.Min(h - 1, y * h / h2);
                    for (int x = 0; x < w2; x++)
                        dst[y * w2 + x] = src[sy * w + Mathf.Min(w - 1, x * w / w2)];
                }
                small = new Texture2D(w2, h2, TextureFormat.RGBA32, true);
                small.SetPixels32(dst);
            }
            small.name = tex.name;
            small.wrapMode = tex.wrapMode; small.anisoLevel = tex.anisoLevel;
            small.Apply(true, true);
            Debug.Log($"ImportedCar: texture {tex.name} capped {w}x{h} -> {w2}x{h2}");
            UnityEngine.Object.Destroy(tex);
            return small;
        } catch (Exception ex) {
            Debug.LogWarning("ImportedCar texture cap: " + ex.Message);
            if (small != null) UnityEngine.Object.Destroy(small);
            return tex;
        }
    }

    public static List<string> Scan() {
        var list = new List<string>();
        try {
            foreach (var f in Directory.GetFiles(Dir)) {
                string e = Path.GetExtension(f).ToLowerInvariant();
                if (e == ".glb" || e == ".kn5" || e == ".fbx" ||
                    e == ".zip" || e == ".7z" || e == ".rar") list.Add(f);
            }
            // models extracted from archives earlier
            string imp = Path.Combine(Dir, "imported");
            if (Directory.Exists(imp))
                foreach (var f in Directory.GetFiles(imp, "*", SearchOption.AllDirectories)) {
                    string e = Path.GetExtension(f).ToLowerInvariant();
                    if (e == ".glb" || e == ".kn5" || e == ".fbx") list.Add(f);
                }
        } catch (Exception ex) { Status = ex.Message; }
        list.Sort();
        return list;
    }

    public static bool Supported(string path) {
        string e = Path.GetExtension(path).ToLowerInvariant();
        return e == ".glb" || e == ".kn5" || e == ".fbx" ||
               e == ".zip" || e == ".7z" || e == ".rar";
    }

    public static bool IsArchive(string path) {
        string e = Path.GetExtension(path).ToLowerInvariant();
        return e == ".zip" || e == ".7z" || e == ".rar";
    }

    // ---- document picker / share-sheet bridge (CarImport.mm) ----
    public static string LastPicked = "";
    public static int PickVersion;

    public static void PickFile() {
        EnsurePicker();
#if UNITY_IOS && !UNITY_EDITOR
        PR_PickCarFile();
#else
        Status = "文件选择仅 iOS 可用";
#endif
    }

    static void EnsurePicker() {
        if (GameObject.Find("CarImportPicker") != null) return;
        var go = new GameObject("CarImportPicker");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.AddComponent<CarImportPicker>();
    }

    // an "Open in" file can arrive before the garage exists; check on entry
    public static void CheckPending() {
        EnsurePicker();
#if UNITY_IOS && !UNITY_EDITOR
        IntPtr p = PR_PendingImport();
        if (p != IntPtr.Zero) {
            string path = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(p);
            if (!string.IsNullOrEmpty(path)) { LastPicked = path; PickVersion++; }
        }
#endif
    }

#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern void PR_PickCarFile();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern IntPtr PR_PendingImport();
#endif

    // The last successfully loaded import, kept alive across garage -> game:
    // parsing a 12 MB GLB with 4K textures blocks the main thread for
    // seconds, and doing it again in the 赛车 loading stage froze the
    // loading screen on the previous step (15/24 拱门) long enough to look
    // hung. Reusing the garage instance also halves the texture memory.
    static GameObject cached;
    static string cachedKey = "";
    static string CacheKey(string path) =>
        path + "|" + PlayerPrefs.GetInt("car.importedFlip", 0);

    // garage closing: pull the cached import out before the showroom (and
    // everything under it) is destroyed
    public static void DetachCache() {
        if (cached != null) {
            cached.transform.SetParent(null, false);
            UnityEngine.Object.DontDestroyOnLoad(cached);
            cached.SetActive(false);
        }
        if (valkCached != null) {
            valkCached.transform.SetParent(null, false);
            UnityEngine.Object.DontDestroyOnLoad(valkCached);
            valkCached.SetActive(false);
        }
    }


    // ---- bundled Valkyrie (女武神, lan 2026-12-21: 不转 FBX) ----
    // The original GLB ships as Resources/valkyrie_car.bytes and loads through
    // EXACTLY the imported-car pipeline (AssignGlbTexturesByPrimitive +
    // FixMaterials + RecheckMaterials), because that is the path lan verified
    // on device: textures present and main paint recolours. The first bundled
    // version hand-wired its own material mapping (ext_black only, cached
    // paint material, no FixMaterials/recheck, cache hits re-assigning from
    // whatever GLB texture state another import left behind) and lan reported
    // 头朝尾 + 贴图改色不行 while the imported car was fine (2026-12-21).
    // Paint = misc + ext body panels via the auto main-colour mask, as on
    // import; glass/tyres/wheels/lights/carbon trim/interior/badges are
    // NotPaint by name and never recolour. Swatch 0 = original.
    // Orientation: the imported car is correct on lan's device with the
    // garage flip toggle ON (yaw 180 glTF + 180 flip = 0), so the bundled
    // car hardcodes that extra 180 instead of reading the import flip pref.
    // CC BY-NC-SA by OUTPISTON (Real Racing 3 model): personal build only.
    static GameObject valkCached;
    // garage car switch: pull the cached Valkyrie out before ClearCar destroys
    // the holder's children, so switching back does not re-parse the GLB
    public static void DetachValkyrie() {
        if (valkCached == null) return;
        valkCached.transform.SetParent(null, false);
        UnityEngine.Object.DontDestroyOnLoad(valkCached);
        valkCached.SetActive(false);
    }
    static Material ValkyriePaintMat(Transform root) {
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
                if (m != null && m.shader != null && m.shader.name == "PeakRoad/CarPaintMask" &&
                    m.HasProperty("_AutoMask") && m.GetFloat("_AutoMask") > 0.5f) return m;
        return null;
    }
    public static async void LoadBundledValkyrie(GameObject root, System.Action<Material> onPaint) {
        if (root == null) return;
        int gen = ++loadGen;
        var asset = Resources.Load<TextAsset>("valkyrie_car");
        if (asset == null) { Debug.LogWarning("Valkyrie: valkyrie_car.bytes missing"); return; }
        byte[] bytes = asset.bytes;
        if (valkCached != null) {
            // shared glb* texture state may belong to another import by now:
            // re-decode the bundled GLB's own textures before re-assigning,
            // or the cache hit paints the car with the wrong/no textures.
            // Only when the state really is another car's: re-decoding on
            // every garage entry froze the menu and leaked the previous
            // decoded set each time.
            if (glbStateOwner != "valkyrie") ExtractGlbTextures(bytes, "valkyrie");
            valkCached.transform.SetParent(null, false);
            ClearRoot(root);
            valkCached.transform.SetParent(root.transform, false);
            valkCached.SetActive(true);
            AssignGlbTexturesByPrimitive(valkCached.transform);
            FixMaterials(valkCached.transform);
            RecheckMaterials(valkCached, gen);
            onPaint?.Invoke(ValkyriePaintMat(valkCached.transform));
            return;
        }
        await Task.Yield();
        if (root == null || Stale(gen)) return;
        GameObject holder = null;
        try {
            holder = new GameObject("ValkyrieCar");
            holder.SetActive(false);
            ExtractGlbTextures(bytes, "valkyrie");
            var gltf = new GLTFast.GltfImport();
            if (!await gltf.Load(bytes)) { Debug.LogWarning("Valkyrie: GLB parse failed"); DisposeHolder(holder, cached, valkCached); return; }
            keepAliveValk = gltf;
            if (!await gltf.InstantiateMainSceneAsync(holder.transform)) {
                Debug.LogWarning("Valkyrie: GLB scene failed"); DisposeHolder(holder, cached, valkCached); return;
            }
            if (root == null || Stale(gen)) { DisposeHolder(holder, cached, valkCached); return; }
            AssignGlbTexturesByPrimitive(holder.transform);
            FixMaterials(holder.transform);
            Normalize(holder, CarChoice.Lengths[CarChoice.ValkyrieIndex], ".glb", false, true);
            ApplyTriBudget(holder, CountTris(holder.transform));
            if (valkCached != null && valkCached != holder)
                DisposeHolder(valkCached, cached, holder);
            ClearRoot(root);
            holder.transform.SetParent(root.transform, false);
            holder.SetActive(true);
            valkCached = holder;
            RecheckMaterials(holder, gen);
            var paint = ValkyriePaintMat(holder.transform);
            onPaint?.Invoke(paint);
            Debug.Log($"Valkyrie: bundled GLB loaded, textured={TexturedCount(holder.transform)} paintMats={PaintCount(holder.transform)}");
        } catch (Exception ex) {
            Debug.LogWarning("Valkyrie load: " + ex);
            if (holder != null && holder != valkCached) DisposeHolder(holder, cached, valkCached);
        }
    }

    // Load the chosen file into root, replacing its current children on success.
    // The fallback own-car stays visible until the import is ready.
    public static async void LoadInto(GameObject root, string path) {
        string origPath = path;
        int gen = ++loadGen;
        if (!IsArchive(path) && !CheckImportSize(path, out string sizeMsg)) {
            Status = sizeMsg;
            Debug.LogWarning("ImportedCar: refused " + path + " - " + sizeMsg);
            return;
        }
        // cache hit: instant, no re-parse (garage -> game, re-selecting)
        if (cached != null && cachedKey == CacheKey(path) && root != null) {
            cached.transform.SetParent(null, false);
            ClearRoot(root);
            cached.transform.SetParent(root.transform, false);
            cached.SetActive(true);
            // glb texture state may belong to another car by now: do not let
            // the name lookup paint this car with that car's textures
            suppressGlbLookup = glbStateOwner != origPath;
            FixMaterials(cached.transform);   // idempotent: never show a glTF/error shader
            suppressGlbLookup = false;
            SyncPendingTextures();
            LoadedPath = origPath;
            Status = "已导入 " + Path.GetFileName(path);
            return;
        }
        Status = "导入中 " + Path.GetFileName(path) + " …";
        // let the caller's frame render first (loading screen / garage UI):
        // the parse below is largely synchronous on the main thread
        await Task.Yield();
        if (root == null || Stale(gen)) return;
        GameObject holder = null;
        try {
            holder = new GameObject("ImportedCar");
            holder.SetActive(false);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (IsArchive(path)) {
                // decompress on a worker thread: a large 7z extracted on the
                // main thread froze the garage/game for the whole unpack
                Status = "解压中 " + Path.GetFileName(path) + " …";
                string dir = Dir, archivePath = path;
                string inner = await Task.Run(() => ExtractArchive(archivePath, dir));
                if (root == null || Stale(gen)) { DisposeHolder(holder, cached, valkCached); return; }
                if (inner == null) { DisposeHolder(holder, cached, valkCached); return; }
                path = inner;
                ext = Path.GetExtension(path).ToLowerInvariant();
                if (!CheckImportSize(path, out sizeMsg)) {
                    Status = sizeMsg;
                    DisposeHolder(holder, cached, valkCached);
                    return;
                }
            }
            bool ok = ext == ".kn5" ? LoadKn5(path, holder.transform)
                    : ext == ".glb" ? await LoadGlb(path, holder.transform)
                    : ext == ".fbx" ? LoadFbx(path, holder.transform)
                    : false;
            if (!ok || root == null || Stale(gen)) { DisposeHolder(holder, cached, valkCached); return; }
            long tris = CountTris(holder.transform);
            if (tris > MaxImportTris) {
                Status = $"模型面数太多了（{tris / 10000} 万面，上限 {MaxImportTris / 10000} 万面），请减面后再导入";
                Debug.LogWarning("ImportedCar: refused " + path + " - " + tris + " tris");
                DisposeHolder(holder, cached, valkCached);
                return;
            }
            Normalize(holder, 4.8f, ext);
            ApplyTriBudget(holder, tris);
            // the previous import's assets go now, not whenever GC feels
            // like it: repeated imports used to stack whole cars in memory
            if (cached != null && cached != holder)
                DisposeHolder(cached, valkCached, holder);
            ClearRoot(root);
            holder.transform.SetParent(root.transform, false);
            holder.SetActive(true);
            int mats = FixMaterials(holder.transform);
            RecheckMaterials(holder, gen);   // glTFast may finish assigning materials after instantiation returns
            cached = holder; cachedKey = CacheKey(origPath);
            LoadedPath = origPath;
            Status = "已导入 " + Path.GetFileName(path) + " · 材质" + mats + " · 贴图" + TexturedCount(holder.transform)
                   + " · " + (tris / 10000) + "万面";
            Debug.Log("ImportedCar: " + Status);
        } catch (Exception ex) {
            Status = "导入失败: " + ex.Message;
            Debug.LogWarning("ImportedCar: " + ex);
            if (holder != null && holder != cached) DisposeHolder(holder, cached, valkCached);
        }
    }

    // replace root's car, keeping the game's blob shadow
    static void ClearRoot(GameObject root) {
        for (int i = root.transform.childCount - 1; i >= 0; i--) {
            var child = root.transform.GetChild(i).gameObject;
            if (child.name == "blobShadow") continue;
            if (child == cached || child == valkCached) {
                // keep the cached car alive (inactive) for instant reuse;
                // destroying it here forced a re-parse on switch-back and
                // leaked its meshes/textures
                child.transform.SetParent(null, false);
                UnityEngine.Object.DontDestroyOnLoad(child);
                child.SetActive(false);
                continue;
            }
            UnityEngine.Object.Destroy(child);
        }
    }

    // Scale longest horizontal axis to targetLength, centre, ground at y=0,
    // nose to +Z (the game's forward). A GLB's nose is +Z in glTF space
    // (verified on the Valkyrie: front wheels z +1.41, rear z -1.53) and
    // glTFast's right-to-left-handed conversion negates Z, so an imported
    // GLB drove nose-reversed by default (lan, 2026-12-19): yaw it 180.
    // The garage flip toggle adds another 180 for models authored the
    // other way. Length along X is yawed onto Z first.
    static void Normalize(GameObject go, float targetLength, string ext, bool useFlipPref = true, bool extraFlip180 = false) {
        Bounds Measure() {
            var r = go.GetComponentsInChildren<Renderer>();
            var b = r.Length > 0 ? r[0].bounds : new Bounds();
            for (int i = 1; i < r.Length; i++) b.Encapsulate(r[i].bounds);
            return b;
        }
        var b1 = Measure();
        float yaw = 0f;
        if (b1.size.x > b1.size.z) yaw -= 90f;               // length X -> Z, nose +X -> +Z
        if (ext == ".glb") yaw += 180f;                      // glTF nose +Z arrives as -Z
        if (useFlipPref && PlayerPrefs.GetInt("car.importedFlip", 0) == 1) yaw += 180f;
        if (extraFlip180) yaw += 180f;   // bundled Valkyrie: matches lan's flipped import
        go.transform.localRotation = Quaternion.Euler(0, yaw, 0);
        b1 = Measure();
        float len = Mathf.Max(b1.size.x, b1.size.z);
        if (len > 0.001f) go.transform.localScale = Vector3.one * (targetLength / len);
        var b2 = Measure();
        go.transform.localPosition = new Vector3(-b2.center.x, -b2.min.y, -b2.center.z);
        foreach (var c in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.Destroy(c);
    }

    // Direct glTFast API, NOT reflection: a reflection-only reference is
    // stripped by IL2CPP managed stripping, so Type.GetType found nothing
    // on device ("glTFast 未装入") - same root cause as the 7z component.
    // The direct reference keeps the glTFast assembly reachable; its URP
    // shader graphs are pulled in by the placeholder materials in
    // Resources/gltfast_placeholders (glTFast's documented approach;
    // Always Included all-variants is too much for this build).
    // glTFast owns the textures/materials it creates; the importer must stay
    // alive for the cached car's lifetime or its async texture loads can be
    // dropped with it (Valkyrie: 63 material slots, 贴图0, lan 2026-12-20)
    static GLTFast.GltfImport keepAlive;       // imported car
    static GLTFast.GltfImport keepAliveValk;   // bundled Valkyrie (one slot each: loading one must not drop the other's importer)
    static async Task<bool> LoadGlb(string path, Transform parent) {
        var gltf = new GLTFast.GltfImport();
        byte[] bytes = await Task.Run(() => File.ReadAllBytes(path));   // large GLB: keep the UI alive
        ExtractGlbTextures(bytes, path);   // own decode of embedded images, by material name
        if (!await gltf.Load(bytes)) { Status = "GLB 解析失败"; return false; }
        keepAlive = gltf;
        if (!await gltf.InstantiateMainSceneAsync(parent)) {
            Status = "GLB 场景生成失败"; return false;
        }
        // glTFast names every URP material 'UrpLit' (the placeholder) and
        // GetMaterial(i) is not the renderers' instance, so name/index
        // lookup on materials cannot work (Valkyrie 贴图0). Assign by
        // primitive order instead: renderer order in the instantiated
        // hierarchy follows scene node order, and we parsed each
        // primitive's glTF material index from the GLB ourselves.
        AssignGlbTexturesByPrimitive(parent);
        FixMaterials(parent);
        return true;
    }

    // glTFast builds materials on its URP shader graphs at run time; the
    // variant a given GLB needs (e.g. metallic-roughness map, as in the
    // Tripo U9X race car) is not in the player unless a placeholder material
    // uses exactly those keywords, and a missing variant renders solid
    // magenta (lan's pink car). So every imported material is converted to
    // the game's own URP Lit (proven in the build), keeping its base-colour
    // texture, colour, metalness and smoothness. Normal/metallic maps and
    // emission keywords are dropped on purpose: enabling those keywords on
    // URP Lit risks the same stripped-variant magenta.
    // Idempotent: materials already on the game's own shaders are left
    // alone, everything else (glTFast graphs, error/missing shaders, FBX/KN5
    // leftovers) is converted. Returns how many material slots were checked.
    // lan's imported car still rendered pink after the first conversion, so
    // this now also runs again a few frames after activation and on every
    // cache reuse - if glTFast assigns its materials after
    // InstantiateMainSceneAsync returns, the late assignment is caught too.
    public static int FixMaterials(Transform root) {
        if (root == null) return 0;
        var cache = new Dictionary<Material, Material>();
        int slots = 0;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) {
            var ms = r.sharedMaterials; bool changed = false;
            for (int i = 0; i < ms.Length; i++) {
                slots++;
                if (ms[i] == null) { ms[i] = Urp.Lit(new Color(0.5f, 0.5f, 0.52f), 0.1f, 0.6f); changed = true; continue; }
                string sh = ms[i].shader != null ? ms[i].shader.name : "";
                if (sh.StartsWith("PeakRoad/")) {
                    if (TexOf(ms[i], "_BaseMap", "_MainTex") == null && LookupGlbTex(ms[i].name) is Texture fb
                        && ms[i].HasProperty("_BaseMap")) ms[i].SetTexture("_BaseMap", fb);
                    continue;
                }
                if (sh == "Universal Render Pipeline/Lit") {
                    // already converted (FBX/KN5 path, or a previous pass):
                    // paint candidates still need the recolour treatment
                    if (!cache.TryGetValue(ms[i], out var pm)) cache[ms[i]] = pm = PaintVersion(ms[i]);
                    if (pm != ms[i]) { ms[i] = pm; changed = true; }
                    continue;
                }
                if (!cache.TryGetValue(ms[i], out var m)) cache[ms[i]] = m = ConvertGlbMaterial(ms[i]);
                ms[i] = m; changed = true;
            }
            if (changed) r.sharedMaterials = ms;
        }
        EnsureFallbackPaint(root);
        RefreshPaint(root);
        return slots;
    }

    // ---- imported-car recolour (garage swatches + pause sheet) ----
    // Textured paint candidates become CarPaintMask with the auto mask
    // (shader derives paint from the texel: white/coloured paint recolours,
    // dark trim, glass and tyres do not). Untextured paint-named or bright
    // materials keep URP Lit and are tinted directly, original colour kept
    // for swatch 0. Everything else (glass, lights, carbon, interior...)
    // is left alone.
    static readonly Dictionary<Material, Color> paintOrig = new Dictionary<Material, Color>();
    static readonly string[] NotPaint = { "glass", "window", "tyre", "tire", "rubber", "wheel",
        "rim", "brake", "light", "lamp", "carbon", "interior", "seat", "dash", "screen",
        "chrome", "exhaust", "grille", "mirror", "plastic", "trim", "shadow", "badge", "rotor",
        "cab", "chassis", "cockpit", "engine", "suspension", "undertray", "diffuser", "strut", "caliper" };
    static bool IsPaintCandidateName(string name) {
        string n = name.ToLowerInvariant();
        if (n.Contains("paint") || n.Contains("body") || n.Contains("carpaint") || n.Contains("_ext") || n.Contains("exterior")) return true;
        foreach (var w in NotPaint) if (n.Contains(w)) return false;
        return true;   // textured, not a known trim part: treat as paint
    }
    static bool IsPaintCandidate(Material m, out bool textured) {
        string n = m.name.ToLowerInvariant();
        textured = TexOf(m, "baseColorTexture", "_BaseMap", "_MainTex") != null || LookupGlbTex(m.name) != null;
        foreach (var w in NotPaint) if (n.Contains(w)) return false;
        // main body only (lan 2026-12-20: recolour the main body colour,
        // not the whole car): every textured material used to become paint
        // with its own main colour, so trim/livery parts dyed too. Only
        // body-named materials are paint now (Valkyrie body = misc/ext).
        return n.Contains("paint") || n.Contains("body") || n.Contains("carpaint")
            || n.Contains("_ext") || n.Contains("exterior") || n.Contains("misc")
            || n.Contains("shell") || n.Contains("colour") || n.Contains("color");
    }
    // Recolour by the texture's main colour only (lan, 2026-12-19): the
    // dominant colour cluster of the base map (128x128 blit + histogram,
    // dark trim/glass/tyre texels excluded) becomes _MainColor, and the
    // shader masks by chromaticity distance to it - livery stripes, decals
    // and lights are not dyed. Falls back to the texel rule if unreadable.
    static readonly Dictionary<int, (Texture tex, Color main, float lum, float auto)> mainColourCache =
        new Dictionary<int, (Texture, Color, float, float)>();
    static Material MakePaint(Texture tex, string name) {
        var m = Urp.CarPaintAuto(tex, name);
        if (tex != null && mainColourCache.TryGetValue(tex.GetInstanceID(), out var hit) && hit.tex == tex) {
            if (hit.auto > 0.5f) {
                m.SetColor("_MainColor", hit.main);
                m.SetFloat("_AutoMask", hit.auto);
                m.SetFloat("_PaintLum", hit.lum);
            }
            return m;
        }
        try {
            var rt = RenderTexture.GetTemporary(128, 128, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(tex, rt);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var small = new Texture2D(128, 128, TextureFormat.RGBA32, false);
            small.ReadPixels(new Rect(0, 0, 128, 128), 0, 0); small.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var px = small.GetPixels32();
            UnityEngine.Object.Destroy(small);
            // bucket by hue (12 bins) or bright-neutral: raw RGB clusters lose
            // to the atlas background / dark trim, and white paint spread over
            // many shading levels never wins a single RGB cluster (measured
            // offline on the own cars' textures: acid green, GT blue and the
            // white cars all resolve to their paint this way)
            var count = new Dictionary<int, int>(); var sum = new Dictionary<int, Vector3>();
            foreach (var c in px) {
                float lum = (c.r + c.g + c.b) / 765f;
                if (c.a < 128 || lum < 0.025f) continue;
                int mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), mn = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                float sat = (mx - mn) / (float)Mathf.Max(mx, 1);
                int key;
                if (sat < 0.12f) {
                    // dark neutral gets its own bucket: a black-painted car
                    // (Valkyrie ext_black/misc, mean texel ~34/255) has almost
                    // no bright texels, so excluding dark neutral left the
                    // histogram to pick a highlight colour and recolour did
                    // nothing visible (lan, 2026-12-20)
                    key = lum < 0.30f ? 13 : 12;   // 13 dark paint, 12 white/silver
                } else {
                    Color.RGBToHSV(new Color(c.r / 255f, c.g / 255f, c.b / 255f), out float h, out _, out _);
                    key = Mathf.FloorToInt(h * 12f) % 12;
                }
                count[key] = count.TryGetValue(key, out int n) ? n + 1 : 1;
                sum[key] = (sum.TryGetValue(key, out var s) ? s : Vector3.zero) + new Vector3(c.r, c.g, c.b);
            }
            int bestKey = -1, bestN = 0;
            foreach (var kv in count)
                if (kv.Key != 13 && kv.Value > bestN) { bestN = kv.Value; bestKey = kv.Key; }
            // dark paint wins only when it dominates the atlas and no bright
            // or coloured paint cluster is really there (a white car on a
            // black atlas background keeps its bright main colour)
            int darkN = count.TryGetValue(13, out int dn) ? dn : 0;
            if (darkN > px.Length / 2 && bestN < px.Length / 16) { bestKey = 13; bestN = darkN; }
            if (bestKey >= 0) {
                var avg = sum[bestKey] / bestN / 255f;
                var main = new Color(avg.x, avg.y, avg.z);
                m.SetColor("_MainColor", main);
                m.SetFloat("_AutoMask", 2f);
                float mainLum = (main.r + main.g + main.b) / 3f;
                // dark paint: lift the reference luminance so the recoloured
                // colour is actually visible, not paint * 0.13/0.55 near-black
                float paintLum = bestKey == 13
                    ? Mathf.Clamp(mainLum * 1.7f, 0.16f, 0.30f)
                    : Mathf.Max(0.05f, mainLum);
                m.SetFloat("_PaintLum", paintLum);
                if (tex != null) {
                    if (mainColourCache.Count > 64) mainColourCache.Clear();
                    mainColourCache[tex.GetInstanceID()] = (tex, main, paintLum, 2f);
                }
                Debug.Log($"ImportedCar: main colour {main} from {bestN} texels, recolour masks to it only");
            }
        } catch (Exception ex) { Debug.LogWarning("ImportedCar main colour: " + ex.Message); }
        return m;
    }
    static Material PaintVersion(Material m) {
        if (!IsPaintCandidate(m, out bool textured)) return m;
        if (textured) return MakePaint(TexOf(m, "baseColorTexture", "_BaseMap", "_MainTex") ?? LookupGlbTex(m.name), m.name + " paint");
        if (!paintOrig.ContainsKey(m)) paintOrig[m] = m.color;
        return m;
    }
    public static void RefreshPaint(Transform root) {
        if (root == null) return;
        var seen = new HashSet<Material>();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials) {
                if (m == null || !seen.Add(m)) continue;
                if (m.HasProperty("_PaintAmount") && m.HasProperty("_AutoMask")) {
                    m.SetFloat("_PaintAmount", CarPaint.Index == 0 ? 0f : 1f);
                    m.SetColor("_PaintColor", CarPaint.Color);
                } else if (paintOrig.TryGetValue(m, out var orig))
                    m.color = CarPaint.Index == 0 ? orig : CarPaint.Color;
            }
    }

    // Fallback paint for untextured white models with generic material
    // names (Hunyuan/Meshy export: "Material.001", "UrpLit", no name
    // contains paint/body/...; lan imported white hypercar could not
    // recolour, 2026-12-22). Only runs when NO body-named paint material
    // was found, so Valkyrie/brand cars keep their exact behaviour.
    // Main paint = the largest-face-count light untextured material that
    // is not glass/tyre/wheel/light/carbon/interior/chrome by material
    // or node name; only that material recolours (lan: main paint only,
    // never the whole car), glass/tyres/lights keep their colour.
    // Single-material whole car: split triangles by vertex-colour
    // darkness when vertex colours exist (dark = glass/tyre, kept dark;
    // light = paint). With neither separate materials nor vertex
    // colours there is nothing to separate paint from glass/tyres, so
    // the car is left unrecoloured rather than dyed whole (limitation;
    // smoke probe covers the separable cases).
    static readonly HashSet<string> fallbackWarned = new HashSet<string>();
    static bool HasPaintMaterial(Transform root) {
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials) {
                if (m == null) continue;
                if (paintOrig.ContainsKey(m)) return true;
                if (m.shader != null && m.shader.name == "PeakRoad/CarPaintMask" &&
                    m.HasProperty("_AutoMask") && m.GetFloat("_AutoMask") > 0.5f) return true;
            }
        return false;
    }
    static Mesh MeshOf(Renderer r) {
        if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
        var mf = r.GetComponent<MeshFilter>();
        return mf != null ? mf.sharedMesh : null;
    }
    static bool IsTrimName(string name) {
        string n = name.ToLowerInvariant();
        foreach (var w in NotPaint) if (n.Contains(w)) return true;
        return false;
    }
    static void EnsureFallbackPaint(Transform root) {
        if (root == null || HasPaintMaterial(root)) return;
        var faces = new Dictionary<Material, long>();
        var trimSlots = new Dictionary<Material, int>();
        var totalSlots = new Dictionary<Material, int>();
        var unique = new HashSet<Material>();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) {
            var mesh = MeshOf(r);
            var ms = r.sharedMaterials;
            for (int i = 0; i < ms.Length; i++) {
                var m = ms[i];
                if (m == null) continue;
                unique.Add(m);
                totalSlots[m] = totalSlots.TryGetValue(m, out int t) ? t + 1 : 1;
                if (IsTrimName(r.gameObject.name))
                    trimSlots[m] = trimSlots.TryGetValue(m, out int ts) ? ts + 1 : 1;
                long f = 0;
                if (mesh != null && i < mesh.subMeshCount)
                    f = (long)mesh.GetIndexCount(i) / 3;
                faces[m] = faces.TryGetValue(m, out long old) ? old + f : f;
            }
        }
        Material best = null; long bestFaces = -1; bool bestTextured = false;
        foreach (var kv in faces) {
            var m = kv.Key;
            if (IsTrimName(m.name)) continue;
            if (m.shader != null && m.shader.name.Contains("Glass")) continue;
            // material used only on trim-named nodes (wheel/glass/...)
            if (trimSlots.TryGetValue(m, out int ts) && ts >= totalSlots[m]) continue;
            bool textured = TexOf(m, "baseColorTexture", "_BaseMap", "_MainTex") != null
                            || LookupGlbTex(m.name) != null;
            Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;
            float lum = (c.r + c.g + c.b) / 3f;
            if (c.a < 0.6f) continue;                 // transparent = glass
            if (!textured && lum < 0.35f) continue;   // dark = glass/tyre/trim
            long score = textured ? kv.Value / 2 : kv.Value;
            if (score > bestFaces) { bestFaces = score; best = m; bestTextured = textured; }
        }
        if (best == null) {
            string key = root.GetInstanceID() + ":none";
            if (fallbackWarned.Add(key))
                Debug.LogWarning("ImportedCar: no paint material found (generic dark/trim materials only), recolour unavailable");
            return;
        }
        if (unique.Count == 1 && !bestTextured) {
            // whole car is one material: only vertex colours can separate
            // paint from glass/tyres; never dye the whole car
            if (SplitSingleMaterialByVertexColour(root, best)) return;
            string key = root.GetInstanceID() + ":" + best.GetInstanceID();
            if (fallbackWarned.Add(key))
                Debug.LogWarning("ImportedCar: single-material model without vertex colours, paint cannot be separated from glass/tyres, recolour unavailable");
            return;
        }
        if (bestTextured) {
            var pm = MakePaint(TexOf(best, "baseColorTexture", "_BaseMap", "_MainTex")
                               ?? LookupGlbTex(best.name), best.name + " paint");
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) {
                var ms = r.sharedMaterials; bool changed = false;
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i] == best) { ms[i] = pm; changed = true; }
                if (changed) r.sharedMaterials = ms;
            }
            Debug.Log($"ImportedCar: fallback paint = textured '{best.name}' ({bestFaces} faces)");
            return;
        }
        if (!paintOrig.ContainsKey(best)) paintOrig[best] = best.color;
        Debug.Log($"ImportedCar: fallback paint = '{best.name}' ({bestFaces} faces, generic white-model material)");
    }
    // Split a single-material mesh into dark (glass/tyre, kept) and light
    // (paint, recolours) submeshes by vertex-colour luminance.
    static bool SplitSingleMaterialByVertexColour(Transform root, Material mat) {
        bool any = false;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) {
            if (r is SkinnedMeshRenderer) continue;
            var mf = r.GetComponent<MeshFilter>();
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null || mesh.subMeshCount != 1) continue;
            var cols = mesh.colors32;
            if (cols == null || cols.Length != mesh.vertexCount) continue;
            var tris = mesh.triangles;
            var dark = new List<int>(); var light = new List<int>();
            for (int i = 0; i + 2 < tris.Length; i += 3) {
                float lum = 0f;
                for (int k = 0; k < 3; k++) {
                    var c = cols[tris[i + k]];
                    lum += (c.r + c.g + c.b) / 765f;
                }
                (lum / 3f < 0.35f ? dark : light).AddRange(new[] { tris[i], tris[i + 1], tris[i + 2] });
            }
            int total = tris.Length / 3;
            if (total == 0 || dark.Count < total * 3 * 0.02f || light.Count < total * 3 * 0.02f)
                continue;   // no real dark/light separation in the vertex colours
            var split = UnityEngine.Object.Instantiate(mesh);
            split.name = mesh.name + " paintsplit";
            split.subMeshCount = 2;
            split.SetTriangles(dark, 0);
            split.SetTriangles(light, 1);
            mf.sharedMesh = split;
            var darkMat = new Material(mat) { name = mat.name + " dark" };
            darkMat.color = new Color(0.08f, 0.08f, 0.09f);
            if (darkMat.HasProperty("_BaseColor"))
                darkMat.SetColor("_BaseColor", darkMat.color);
            var paintMat = new Material(mat) { name = mat.name + " paint" };
            if (!paintOrig.ContainsKey(paintMat)) paintOrig[paintMat] = paintMat.color;
            r.sharedMaterials = new[] { darkMat, paintMat };
            any = true;
            Debug.Log($"ImportedCar: single-material split by vertex colour, dark {dark.Count / 3} / light {light.Count / 3} faces");
        }
        return any;
    }

    // glTFast can assign a material's base-colour texture AFTER
    // InstantiateMainSceneAsync returns (Valkyrie import showed a plain
    // untextured car, lan 2026-12-20): conversion ran first, captured a
    // null texture, and the late assignment landed on the discarded
    // original material. Keep (original -> converted) pairs and copy the
    // texture across whenever it shows up, for a few seconds.
    static readonly List<(Material src, Material dst)> pendingTex =
        new List<(Material, Material)>();
    static void SyncPendingTextures() {
        for (int i = pendingTex.Count - 1; i >= 0; i--) {
            var (src, dst) = pendingTex[i];
            if (src == null || dst == null) { pendingTex.RemoveAt(i); continue; }
            var tex = TexOf(src, "baseColorTexture", "_BaseMap", "_MainTex");
            if (tex == null) continue;
            if (tex is Texture2D t2 && Mathf.Max(t2.width, t2.height) > MaxImportTextureDim)
                tex = CapTexture(t2);   // glTFast decoded it full-size; do not adopt a 4K map raw
            if (dst.HasProperty("_BaseMap") && dst.GetTexture("_BaseMap") == null)
                dst.SetTexture("_BaseMap", tex);
            if (dst.mainTexture == null) dst.mainTexture = tex;
            pendingTex.RemoveAt(i);
        }
    }
    public static int TexturedCount(Transform root) {
        // unique textures, not materials: 63 slots sharing one converted
        // placeholder material read as "贴图1" on the Valkyrie even though
        // the GLB carries 10 images
        var seen = new HashSet<Texture>();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
                if (m != null && TexOf(m, "baseColorTexture", "_BaseMap", "_MainTex") is Texture t)
                    seen.Add(t);
        return seen.Count;
    }
    public static int PaintCount(Transform root) {
        var seen = new HashSet<Material>(); int n = 0;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
                if (m != null && seen.Add(m) && m.shader != null &&
                    m.shader.name == "PeakRoad/CarPaintMask" && m.HasProperty("_AutoMask") &&
                    m.GetFloat("_AutoMask") > 0.5f) n++;   // main-body paint materials
        return n;
    }

    static async void RecheckMaterials(GameObject holder, int gen) {
        for (int i = 0; i < 240; i++) {   // ~4 s at 60 fps
            await Task.Yield();
            if (holder == null || Stale(gen)) return;
            if (i % 12 != 0 && i > 2) continue;   // late assignments land within a few frames; 240 full passes churned GC
            AssignGlbTexturesByPrimitive(holder.transform);
            FixMaterials(holder.transform);
            SyncPendingTextures();
        }
        if (holder != null && LoadedPath.Length > 0)
            Status = "已导入 " + Path.GetFileName(LoadedPath) + " · 贴图" + TexturedCount(holder.transform);
    }

    static Texture TexOf(Material m, params string[] names) {
        foreach (var n in names) if (m.HasProperty(n) && m.GetTexture(n) != null) return m.GetTexture(n);
        // glTFast shader-graph property names vary by version/extension;
        // take any texture that is not a data map (normal/metal/occlusion)
        foreach (var n in m.GetTexturePropertyNames()) {
            string ln = n.ToLowerInvariant();
            if (ln.Contains("normal") || ln.Contains("metal") || ln.Contains("rough") ||
                ln.Contains("occlusion") || ln.Contains("emissive") || ln.Contains("specular") ||
                ln.Contains("mask") || ln.Contains("bump")) continue;
            var t = m.GetTexture(n);
            if (t != null) return t;
        }
        return null;
    }
    static bool ColOf(Material m, out Color c, params string[] names) {
        foreach (var n in names) if (m.HasProperty(n)) { c = m.GetColor(n); return true; }
        c = Color.white; return false;
    }
    static float FloatOf(Material m, float fallback, params string[] names) {
        foreach (var n in names) if (m.HasProperty(n)) return m.GetFloat(n);
        return fallback;
    }

    // Original-appearance conversion for a bundled landmark GLB (Henderson,
    // lan 2026-12-23: 原文件直接进游戏, no processing): glTFast shader-graph
    // variants are stripped in the player (magenta), so each material is
    // re-hosted on URP Lit carrying the SAME base colour, base-colour /
    // normal / metallic-roughness textures and metallic/smoothness values
    // from the file. No tint, no paint mask, no smoothness boost.
    public static void ConvertOriginalMaterials(Transform root) {
        if (root == null) return;
        var cache = new Dictionary<Material, Material>();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) {
            var ms = r.sharedMaterials; bool changed = false;
            for (int i = 0; i < ms.Length; i++) {
                if (ms[i] == null) continue;
                if (!cache.TryGetValue(ms[i], out var m)) {
                    var src = ms[i];
                    ColOf(src, out var col, "_BaseColor", "_Color", "baseColorFactor");
                    float metallic = Mathf.Clamp01(FloatOf(src, 0f, "_Metallic", "metallicFactor"));
                    float smooth = src.HasProperty("_Smoothness") ? src.GetFloat("_Smoothness")
                        : 1f - FloatOf(src, 1f, "_Roughness", "roughnessFactor");
                    var tex = TexOf(src, "baseColorTexture", "_BaseMap", "_MainTex");
                    var nrm = TexOf(src, "normalTexture", "_BumpMap");
                    // LitNormal template carries the _NORMALMAP variant into
                    // the build; enabling it on plain UrpLit rendered the
                    // Henderson solid magenta on device (fix48)
                    m = nrm != null
                        ? Urp.LitNormal(col, metallic, Mathf.Clamp01(smooth), nrm)
                        : Urp.Lit(col, metallic, Mathf.Clamp01(smooth));
                    m.name = src.name;
                    if (tex != null) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
                    Debug.Log($"ConvertOriginalMaterials {src.name}: shader={m.shader.name} " +
                              $"baseTex={(tex != null ? tex.width + "x" + tex.height : "none")} " +
                              $"normal={(nrm != null ? nrm.width + "x" + nrm.height : "none")} " +
                              $"metallic={metallic:0.00} smooth={smooth:0.00}");
                    if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);   // glTF double-sided
                    cache[src] = m;
                }
                ms[i] = m; changed = true;
            }
            if (changed) r.sharedMaterials = ms;
        }
    }

    static Material ConvertGlbMaterial(Material src) {
        string n = src.name.ToLowerInvariant();
        ColOf(src, out var col, "_BaseColor", "_Color", "baseColorFactor");
        if (n.Contains("glass") || n.Contains("window") || col.a < 0.6f) {
            var g = Urp.CarGlass(); g.name = src.name; return g;
        }
        var tex = TexOf(src, "baseColorTexture", "_BaseMap", "_MainTex") ?? LookupGlbTex(src.name);
        if (tex != null && IsPaintCandidateName(src.name)) {
            var pm = MakePaint(tex, src.name + " paint");
            pendingTex.Add((src, pm));
            return pm;
        }
        float metallic = Mathf.Clamp(FloatOf(src, 0.1f, "_Metallic"), 0f, 0.85f);
        float smooth = FloatOf(src, 0.6f, "_Smoothness", "_Glossiness");
        if (tex != null) smooth = Mathf.Max(smooth, 0.45f);   // glTF defaults (roughness 1) look chalky
        var m = Urp.Lit(col, metallic, Mathf.Clamp01(smooth));
        m.name = src.name;
        pendingTex.Add((src, m));   // texture may arrive late (see SyncPendingTextures)
        if (tex != null) {
            m.SetTexture("_BaseMap", tex);
            m.mainTexture = tex;
            string st = src.HasProperty("baseColorTexture") ? "baseColorTexture" : "_BaseMap";
            if (src.HasProperty(st)) {
                m.SetTextureScale("_BaseMap", src.GetTextureScale(st));
                m.SetTextureOffset("_BaseMap", src.GetTextureOffset(st));
            }
        }
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);   // glTF double-sided / thin panels
        return m;
    }



    // ---- embedded GLB textures, decoded ourselves ----
    // Root cause of 贴图0: conversion captured a null base-colour texture
    // from the glTFast material and the late assignment never landed on the
    // converted material. Decoding the GLB's own images and matching them
    // to materials by name does not depend on glTFast's texture timing.
    [Serializable] class GlbRoot {
        public GlbMaterial[] materials; public GlbTexture[] textures;
        public GlbImage[] images; public GlbBufferView[] bufferViews;
        public int scene; public GlbScene[] scenes; public GlbNode[] nodes; public GlbMesh[] meshes;
    }
    [Serializable] class GlbScene { public int[] nodes; }
    [Serializable] class GlbNode { public int mesh = -1; public int[] children; }
    [Serializable] class GlbMesh { public GlbPrim[] primitives; }
    [Serializable] class GlbPrim { public int material = -1; }
    [Serializable] class GlbMaterial { public string name; public GlbPbr pbrMetallicRoughness; }
    [Serializable] class GlbPbr { public GlbTexRef baseColorTexture; }
    [Serializable] class GlbTexRef { public int index = -1; }
    [Serializable] class GlbTexture { public int source = -1; }
    [Serializable] class GlbImage { public string name; public int bufferView = -1; public string mimeType; }
    [Serializable] class GlbBufferView { public int byteOffset; public int byteLength; }
    static readonly Dictionary<string, Texture2D> glbTexByMat = new Dictionary<string, Texture2D>();
    static readonly List<Texture2D> glbTexByIndex = new List<Texture2D>();
    static readonly List<string> glbMatNames = new List<string>();
    static readonly List<int> glbPrimMats = new List<int>();   // material index per primitive, scene order
    static void AssignGlbTexturesByPrimitive(Transform parent) {
        Debug.Log($"ImportedCar: assign textures prims={glbPrimMats.Count} mats={glbTexByIndex.Count} textured={glbTexByIndex.FindAll(t => t != null).Count}");
        if (glbPrimMats.Count == 0) return;
        var rends = parent.GetComponentsInChildren<Renderer>(true);
        int slots = 0; foreach (var r in rends) slots += r.sharedMaterials.Length;
        if (slots != glbPrimMats.Count) {
            // Do not skip: glTFast can hand every slot the same placeholder
            // material instance, and FixMaterials' cache then collapses the
            // whole car to one converted material / one texture (Valkyrie
            // "贴图1", cannot recolour). Clone per slot and match the
            // texture by the node name instead (LOD_A_BODY_mm_misc -> misc,
            // LOD_A_HOOD_mm_ext -> ext_black).
            Debug.LogWarning($"ImportedCar: primitive/material slots {slots} != glTF primitives {glbPrimMats.Count}, assigning by node name");
            foreach (var r in rends) {
                var ms = r.sharedMaterials; bool changed = false;
                for (int j = 0; j < ms.Length; j++) {
                    var tex = LookupGlbTex(r.gameObject.name) ??
                              (ms[j] != null ? LookupGlbTex(ms[j].name) : null);
                    if (tex == null) continue;
                    // name it after the matched glTF material so paint
                    // candidacy (ext/misc vs cab/chassis) sees the real part
                    string matched = null;
                    foreach (var kv in glbTexByMat)
                        if (kv.Value == tex && kv.Key.Length > 4) { matched = kv.Key; break; }
                    if (ms[j] != null && TexOf(ms[j], "_BaseMap", "_MainTex") == tex &&
                        (ms[j].name == matched || ms[j].name.Contains("paint"))) continue;
                    var m = ms[j] != null ? new Material(ms[j]) : Urp.Lit(Color.white, 0.1f, 0.6f);
                    if (m.HasProperty("_BaseMap")) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
                    if (matched != null) m.name = matched;
                    ms[j] = m; changed = true;
                }
                if (changed) r.sharedMaterials = ms;
            }
            return;
        }
        int k = 0;
        foreach (var r in rends) {
            var ms = r.sharedMaterials; bool changed = false;
            for (int j = 0; j < ms.Length; j++, k++) {
                int mi = glbPrimMats[k];
                if (mi < 0 || mi >= glbTexByIndex.Count) continue;
                var tex = glbTexByIndex[mi];
                if (tex == null && glbMatNames[mi] == null) continue;
                // already assigned (recheck loop runs this repeatedly)
                if (ms[j] != null && ms[j].name == glbMatNames[mi] &&
                    (tex == null || TexOf(ms[j], "_BaseMap", "_MainTex") != null)) continue;
                // glTFast material slots can still be null right after
                // instantiation; the real material lands later and replaces
                // sharedMaterials, so this also runs from the recheck loop
                var m = ms[j] != null ? new Material(ms[j])
                                      : Urp.Lit(Color.white, 0.1f, 0.6f);
                if (glbMatNames[mi] != null) m.name = glbMatNames[mi];
                if (tex != null && m.HasProperty("_BaseMap")) {
                    m.SetTexture("_BaseMap", tex); m.mainTexture = tex;
                }
                ms[j] = m; changed = true;
            }
            if (changed) r.sharedMaterials = ms;
        }
    }
    static string NormName(string n) {
        var sb = new System.Text.StringBuilder();
        foreach (char c in (n ?? "").ToLowerInvariant()) if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString().Replace("etcpng", "").Replace("png", "").Replace("jpg", "");
    }
    static string glbStateOwner = "";   // which car glbTexByMat/glbPrimMats describe
    static bool suppressGlbLookup;      // cache-hit fixup while state is another car's
    static Texture2D LookupGlbTex(string matName) {
        if (suppressGlbLookup) return null;
        string key = NormName(matName);
        if (key.Length == 0) return null;
        if (glbTexByMat.TryGetValue(key, out var t)) return t;
        foreach (var kv in glbTexByMat)
            if (kv.Key.Length > 4 && (key.Contains(kv.Key) || kv.Key.Contains(key))) return kv.Value;
        return null;
    }
    static void ExtractGlbTextures(byte[] bytes, string owner) {
        glbStateOwner = owner;
        glbTexByMat.Clear(); glbTexByIndex.Clear(); glbMatNames.Clear(); glbPrimMats.Clear();
        try {
            if (bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != 0x46546C67) return;  // 'glTF'
            int jsonLen = (int)BitConverter.ToUInt32(bytes, 12);
            string json = System.Text.Encoding.UTF8.GetString(bytes, 20, jsonLen);
            var root = JsonUtility.FromJson<GlbRoot>(json);
            if (root?.materials == null) return;
            // primitive material indices in scene order (depth-first nodes)
            if (root.scenes != null && root.nodes != null && root.meshes != null &&
                root.scene >= 0 && root.scene < root.scenes.Length) {
                void Walk(int ni) {
                    if (ni < 0 || ni >= root.nodes.Length) return;
                    var node = root.nodes[ni];
                    if (node.mesh >= 0 && node.mesh < root.meshes.Length &&
                        root.meshes[node.mesh].primitives != null)
                        foreach (var prim in root.meshes[node.mesh].primitives)
                            glbPrimMats.Add(prim.material);
                    if (node.children != null) foreach (var c in node.children) Walk(c);
                }
                if (root.scenes[root.scene].nodes != null)
                    foreach (var ni in root.scenes[root.scene].nodes) Walk(ni);
            }
            if (root.images == null || root.bufferViews == null) {
                foreach (var m in root.materials) { glbTexByIndex.Add(null); glbMatNames.Add(m.name); }
                return;
            }
            int binOff = 20 + jsonLen + 8;   // BIN chunk header
            var decoded = new Texture2D[root.images.Length];
            long decodedPixels = 0;
            for (int i = 0; i < root.materials.Length; i++) {
                glbTexByIndex.Add(null); glbMatNames.Add(root.materials[i].name);
                var m = root.materials[i];
                int ti = m.pbrMetallicRoughness?.baseColorTexture?.index ?? -1;
                if (ti < 0 || root.textures == null || ti >= root.textures.Length) continue;
                int ii = root.textures[ti].source;
                if (ii < 0 || ii >= root.images.Length) continue;
                if (decoded[ii] == null) {
                    int bv = root.images[ii].bufferView;
                    if (bv < 0 || bv >= root.bufferViews.Length) continue;
                    var view = root.bufferViews[bv];
                    if (view.byteLength <= 0 || view.byteLength > 48 * 1024 * 1024 ||
                        view.byteOffset < 0 || binOff + view.byteOffset + view.byteLength > bytes.Length)
                        continue;   // malformed / absurd embedded image
                    if (decodedPixels > MaxImportTexturePixels) {
                        Debug.LogWarning("ImportedCar: embedded texture budget reached, skipping more images");
                        continue;
                    }
                    var data = new byte[view.byteLength];
                    Array.Copy(bytes, binOff + view.byteOffset, data, 0, view.byteLength);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                    if (!tex.LoadImage(data)) { UnityEngine.Object.Destroy(tex); continue; }
                    tex.name = root.images[ii].name ?? m.name;
                    tex.wrapMode = TextureWrapMode.Repeat; tex.anisoLevel = 4;
                    tex = CapTexture(tex);
                    decodedPixels += (long)tex.width * tex.height;
                    decoded[ii] = tex;
                }
                glbTexByIndex[i] = decoded[ii];
                glbTexByMat[NormName(m.name)] = decoded[ii];
                if (root.images[ii].name != null) glbTexByMat[NormName(root.images[ii].name)] = decoded[ii];
                // glTFast may name the Unity material after the mesh
                // (LOD_A_BODY_mm_misc) not the glTF material: index the
                // distinctive name tokens too (misc, body, carbon...)
                foreach (var src in new[] { m.name, root.images[ii].name }) {
                    if (src == null) continue;
                    foreach (var tok in src.ToLowerInvariant().Split(
                                 new[] { '_', '.', '-', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                        if ((tok.Length >= 4 || tok == "ext") && tok != "etc" && tok != "png" && tok != "jpg" &&
                            !glbTexByMat.ContainsKey(tok)) glbTexByMat[tok] = decoded[ii];
                }
            }
            Debug.Log($"ImportedCar: embedded GLB textures decoded {glbTexByMat.Count} material keys");
        } catch (Exception ex) { Debug.LogWarning("ImportedCar GLB textures: " + ex.Message); }
    }

    // ---------------- FBX via native ufbx ----------------
#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_FbxLoad(string path, out int tris, out int mats);
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_FbxCopy(float[] pos, float[] nrm, float[] uv, int[] mat);
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int PR_FbxMaterial(int i, float[] rgba,
        System.Text.StringBuilder name, int nameLen,
        out IntPtr texData, out int texLen,
        System.Text.StringBuilder texName, int texNameLen);
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern void PR_FbxFree();
#endif

    static bool LoadFbx(string path, Transform parent) {
#if UNITY_IOS && !UNITY_EDITOR
        if (PR_FbxLoad(path, out int tris, out int matCount) == 0) {
            Status = "FBX 解析失败"; PR_FbxFree(); return false;
        }
        if (tris <= 0 || tris > MaxImportTris) {
            Status = $"模型面数太多了（{tris / 10000} 万面，上限 {MaxImportTris / 10000} 万面），请减面后再导入";
            PR_FbxFree(); return false;
        }
        try {
            var pos = new float[tris * 9]; var nrm = new float[tris * 9];
            var uv = new float[tris * 6]; var matIdx = new int[tris];
            int t = PR_FbxCopy(pos, nrm, uv, matIdx);
            var byMat = new Dictionary<int, List<int>>();
            for (int i = 0; i < t; i++) {
                if (!byMat.TryGetValue(matIdx[i], out var l)) byMat[matIdx[i]] = l = new List<int>();
                l.Add(i);
            }
            var verts = new Vector3[t * 3]; var norms = new Vector3[t * 3]; var uvs = new Vector2[t * 3];
            for (int i = 0; i < t * 3; i++) {
                verts[i] = new Vector3(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
                norms[i] = new Vector3(nrm[i * 3], nrm[i * 3 + 1], nrm[i * 3 + 2]);
                uvs[i] = new Vector2(uv[i * 2], uv[i * 2 + 1]);
            }
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.vertices = verts; mesh.normals = norms; mesh.uv = uvs;
            mesh.subMeshCount = byMat.Count;
            var mats = new Material[byMat.Count];
            int sub = 0;
            foreach (var kv in byMat) {
                var idx = new int[kv.Value.Count * 3];
                for (int i = 0; i < kv.Value.Count; i++) {
                    idx[i * 3] = kv.Value[i] * 3; idx[i * 3 + 1] = kv.Value[i] * 3 + 1; idx[i * 3 + 2] = kv.Value[i] * 3 + 2;
                }
                mesh.SetTriangles(idx, sub);
                mats[sub] = FbxMaterial(path, kv.Key, matCount);
                sub++;
            }
            mesh.RecalculateBounds();
            var go = new GameObject("fbx");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats;
            return true;
        } finally { PR_FbxFree(); }
#else
        Status = "FBX 导入仅 iOS 可用";
        return false;
#endif
    }

#if UNITY_IOS && !UNITY_EDITOR
    static Material FbxMaterial(string fbxPath, int i, int matCount) {
        var rgba = new float[4] { 0.8f, 0.8f, 0.8f, 1f };
        string name = "", texName = "";
        Texture2D tex = null;
        if (i >= 0 && i < matCount) {
            var nameSb = new System.Text.StringBuilder(256);
            var texSb = new System.Text.StringBuilder(512);
            if (PR_FbxMaterial(i, rgba, nameSb, 256, out IntPtr texData, out int texLen, texSb, 512) != 0) {
                name = nameSb.ToString(); texName = texSb.ToString();
                if (texData != IntPtr.Zero && texLen > 0) {
                    var bytes = new byte[texLen];
                    System.Runtime.InteropServices.Marshal.Copy(texData, bytes, 0, texLen);
                    tex = new Texture2D(2, 2);
                    if (!tex.LoadImage(bytes)) { UnityEngine.Object.Destroy(tex); tex = null; }
                    else tex = CapTexture(tex);
                }
            }
        }
        if (tex == null && texName.Length > 0) {
            // external texture beside the FBX (or in a .fbm folder next to it)
            string dir = Path.GetDirectoryName(fbxPath);
            string file = Path.GetFileName(texName.Replace('\\', '/'));
            foreach (string cand in new[] {
                         Path.Combine(dir, file),
                         Path.Combine(dir, Path.GetFileNameWithoutExtension(fbxPath) + ".fbm", file) }) {
                if (!File.Exists(cand)) continue;
                tex = new Texture2D(2, 2);
                if (tex.LoadImage(File.ReadAllBytes(cand))) { tex = CapTexture(tex); break; }
                UnityEngine.Object.Destroy(tex); tex = null;
            }
        }
        string n = name.ToLowerInvariant();
        if (n.Contains("glass")) return Urp.CarGlass();
        var col = new Color(rgba[0], rgba[1], rgba[2], rgba[3]);
        if (tex != null && col.r > 0.75f && col.g > 0.75f && col.b > 0.75f) col = Color.white;
        var m = Urp.Lit(col, 0.1f, 0.6f);
        if (tex != null) m.mainTexture = tex;
        m.name = name.Length > 0 ? name : "fbx";
        return m;
    }
#endif

    // ---------------- ZIP / 7Z / RAR ----------------
    // ZIP via built-in System.IO.Compression. 7Z/RAR via SharpCompress
    // (Assets/Plugins/SharpCompress.dll) called DIRECTLY, not by reflection:
    // a reflection-only reference is stripped by IL2CPP, which is exactly
    // how "7z/rar 解压组件未装入" happened on device. The direct reference
    // keeps ArchiveFactory and the SevenZip/Rar readers reachable for the
    // linker (link.xml preserve=all was too much - it dragged in every
    // transitive dependency and failed the Unity stage).
    // Extracts model + texture files, returns the biggest model inside.
    public static string ExtractArchive(string path, string dir = null) {
        dir = dir ?? Dir;   // captured on the main thread when run on a worker
        try {
            if (Path.GetExtension(path).ToLowerInvariant() == ".zip")
                return ExtractZip(path, dir);
            string outDir = Path.Combine(dir, "imported",
                Path.GetFileNameWithoutExtension(path));
            Directory.CreateDirectory(outDir);
            string best = null; long bestSize = -1, total = 0;
            using (var archive = SharpCompress.Archives.ArchiveFactory.Open(path)) {
                foreach (var entry in archive.Entries) {
                    if (entry.IsDirectory || entry.Key == null) continue;
                    long size = entry.Size;
                    string ext = Path.GetExtension(entry.Key).ToLowerInvariant();
                    bool model = ext == ".glb" || ext == ".fbx" || ext == ".kn5";
                    bool texture = ext == ".jpg" || ext == ".jpeg" || ext == ".png" ||
                                   ext == ".dds" || ext == ".tga" || ext == ".bmp";
                    if (!model && !texture) continue;
                    if (size > MaxImportBytes) continue;
                    if (texture && size > 32L * 1024 * 1024) continue;
                    total += size;
                    if (total > 500L * 1024 * 1024) { Status = "压缩包太大了"; return null; }
                    Status = "解压中 " + Path.GetFileName(entry.Key);
                    string dst = Path.Combine(outDir, Path.GetFileName(entry.Key));
                    using (var src = entry.OpenEntryStream())
                    using (var dstF = File.Create(dst)) src.CopyTo(dstF);
                    if (model && size > bestSize) { best = dst; bestSize = size; }
                }
            }
            if (best == null) Status = "压缩包里没有 GLB/FBX/KN5";
            else Status = "已解压 " + Path.GetFileName(path);
            return best;
        } catch (Exception ex) {
            var inner = ex is TargetInvocationException tie && tie.InnerException != null
                ? tie.InnerException : ex;
            Status = "解压失败: " + inner.Message;
            Debug.LogWarning("ImportedCar archive: " + inner);
            return null;
        }
    }


    // ZIP via built-in System.IO.Compression: no plugin dependency
    static string ExtractZip(string path, string dir) {
        string outDir = Path.Combine(dir, "imported",
            Path.GetFileNameWithoutExtension(path));
        Directory.CreateDirectory(outDir);
        string best = null; long bestSize = -1, total = 0;
        using (var zip = System.IO.Compression.ZipFile.OpenRead(path)) {
            foreach (var entry in zip.Entries) {
                string ext = Path.GetExtension(entry.FullName).ToLowerInvariant();
                bool model = ext == ".glb" || ext == ".fbx" || ext == ".kn5";
                bool texture = ext == ".jpg" || ext == ".jpeg" || ext == ".png" ||
                               ext == ".dds" || ext == ".tga" || ext == ".bmp";
                if ((!model && !texture) || entry.Length > MaxImportBytes) continue;
                if (texture && entry.Length > 32L * 1024 * 1024) continue;
                total += entry.Length;
                if (total > 500L * 1024 * 1024) { Status = "压缩包太大了"; return null; }
                Status = "解压中 " + Path.GetFileName(entry.FullName);
                string dst = Path.Combine(outDir, Path.GetFileName(entry.FullName));
                using (var src = entry.Open())
                using (var dstF = File.Create(dst)) src.CopyTo(dstF);
                if (model && entry.Length > bestSize) { best = dst; bestSize = entry.Length; }
            }
        }
        Status = best == null ? "压缩包里没有 GLB/FBX/KN5" : "已解压 " + Path.GetFileName(path);
        return best;
    }

    // ---------------- KN5 (unencrypted) ----------------
    static string ReadStr(BinaryReader br) {
        int n = br.ReadInt32();
        if (n < 0 || n > 4096) throw new Exception("kn5 string length");
        return System.Text.Encoding.UTF8.GetString(br.ReadBytes(n));
    }

    static bool LoadKn5(string path, Transform parent) {
        using (var br = new BinaryReader(File.OpenRead(path))) {
            string magic = ReadStr(br);
            if (magic != "sc6969") { Status = "KN5 已加密或格式不对"; return false; }
            int version = br.ReadInt32();
            if (version > 5) br.ReadInt32();               // extra header int in v6
            int texCount = br.ReadInt32();
            if (texCount < 0 || texCount > 4096) { Status = "KN5 格式不对"; return false; }
            for (int i = 0; i < texCount; i++) {           // skip embedded DDS textures
                br.ReadInt32(); ReadStr(br);
                int size = br.ReadInt32();
                if (size < 0 || size > 64 * 1024 * 1024) { Status = "KN5 格式不对"; return false; }
                br.ReadBytes(size);
            }
            var matNames = new List<string>();
            int matCount = br.ReadInt32();
            if (matCount < 0 || matCount > 4096) { Status = "KN5 格式不对"; return false; }
            for (int i = 0; i < matCount; i++) {
                matNames.Add(ReadStr(br)); ReadStr(br);    // name, shader
                br.ReadInt32();                            // blend mode
                br.ReadBoolean();                          // alpha tested
                br.ReadInt32();                            // depth mode
                int props = br.ReadInt32();
                for (int p = 0; p < props; p++) {
                    ReadStr(br); br.ReadSingle();
                    br.ReadBytes(8 + 12 + 16);             // vec2+vec3+vec4
                }
                int texs = br.ReadInt32();
                for (int t = 0; t < texs; t++) { ReadStr(br); br.ReadInt32(); ReadStr(br); }
            }
            int meshes = 0; long verts = 0;
            ReadNode(br, parent, matNames, ref meshes, ref verts, 0);
            Status = meshes > 0 ? $"KN5 {meshes} 个部件(无贴图)" : "KN5 无网格";
            return meshes > 0;
        }
    }

    static void ReadNode(BinaryReader br, Transform parent, List<string> matNames, ref int meshes, ref long verts, int depth) {
        if (depth > 64) throw new Exception("kn5 nesting too deep");
        string name = ReadStr(br);
        int children = br.ReadInt32();
        br.ReadBoolean();                                  // active
        int type = br.ReadInt32();                         // 1 dummy, 2 mesh, 3 skinned
        var go = new GameObject(string.IsNullOrEmpty(name) ? "kn5" : name);
        go.transform.SetParent(parent, false);
        if (type == 1) {
            var m = new float[16];
            for (int i = 0; i < 16; i++) m[i] = br.ReadSingle();
            // AC matrix is row-major with translation in m[12..14]; mirror X for Unity handedness
            go.transform.localPosition = new Vector3(-m[12], m[13], m[14]);
            var rot = new Matrix4x4(
                new Vector4(m[0], m[1], m[2], 0), new Vector4(m[4], m[5], m[6], 0),
                new Vector4(m[8], m[9], m[10], 0), new Vector4(0, 0, 0, 1));
            if (rot.ValidTRS()) go.transform.localRotation = rot.rotation;
        } else if (type == 2 || type == 3) {
            br.ReadBoolean(); br.ReadBoolean(); br.ReadBoolean();   // castShadow, visible, transparent
            int vc = br.ReadInt32();
            verts += vc;
            if (vc < 0 || vc > 4000000 || verts > 6000000) throw new Exception("kn5 vertex count too large");
            var vertsArr = new Vector3[vc]; var norms = new Vector3[vc]; var uvs = new Vector2[vc];
            for (int i = 0; i < vc; i++) {
                vertsArr[i] = new Vector3(-br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                norms[i] = new Vector3(-br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                uvs[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
                br.ReadBytes(12);                          // tangent
            }
            int ic = br.ReadInt32();
            if (ic < 0 || ic > 12000000) throw new Exception("kn5 index count too large");
            var idx = new int[ic];
            for (int i = 0; i < ic; i += 3) {              // flip winding for mirrored X
                idx[i] = br.ReadUInt16(); idx[i + 2] = br.ReadUInt16(); idx[i + 1] = br.ReadUInt16();
            }
            if (ic % 3 != 0) for (int i = ic - ic % 3; i < ic; i++) br.ReadUInt16();
            int matId = br.ReadInt32();
            br.ReadInt32();                                // layer
            br.ReadSingle(); br.ReadSingle();              // lod in/out
            br.ReadBytes(16);                              // bounding sphere
            br.ReadBoolean();                              // renderable
            if (type == 3) {                               // skinned: bone weights, skip
                int bones = br.ReadInt32();
                for (int b = 0; b < bones; b++) { ReadStr(br); br.ReadBytes(64); }
            }
            var mesh = new Mesh { name = name };
            if (vc > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = vertsArr; mesh.normals = norms; mesh.uv = uvs; mesh.triangles = idx;
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            string mn = matId >= 0 && matId < matNames.Count ? matNames[matId].ToLowerInvariant() : "";
            var col = mn.Contains("glass") || mn.Contains("window") ? new Color(0.05f, 0.08f, 0.1f)
                    : mn.Contains("tyre") || mn.Contains("tire") || mn.Contains("rubber") ? new Color(0.02f, 0.02f, 0.02f)
                    : mn.Contains("light") ? new Color(0.9f, 0.9f, 0.85f)
                    : new Color(0.55f, 0.57f, 0.6f);
            var km = Urp.Lit(col, 0.2f, 0.6f); km.name = mn.Length > 0 ? mn : "kn5";
            go.AddComponent<MeshRenderer>().sharedMaterial = km;
            meshes++;
        }
        if (children < 0 || children > 8192) throw new Exception("kn5 child count");
        for (int i = 0; i < children; i++) ReadNode(br, go.transform, matNames, ref meshes, ref verts, depth + 1);
    }
}

public class CarImportPicker : MonoBehaviour {
    public void OnPicked(string path) {
        ImportedCar.LastPicked = path;
        ImportedCar.PickVersion++;
        ImportedCar.Status = "已收到 " + System.IO.Path.GetFileName(path);
    }
}
