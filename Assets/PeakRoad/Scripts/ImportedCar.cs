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
//  GLB : loaded with glTFast (com.unity.cloud.gltfast, added to the manifest;
//        called by reflection so this file still compiles if the package is
//        removed). Embedded textures/materials come with it.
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

    // Load the chosen file into root, replacing its current children on success.
    // The fallback own-car stays visible until the import is ready.
    public static async void LoadInto(GameObject root, string path) {
        try {
            var holder = new GameObject("ImportedCar");
            holder.SetActive(false);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (IsArchive(path)) {
                string inner = ExtractArchive(path);
                if (inner == null) { UnityEngine.Object.Destroy(holder); return; }
                path = inner;
                ext = Path.GetExtension(path).ToLowerInvariant();
            }
            bool ok = ext == ".kn5" ? LoadKn5(path, holder.transform)
                    : ext == ".glb" ? await LoadGlb(path, holder.transform)
                    : ext == ".fbx" ? LoadFbx(path, holder.transform)
                    : false;
            if (!ok || root == null) { UnityEngine.Object.Destroy(holder); return; }
            Normalize(holder, 4.8f);
            for (int i = root.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(root.transform.GetChild(i).gameObject);
            holder.transform.SetParent(root.transform, false);
            holder.SetActive(true);
            Status = "已导入 " + Path.GetFileName(path);
            Debug.Log("ImportedCar: " + Status);
        } catch (Exception ex) {
            Status = "导入失败: " + ex.Message;
            Debug.LogWarning("ImportedCar: " + ex);
        }
    }

    // Scale longest horizontal axis to targetLength, centre, ground at y=0,
    // optional 180 flip (garage toggle) for models whose nose points -Z.
    static void Normalize(GameObject go, float targetLength) {
        Bounds Measure() {
            var r = go.GetComponentsInChildren<Renderer>();
            var b = r.Length > 0 ? r[0].bounds : new Bounds();
            for (int i = 1; i < r.Length; i++) b.Encapsulate(r[i].bounds);
            return b;
        }
        var b1 = Measure();
        float len = Mathf.Max(b1.size.x, b1.size.z);
        if (len > 0.001f) go.transform.localScale = Vector3.one * (targetLength / len);
        if (PlayerPrefs.GetInt("car.importedFlip", 0) == 1)
            go.transform.localRotation = Quaternion.Euler(0, 180, 0);
        var b2 = Measure();
        go.transform.localPosition = new Vector3(-b2.center.x, -b2.min.y, -b2.center.z);
        foreach (var c in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.Destroy(c);
    }

    static async Task<bool> LoadGlb(string path, Transform parent) {
        var type = Type.GetType("GLTFast.GltfImport, glTFast") ??
                   Type.GetType("GLTFast.GltfImport, Unity glTFast");
        if (type == null) { Status = "glTFast 未装入"; return false; }
        object gltf = Activator.CreateInstance(type);
        byte[] bytes = File.ReadAllBytes(path);
        var load = type.GetMethod("Load", new[] { typeof(byte[]) });
        var task = (Task)load.Invoke(gltf, new object[] { bytes });
        await task;
        if (!(bool)task.GetType().GetProperty("Result").GetValue(task)) { Status = "GLB 解析失败"; return false; }
        foreach (var m in type.GetMethods()) {
            if (m.Name != "InstantiateMainSceneAsync" && m.Name != "InstantiateMainScene") continue;
            var ps = m.GetParameters();
            if (ps.Length == 0 || ps[0].ParameterType != typeof(Transform)) continue;
            var args = new object[ps.Length];
            args[0] = parent;
            for (int i = 1; i < ps.Length; i++)
                args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : Activator.CreateInstance(ps[i].ParameterType);
            object r = m.Invoke(gltf, args);
            if (r is Task t) { await t; return true; }
            return true;
        }
        Status = "glTFast 接口不匹配";
        return false;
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
                if (tex.LoadImage(File.ReadAllBytes(cand))) break;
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

    // ---------------- ZIP / 7Z / RAR via SharpCompress ----------------
    // Called by reflection (like glTFast) so a missing/incompatible plugin
    // assembly can never break the Unity build; archive import then reports
    // unavailable instead. Extracts model + texture files, returns the
    // biggest model inside.
    public static string ExtractArchive(string path) {
        try {
            if (Path.GetExtension(path).ToLowerInvariant() == ".zip")
                return ExtractZip(path);
            var factory = Type.GetType("SharpCompress.Archives.ArchiveFactory, SharpCompress");
            if (factory == null) { Status = "7z/rar 解压组件未装入"; return null; }
            string outDir = Path.Combine(Dir, "imported",
                Path.GetFileNameWithoutExtension(path));
            Directory.CreateDirectory(outDir);
            string best = null; long bestSize = -1;
            object archive = factory.GetMethod("Open", new[] { typeof(string) })
                                    .Invoke(null, new object[] { path });
            using (archive as IDisposable) {
                var entries = (System.Collections.IEnumerable)
                    archive.GetType().GetProperty("Entries").GetValue(archive);
                foreach (object entry in entries) {
                    var et = entry.GetType();
                    if ((bool)et.GetProperty("IsDirectory").GetValue(entry)) continue;
                    string key = (string)et.GetProperty("Key").GetValue(entry);
                    if (key == null) continue;
                    long size = (long)et.GetProperty("Size").GetValue(entry);
                    string ext = Path.GetExtension(key).ToLowerInvariant();
                    bool model = ext == ".glb" || ext == ".fbx" || ext == ".kn5";
                    bool texture = ext == ".jpg" || ext == ".jpeg" || ext == ".png" ||
                                   ext == ".dds" || ext == ".tga" || ext == ".bmp";
                    if (!model && !texture) continue;
                    if (size > 300L * 1024 * 1024) continue;
                    string dst = Path.Combine(outDir, Path.GetFileName(key));
                    using (var src = (Stream)et.GetMethod("OpenEntryStream").Invoke(entry, null))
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
    static string ExtractZip(string path) {
        string outDir = Path.Combine(Dir, "imported",
            Path.GetFileNameWithoutExtension(path));
        Directory.CreateDirectory(outDir);
        string best = null; long bestSize = -1;
        using (var zip = System.IO.Compression.ZipFile.OpenRead(path)) {
            foreach (var entry in zip.Entries) {
                string ext = Path.GetExtension(entry.FullName).ToLowerInvariant();
                bool model = ext == ".glb" || ext == ".fbx" || ext == ".kn5";
                bool texture = ext == ".jpg" || ext == ".jpeg" || ext == ".png" ||
                               ext == ".dds" || ext == ".tga" || ext == ".bmp";
                if ((!model && !texture) || entry.Length > 300L * 1024 * 1024) continue;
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
            for (int i = 0; i < texCount; i++) {           // skip embedded DDS textures
                br.ReadInt32(); ReadStr(br);
                int size = br.ReadInt32(); br.ReadBytes(size);
            }
            var matNames = new List<string>();
            int matCount = br.ReadInt32();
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
            int meshes = 0;
            ReadNode(br, parent, matNames, ref meshes);
            Status = meshes > 0 ? $"KN5 {meshes} 个部件(无贴图)" : "KN5 无网格";
            return meshes > 0;
        }
    }

    static void ReadNode(BinaryReader br, Transform parent, List<string> matNames, ref int meshes) {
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
            var verts = new Vector3[vc]; var norms = new Vector3[vc]; var uvs = new Vector2[vc];
            for (int i = 0; i < vc; i++) {
                verts[i] = new Vector3(-br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                norms[i] = new Vector3(-br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                uvs[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
                br.ReadBytes(12);                          // tangent
            }
            int ic = br.ReadInt32();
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
            mesh.vertices = verts; mesh.normals = norms; mesh.uv = uvs; mesh.triangles = idx;
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            string mn = matId >= 0 && matId < matNames.Count ? matNames[matId].ToLowerInvariant() : "";
            var col = mn.Contains("glass") || mn.Contains("window") ? new Color(0.05f, 0.08f, 0.1f)
                    : mn.Contains("tyre") || mn.Contains("tire") || mn.Contains("rubber") ? new Color(0.02f, 0.02f, 0.02f)
                    : mn.Contains("light") ? new Color(0.9f, 0.9f, 0.85f)
                    : new Color(0.55f, 0.57f, 0.6f);
            go.AddComponent<MeshRenderer>().sharedMaterial = Urp.Lit(col, 0.2f, 0.6f);
            meshes++;
        }
        for (int i = 0; i < children; i++) ReadNode(br, go.transform, matNames, ref meshes);
    }
}

public class CarImportPicker : MonoBehaviour {
    public void OnPicked(string path) {
        ImportedCar.LastPicked = path;
        ImportedCar.PickVersion++;
        ImportedCar.Status = "已收到 " + System.IO.Path.GetFileName(path);
    }
}
