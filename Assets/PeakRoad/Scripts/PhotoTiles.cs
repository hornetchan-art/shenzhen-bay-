using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

// Streams the baked LandsD photomesh around the car.
// Data: Resources/PeakRoad/tileindex.json + tiles/<id>.bytes (gzip) + tiles/<id>c.jpg,
// produced by hk-race/tools/unity_bake (see its README) (road strip already carved out, simplified).
// Near bands (0-1) load within LoadRadius of the car and unload beyond UnloadRadius;
// far bands (2-3) are small and stay loaded. Tile coordinates are in this object's frame
// (the Hong Kong frame), so it can sit inside a larger world (the corridor map).
public class PhotoTiles : MonoBehaviour {
    [Serializable] class Tile { public string id; public string tex; public int band; public float[] c; public float r; public int tris; }
    [Serializable] class Index { public Tile[] tiles; }

    public Transform follow;
    // Resources folder with tileindex.json and tiles/ (PeakRoad: the Peak photomesh; Corridor/photo:
    // the Hong Kong buildings along the corridor route). Set right after AddComponent.
    public string Folder = "PeakRoad";
    // material for the tiles (null: Unlit/Texture); the corridor's photomesh buildings use
    // PeakRoad/BuildingFar, which needs the building centres of PRT2 tiles (uv2)
    public Material Template;
    public float LoadRadius = 900f, UnloadRadius = 1150f;
    public int MaxLoadsPerFrame = 3;
    public int MaxBand = 3;           // the corridor map uses the near bands only
    public int Loaded => live.Count;
    public int Total => Idx.tiles.Length;
    public int Pending { get; private set; }

    Index index;
    Index Idx {   // loaded on first use, so Folder can be set after AddComponent
        get {
            if (index == null) {
                var a = Resources.Load<TextAsset>(Folder + "/tileindex");
                index = a != null ? JsonUtility.FromJson<Index>(a.text) : new Index { tiles = new Tile[0] };
                if (a == null) Debug.LogWarning("PhotoTiles: no " + Folder + "/tileindex");
            }
            return index;
        }
    }
    readonly Dictionary<int, GameObject> live = new Dictionary<int, GameObject>();
    readonly Dictionary<int, Texture2D> textures = new Dictionary<int, Texture2D>();
    Shader unlit;
    float nextScan;

    void Awake() { unlit = Shader.Find("Unlit/Texture"); }

