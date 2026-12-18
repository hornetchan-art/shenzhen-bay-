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
//  FBX : no reliable pure-managed runtime loader exists and the repo has no
//        Assimp/native plugin, so FBX is listed but not loadable - convert
//        to GLB first (Blender: export glTF Binary).
public static class ImportedCar {
    public static string Dir => Application.persistentDataPath;
    public static string Status = "";

    public static List<string> Scan() {
        var list = new List<string>();
        try {
            foreach (var f in Directory.GetFiles(Dir)) {
                string e = Path.GetExtension(f).ToLowerInvariant();
                if (e == ".glb" || e == ".kn5" || e == ".fbx") list.Add(f);
            }
        } catch (Exception ex) { Status = ex.Message; }
        list.Sort();
        return list;
    }

    public static bool Supported(string path) {
        string e = Path.GetExtension(path).ToLowerInvariant();
        return e == ".glb" || e == ".kn5";
    }

    // Load the chosen file into root, replacing its current children on success.
    // The fallback own-car stays visible until the import is ready.
    public static async void LoadInto(GameObject root, string path) {
        try {
            var holder = new GameObject("ImportedCar");
            holder.SetActive(false);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            bool ok = ext == ".kn5" ? LoadKn5(path, holder.transform)
                    : ext == ".glb" ? await LoadGlb(path, holder.transform)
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