    void Update() {
        if (follow == null || Time.time < nextScan) return;
        AutoShot.phase = "tiles scan";
        nextScan = Time.time + 0.2f;
        var p = transform.InverseTransformPoint(follow.position);
        var want = new List<(float d, int i)>();
        for (int i = 0; i < Idx.tiles.Length; i++) {
            var t = Idx.tiles[i];
            if (t.band > MaxBand) continue;
            float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(t.c[0], t.c[2])) - t.r;
            bool far = t.band >= 2;
            bool isLive = live.ContainsKey(i);
            if (!isLive && (far || d < LoadRadius)) want.Add((far ? -1e6f + d : d, i));
            else if (isLive && !far && d > UnloadRadius) Unload(i);
        }
        want.Sort((a, b) => a.d.CompareTo(b.d));
        Pending = want.Count;
        for (int k = 0; k < Mathf.Min(MaxLoadsPerFrame, want.Count); k++) Load(want[k].i);
    }

    // Load everything near a point right away (start of race / teleport).
    public void Preload(Vector3 p, float radius) {
        p = transform.InverseTransformPoint(p);   // p is a world position
        for (int i = 0; i < Idx.tiles.Length; i++) {
            var t = Idx.tiles[i];
            if (t.band > MaxBand) continue;
            float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(t.c[0], t.c[2])) - t.r;
            if (!live.ContainsKey(i) && (t.band >= 2 || d < radius)) Load(i);
        }
    }

    public System.Collections.IEnumerator PreloadAsync(Vector3 p, float radius, int perFrame, System.Action<int> progress) {
        p = transform.InverseTransformPoint(p);   // p is a world position
        int n = 0;
        for (int i = 0; i < Idx.tiles.Length; i++) {
            var t = Idx.tiles[i];
            if (t.band > MaxBand) continue;
            float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(t.c[0], t.c[2])) - t.r;
            if (live.ContainsKey(i) || !(t.band >= 2 || d < radius)) continue;
            try { Load(i); } catch (Exception e) { Debug.LogException(e); live[i] = null; }
            if (++n % perFrame == 0) { progress?.Invoke(n); yield return null; }
        }
    }

    void Load(int i) {
        var t = Idx.tiles[i];
        var asset = Resources.Load<TextAsset>(Folder + "/tiles/" + t.id);
        if (asset == null) { live[i] = null; return; }
        var mesh = Decode(asset.bytes, t.id);
        Resources.UnloadAsset(asset);
        var go = new GameObject(t.id);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mat = Template != null ? new Material(Template) : new Material(unlit);
        if (t.tex != null) {
            var tex = Resources.Load<Texture2D>(Folder + "/tiles/" + t.tex);
            if (tex != null) { tex.wrapMode = TextureWrapMode.Clamp; mat.mainTexture = tex; textures[i] = tex; }
        }
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        live[i] = go;
    }

    void Unload(int i) {
        if (live.TryGetValue(i, out var go) && go != null) {
            Destroy(go.GetComponent<MeshFilter>().sharedMesh);
            Destroy(go.GetComponent<MeshRenderer>().sharedMaterial);
            Destroy(go);
        }
        live.Remove(i);
        if (textures.TryGetValue(i, out var tex)) { Resources.UnloadAsset(tex); textures.Remove(i); }
    }

    // "PRT1" | nv | ni | centre xyz | scale xyz | wide | int16 pos * 3nv | uint16 uv * 2nv | indices
    // "PRT2" = PRT1 + u32 nb after wide, u16 building per vertex after the UVs, f32 (x, z) per building
    static Mesh Decode(byte[] gz, string name) {
        byte[] b;
        using (var ms = new MemoryStream(gz))
        using (var z = new GZipStream(ms, CompressionMode.Decompress))
        using (var outMs = new MemoryStream()) { z.CopyTo(outMs); b = outMs.ToArray(); }
        int o = 4;
        int nv = BitConverter.ToInt32(b, o); o += 4;
        int ni = BitConverter.ToInt32(b, o); o += 4;
        var c = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8)); o += 12;
        var s = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8)); o += 12;
        bool wide = BitConverter.ToInt32(b, o) != 0; o += 4;
        bool v2 = b[3] == (byte)'2';
        int nb = 0;
        if (v2) { nb = BitConverter.ToInt32(b, o); o += 4; }
        var v = new Vector3[nv]; var uv = new Vector2[nv];
        for (int k = 0; k < nv; k++, o += 6)
            v[k] = new Vector3(c.x + BitConverter.ToInt16(b, o) * s.x, c.y + BitConverter.ToInt16(b, o + 2) * s.y, c.z + BitConverter.ToInt16(b, o + 4) * s.z);
        for (int k = 0; k < nv; k++, o += 4)
            uv[k] = new Vector2(BitConverter.ToUInt16(b, o) / 65535f, BitConverter.ToUInt16(b, o + 2) / 65535f);
        Vector2[] uv2 = null;
        if (v2) {
            var bi = new int[nv];
            for (int k = 0; k < nv; k++, o += 2) bi[k] = BitConverter.ToUInt16(b, o);
            var cen = new Vector2[nb];
            for (int k = 0; k < nb; k++, o += 8) cen[k] = new Vector2(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4));
            uv2 = new Vector2[nv];
            for (int k = 0; k < nv; k++) uv2[k] = cen[Mathf.Min(bi[k], nb - 1)];
        }
        var tri = new int[ni];
        for (int k = 0; k < ni; k++) { tri[k] = wide ? BitConverter.ToInt32(b, o) : BitConverter.ToUInt16(b, o); o += wide ? 4 : 2; }
        var m = new Mesh { name = name };
        if (wide) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.vertices = v; m.uv = uv; if (uv2 != null) m.uv2 = uv2; m.triangles = tri;
        m.RecalculateBounds();
        return m;
    }
}
