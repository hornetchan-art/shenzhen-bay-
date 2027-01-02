using System.Collections;
using UnityEngine;

// Headless start-up test for CI (no GPU needed):
//   ShenzhenBay -batchmode -nographics -smoketest -logFile -
// Checks that the menu comes up, then loads each map until it is ready, logging
// "SMOKE ..." lines and every error/exception, and quits with code 0 (ok) or 1.
public class SmokeTest : MonoBehaviour {
    static int errors;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install() {
        if (!LaunchArgs.Has("-smoketest")) return;
        Application.logMessageReceived += (msg, stack, type) => {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors++;
        };
        var go = new GameObject("SmokeTest");
        DontDestroyOnLoad(go);
        go.AddComponent<SmokeTest>();
    }

    IEnumerator Start() {
        var t0 = Time.realtimeSinceStartup;
        yield return Frames(5);
        var menu = FindAnyObjectByType<GameMenu>();
        Debug.Log($"SMOKE menu {(menu != null ? "ok" : "MISSING")} after {Time.realtimeSinceStartup - t0:0.0}s errors={errors}");
        bool ok = menu != null;
        ok &= GarageCheck();
        bool importOk = false;
        yield return ImportCheck(r => importOk = r);
        ok &= importOk;
        foreach (var map in new[] { "peak", "binhai", "corridor" }) {
            menu = FindAnyObjectByType<GameMenu>();
            if (menu == null) { Debug.Log("SMOKE no menu to launch " + map); ok = false; break; }
            int before = errors; float t = Time.realtimeSinceStartup;
            menu.Launch(map);
            PeakRoadGame game = null;
            while (Time.realtimeSinceStartup - t < 300f) {
                yield return null;
                game = FindAnyObjectByType<PeakRoadGame>();
                if (game != null && game.Ready) break;
            }
            bool ready = game != null && game.Ready;
            Debug.Log($"SMOKE {map} ready={ready} in {Time.realtimeSinceStartup - t:0.0}s new errors={errors - before} status={(game != null ? game.Status() : "no game")}");
            if (ready) Debug.Log($"SMOKE {map} memory: {MemoryReport()}");
            if (ready) Debug.Log($"SMOKE {map} minimap: {game.MiniMapCheck()}");
            if (ready) Debug.Log($"SMOKE {map} trees: {TreeImpostors.Summary()}");
            ok &= ready && errors == before;
            if (ready) {   // drive a little
                game.autoGas = true; game.autoSteer = true;
                yield return Frames(120);
                game.autoGas = false;
                Debug.Log($"SMOKE {map} after driving: {game.Status()} errors={errors}");
                if (map == "binhai") {
                    Debug.Log("SMOKE binhai " + game.ProbeRoute(200));
                    Debug.Log("SMOKE binhai " + game.ProbeObstacles(out int blockedB));   // piers and trunks are solid
                    ok &= blockedB == 0;
                    // city editor: sample circuit builds, save round-trips,
                    // track surface is drivable (never written to the save)
                    string ed = game.EditorTestScene();
                    Debug.Log("SMOKE binhai " + ed);
                    ok &= ed.Contains("round-trip 20") && ed.Contains("ok=True") && ed.Contains("fast=True") && ed.Contains("flat=0.00");
                    game.EditorTestExit();
                }
                if (map == "corridor") {
                    Debug.Log("SMOKE corridor " + game.ProbeRoute(400));
                    Debug.Log("SMOKE corridor " + game.ProbeObstacles(out int blockedC));
                    ok &= blockedC == 0;
                    // road signs: the game's own re-check of the bake (no sign on a carriageway, in a
                    // building, on another bridge deck, off its ground or deck, or in a tunnel tube)
                    // and signs of every kind in both regions
                    var sg = game.Signs;
                    Debug.Log("SMOKE corridor signs: " + (sg != null ? sg.Report : "none"));
                    Debug.Log("SMOKE corridor signs clearance: " + game.SignClearance);
                    bool signsOk = sg != null && sg.Dropped("road") == 0 && sg.Dropped("building") == 0 && sg.Dropped("deck") == 0
                                   && sg.Dropped("support") == 0 && sg.Dropped("tunnel") == 0;
                    for (int kind = 0; kind < 3 && signsOk; kind++)
                        for (int region = 0; region < 2; region++) signsOk &= sg.Count(kind, region) > 0;
                    ok &= signsOk;
                    Debug.Log("SMOKE corridor " + game.ProbeSeaCircuit(out bool seaOk));
                    ok &= seaOk;
                    // no traffic car inside the circuit zone (phantom cars on
                    // the deck, lan 2026-12-22)
                    var traffic = FindAnyObjectByType<Traffic>();
                    if (traffic != null) {
                        Debug.Log("SMOKE corridor " + traffic.ProbeSpawnExclusion(out bool exclOk));
                        ok &= exclOk;
                        Debug.Log("SMOKE corridor " + traffic.ProbeE6(out bool e6Ok));
                        ok &= e6Ok;
                        Debug.Log("SMOKE corridor " + traffic.ProbeHkTaxi(out bool hkOk));
                        ok &= hkOk;
                        Debug.Log("SMOKE corridor " + traffic.ProbeMpv(out bool mpvOk));
                        ok &= mpvOk;
                        Debug.Log("SMOKE corridor " + traffic.ProbeNightLights(out bool nightOk));
                        ok &= nightOk;
                    }
                    Debug.Log($"SMOKE corridor approach aprons {game.WorldApproachAprons} endcaps {game.WorldBridgeEndCaps} bridgeEnds {game.WorldBridgeEnds}");
                    ok &= game.WorldApproachAprons > 100;
                    ok &= game.WorldApproachAprons + game.WorldBridgeEndCaps >= game.WorldBridgeEnds;   // scan rule: every bridge end finished, no square step
                    // drive a little at each checkpoint: bridge, highway, Ting Kau, Tsing Kwai, harbour tunnel exit, Peak Road
                    foreach (var f in new[] { 0.12f, 0.201f, 0.386f, 0.561f, 0.731f, 0.86f, 0.948f, 0.99f }) {
                        game.TeleportForTest(f * game.RouteLength);
                        game.autoGas = true;
                        yield return Frames(90);
                        game.autoGas = false;
                        Debug.Log($"SMOKE corridor at {f:0.000}: {game.Status()} errors={errors}");
                    }
                    // bridge, Tsing Long Hwy, West Kowloon Hwy, Western Harbour Crossing (46.2 km) at
                    // ~130 km/h; Robinson Road (narrow, winding) at ~50 km/h
                    yield return Smoothness(game, new[] { (0.12f, 36f), (0.40f, 36f), (0.74f, 36f), (0.852f, 36f), (0.90f, 14f) });
                    // the signs' memory: their own textures + meshes + lists, and the allocated
                    // total with them and after destroying them and unloading their assets
                    if (sg != null) {
                        const float MB = 1024f * 1024f;
                        float own = sg.OwnBytes / MB;
                        long withSigns = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                        sg.Unload();
                        yield return Resources.UnloadUnusedAssets();
                        long afterUnload = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                        Debug.Log($"SMOKE corridor signs memory: own {own:0.0} MB; allocated {withSigns / MB:0} MB with signs, {afterUnload / MB:0} MB after unloading");
                    }
                    ok &= errors == before;
                }
            }
            GameMenu.BackToMenu();
            yield return Frames(10);
        }
        Debug.Log($"SMOKE done ok={ok} errors={errors} total {Time.realtimeSinceStartup - t0:0.0}s");
        Application.Quit(ok ? 0 : 1);
    }


    // Garage regression (lan device fix37: IndexOutOfRange in GameMenu.Garage,
    // white angular unselectable): every per-car array must cover all cars,
    // and the two 500k cars (12 GT material, 13 white textured) must load
    // and recolour paint only.
    static bool GarageCheck() {
        int n = CarChoice.Names.Length;
        bool arrays = GameMenu.carInfo.Length == n && CarChoice.Models.Length == n
            && CarChoice.Textures.Length == n && CarChoice.PaintMasks.Length == n
            && CarChoice.PaintLum.Length == n && CarChoice.Lengths.Length == n
            && CarChoice.Swatches.Length == n && CarChoice.Amphibious.Length == n
            && CarChoice.Flying.Length == n;
        bool cars = true; string detail = "";
        int keepPaint = CarPaint.Index;
        foreach (int ci in new[] { CarChoice.DeepBlueGt500kIndex, CarChoice.WhiteAngularIndex, CarChoice.SkyBlueIndex, CarChoice.SkyBlueCompIndex, CarChoice.SkyGtIndex, CarChoice.Ux500eIndex, CarChoice.MpvIndex }) {
            var prefab = Resources.Load<GameObject>(CarChoice.Models[ci]);
            if (prefab == null) { cars = false; detail += $" {ci}:no-model"; continue; }
            var inst = Object.Instantiate(prefab);
            var paint = CarChoice.ApplyMaterials(inst, ci);
            CarPaint.Index = 3;   // race red
            if (paint != null) CarPaint.Apply(new System.Collections.Generic.List<Material> { paint });
            bool recoloured = paint != null && (paint.HasProperty("_PaintAmount")
                ? paint.GetFloat("_PaintAmount") > 0.5f
                : paint.color.r > 0.3f && paint.color.g < 0.2f);
            detail += $" {ci}:{CarChoice.Names[ci]} paint={(paint != null ? paint.name : "null")} recoloured={recoloured}";
            cars &= paint != null && recoloured;
            if (ci == CarChoice.SkyBlueIndex || ci == CarChoice.MpvIndex) {
                // glass split into its own semi-transparent GlassTint material,
                // never the paint material, so recolour cannot touch it
                bool glass = false;
                foreach (var r in inst.GetComponentsInChildren<Renderer>())
                    foreach (var m in r.sharedMaterials)
                        if (m != null && m.name == "GlassTint" && m != paint) glass = true;
                detail += $" glass{ci}={glass}";
                cars &= glass;
            }
            Object.Destroy(inst);
        }
        CarPaint.Index = keepPaint;
        // Henderson magenta regression (fix48/fix49): FBX + original texture
        // asset on the plain URP Lit template, no normal-map keyword
        var hFbx = Resources.Load<GameObject>("henderson_tower");
        var hTex = Resources.Load<Texture2D>("henderson_tex");
        var hMat = Urp.Lit(Color.white, 0f, 0.5f);
        bool henderson = hFbx != null && hTex != null
            && hMat.shader.name == "Universal Render Pipeline/Lit"
            && !hMat.IsKeywordEnabled("_NORMALMAP");
        detail += $" hendersonFbx={hFbx != null} hendersonTex={(hTex != null ? hTex.width + "x" + hTex.height : "null")} hendersonShader={hMat.shader.name}";
        cars &= henderson;
        // Two IFC Hunyuan FBX near/far + texture must load (fix118)
        var iFbx = Resources.Load<GameObject>("ifc_tower");
        var iFar = Resources.Load<GameObject>("ifc_tower_far");
        var iOne = Resources.Load<GameObject>("ifc_one");
        var iOneFar = Resources.Load<GameObject>("ifc_one_far");
        var iTex = Resources.Load<Texture2D>("ifc_tex");
        bool ifc = iFbx != null && iFar != null && iTex != null
            && iOne != null && iOneFar != null
            && iFbx.GetComponentsInChildren<Renderer>(true).Length > 0
            && iFar.GetComponentsInChildren<Renderer>(true).Length > 0
            && iOne.GetComponentsInChildren<Renderer>(true).Length > 0
            && iOneFar.GetComponentsInChildren<Renderer>(true).Length > 0;
        detail += $" ifcFbx={iFbx != null} ifcFar={iFar != null} ifcOne={iOne != null} ifcOneFar={iOneFar != null} ifcTex={(iTex != null ? iTex.width + "x" + iTex.height : "null")}";
        cars &= ifc;
        // Ping An Finance Centre FBX must load (invisible fix53 was the
        // unparented holder vs floating origin, not the asset)
        var pFbx = Resources.Load<GameObject>("pingan_tower");
        int pRends = pFbx != null ? pFbx.GetComponentsInChildren<Renderer>(true).Length : 0;
        detail += $" pinganFbx={pFbx != null} pinganRenderers={pRends}";
        cars &= pFbx != null && pRends > 0;
        // Chinese landmarks FBX must load (paifang/pavilion, lan 2026-12-28;
        // lanterns removed same day)
        var pfFbx = Resources.Load<GameObject>("paifang_gate");
        var pvFbx = Resources.Load<GameObject>("pavilion");
        bool chinese = pfFbx != null && pvFbx != null
            && pfFbx.GetComponentsInChildren<Renderer>(true).Length > 0
            && pvFbx.GetComponentsInChildren<Renderer>(true).Length > 0;
        detail += $" paifangFbx={pfFbx != null} pavilionFbx={pvFbx != null}";
        cars &= chinese;
        // ICC / HKCEC glass landmark FBX must load (lan 2026-12-28)
        var iccFbx = Resources.Load<GameObject>("icc_tower");
        var hkcecFbx = Resources.Load<GameObject>("hkcec");
        var elFbx = Resources.Load<GameObject>("elements");
        bool glassLm = iccFbx != null && hkcecFbx != null
            && iccFbx.GetComponentsInChildren<Renderer>(true).Length > 0
            && hkcecFbx.GetComponentsInChildren<Renderer>(true).Length > 0
            && elFbx != null && elFbx.GetComponentsInChildren<Renderer>(true).Length > 0;
        detail += $" iccFbx={iccFbx != null} hkcecFbx={hkcecFbx != null} elementsFbx={elFbx != null}";
        cars &= glassLm;
        // Shenzhen Bay Tower C Hunyuan low FBX + texture must load (lan 2027-01-02)
        var cFbx = Resources.Load<GameObject>("c_tower");
        var cTex = Resources.Load<Texture2D>("c_tower_tex");
        bool ctower = cFbx != null && cTex != null
            && cFbx.GetComponentsInChildren<Renderer>(true).Length > 0;
        detail += $" cTowerFbx={cFbx != null} cTowerTex={(cTex != null ? cTex.width + "x" + cTex.height : "null")}";
        cars &= ctower;
        // Landmark night shaders must compile/ship (night28 GlassFacade
        // had a duplicated HLSLINCLUDE and a dropped _PR_PhotoFar: the
        // ICC curtain liner rendered solid pink on device, lan 2027-01-03)
        bool lmShaders = true;
        foreach (var tn in new[] { "GlassFacade", "LandmarkLit", "LampPool" }) {
            var tm = Resources.Load<Material>("PeakRoad/materials/" + tn);
            bool ok = tm != null && tm.shader != null && tm.shader.isSupported
                      && !tm.shader.name.Contains("InternalError");
            detail += $" {tn}Shader={ok}";
            lmShaders &= ok;
        }
        cars &= lmShaders;
        Debug.Log($"SMOKE garage cars={n} arraysOk={arrays} ok={arrays && cars}{detail}");
        return arrays && cars;
    }

    // Import pipeline regression check: a synthetic one-triangle GLB and a
    // .7z containing it (base64, generated offline) must extract (SharpCompress)
    // and load (glTFast) in the player - both were silently IL2CPP-stripped
    // when only referenced by reflection ("glTFast 未装入" / "7z 组件未装入").
    static System.Collections.IEnumerator ImportCheck(System.Action<bool> done) {
        const string glb64 = "Z2xURgIAAACQAgAASAIAAEpTT057ImFzc2V0Ijp7InZlcnNpb24iOiIyLjAifSwic2NlbmUiOjAsInNjZW5lcyI6W3sibm9kZXMiOlswXX1dLCJub2RlcyI6W3sibWVzaCI6MH1dLCJtZXNoZXMiOlt7InByaW1pdGl2ZXMiOlt7ImF0dHJpYnV0ZXMiOnsiUE9TSVRJT04iOjB9LCJpbmRpY2VzIjoxLCJtYXRlcmlhbCI6MH1dfV0sIm1hdGVyaWFscyI6W3sicGJyTWV0YWxsaWNSb3VnaG5lc3MiOnsiYmFzZUNvbG9yRmFjdG9yIjpbMSwwLDAsMV0sIm1ldGFsbGljRmFjdG9yIjowLjEsInJvdWdobmVzc0ZhY3RvciI6MC41fX1dLCJhY2Nlc3NvcnMiOlt7ImJ1ZmZlclZpZXciOjAsImNvbXBvbmVudFR5cGUiOjUxMjYsImNvdW50IjozLCJ0eXBlIjoiVkVDMyIsIm1pbiI6Wy0xLDAsMF0sIm1heCI6WzEsMSwwXX0seyJidWZmZXJWaWV3IjoxLCJjb21wb25lbnRUeXBlIjo1MTIzLCJjb3VudCI6MywidHlwZSI6IlNDQUxBUiJ9XSwiYnVmZmVyVmlld3MiOlt7ImJ1ZmZlciI6MCwiYnl0ZU9mZnNldCI6MCwiYnl0ZUxlbmd0aCI6MzZ9LHsiYnVmZmVyIjowLCJieXRlT2Zmc2V0IjozNiwiYnl0ZUxlbmd0aCI6Nn1dLCJidWZmZXJzIjpbeyJieXRlTGVuZ3RoIjo0NH1dfSAgICwAAABCSU4AAACAvwAAAAAAAAAAAACAPwAAAAAAAAAAAAAAAAAAgD8AAAAAAAABAAIAAAA=";
        const string z764 = "N3q8ryccAARpSLoPyAEAAAAAAAAVAAAAAAAAAC7/db7gAtMBXV0AM5sGldn4/xYCsm1YsHiup2+jrCFA99sNKMOQbt0UNQkPX37p4gMXr5vALV55HkHtAsIiDrfNJbYapdgtYMyjzohM6lSs6BjCCWlXRUlKKrBGF8KWr0PvhT8CB8760vTNZ/g3qkorhgnU7cS7FlxnxBrYoAWw7awfHdOcsJAiI+R/3j6Sos0tuZbwL7LgegIvemF/SOtSpLxcMR6GjFM/N6eQI/6Tt+6fwqyYTJTITJFhBea9HgsoT2NVFCZ31Ps3ZZ2z4GyEtG3HXotgdsU9zuz/v8efnpLOm4f9a8AX+h/BWG9C8diDPt0+wqlKVweafcrTIQn5Ow2ZLFqwxdrNRqNcmSIHWA45e6kI6GAaIYYtGa/gnQJiw31x8Ir1D+XIKnedKxpNn5IM3aGW0aAX76utEtsS3z0U4nUHirbZZxpb6z8xXNeUeQtXrVdu9rXmmvyLQ36bAIxCgSyIAADgAGAAW10AAIEzB64P1ToOxlck0c/j92TRWslv34CaU9nIR6LtdQNEVF09ITaOL8HT0qFjNW+cV9U7FiKr2Kn3gf72OSM0O/jhOvvU7+vaGJyDIZuTcs5B02XtjXV50AAAAAAXBoFlAQljAAcLAQABISEBGAxhAAA=";
        string dir = Application.persistentDataPath;
        string glbPath = System.IO.Path.Combine(dir, "smoke_testcar.glb");
        string z7Path = System.IO.Path.Combine(dir, "smoke_testcar.7z");
        System.IO.File.WriteAllBytes(glbPath, System.Convert.FromBase64String(glb64));
        System.IO.File.WriteAllBytes(z7Path, System.Convert.FromBase64String(z764));
        string inner = ImportedCar.ExtractArchive(z7Path);
        bool extractOk = inner != null && System.IO.File.Exists(inner);
        Debug.Log($"SMOKE import 7z extract ok={extractOk} inner={inner} status={ImportedCar.Status}");
        var holder = new GameObject("SmokeImport");
        ImportedCar.LoadedPath = "";
        ImportedCar.LoadInto(holder, glbPath);
        float t = Time.realtimeSinceStartup;
        while (ImportedCar.LoadedPath != glbPath && Time.realtimeSinceStartup - t < 30f)
            yield return null;
        int renderers = holder.GetComponentsInChildren<Renderer>(true).Length;
        // imported materials must be converted off the glTFast shader graphs:
        // a stripped variant renders solid magenta on device (pink car)
        int pink = 0;
        foreach (var r in holder.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
                if (m == null || m.shader == null || m.shader.name.Contains("InternalError") ||
                    m.shader.name.StartsWith("glTF")) pink++;
        bool loadOk = ImportedCar.LoadedPath == glbPath && renderers > 0 && pink == 0;
        Debug.Log($"SMOKE import glb load ok={loadOk} renderers={renderers} pinkMats={pink} status={ImportedCar.Status}");
        // textured GLB (embedded PNG, Valkyrie-style material name): the
        // base-colour texture must survive conversion off the glTFast
        // shader graph (lan's imported Valkyrie showed no texture)
        const string texGlb64 = "Z2xURgIAAACEBQAAkAQAAEpTT057ImFzc2V0IjogeyJ2ZXJzaW9uIjogIjIuMCJ9LCAic2NlbmUiOiAwLCAic2NlbmVzIjogW3sibm9kZXMiOiBbMF19XSwgIm5vZGVzIjogW3sibWVzaCI6IDAsICJuYW1lIjogIkxPRF9BX0JPRFlfbW1fbWlzYyJ9XSwgIm1lc2hlcyI6IFt7InByaW1pdGl2ZXMiOiBbeyJhdHRyaWJ1dGVzIjogeyJQT1NJVElPTiI6IDAsICJOT1JNQUwiOiAxLCAiVEVYQ09PUkRfMCI6IDJ9LCAiaW5kaWNlcyI6IDMsICJtYXRlcmlhbCI6IDB9XX1dLCAibWF0ZXJpYWxzIjogW3sibmFtZSI6ICIyMDIwX2FzdG9ubWFydGluX3ZhbGt5cmllX21pc2MuZXRjLnBuZyIsICJwYnJNZXRhbGxpY1JvdWdobmVzcyI6IHsiYmFzZUNvbG9yVGV4dHVyZSI6IHsiaW5kZXgiOiAwfSwgIm1ldGFsbGljRmFjdG9yIjogMC41LCAicm91Z2huZXNzRmFjdG9yIjogMC41fX1dLCAidGV4dHVyZXMiOiBbeyJzb3VyY2UiOiAwfV0sICJpbWFnZXMiOiBbeyJidWZmZXJWaWV3IjogNCwgIm1pbWVUeXBlIjogImltYWdlL3BuZyIsICJuYW1lIjogIm1pc2MuZXRjIn1dLCAiYWNjZXNzb3JzIjogW3siYnVmZmVyVmlldyI6IDAsICJjb21wb25lbnRUeXBlIjogNTEyNiwgImNvdW50IjogNCwgInR5cGUiOiAiVkVDMyIsICJtaW4iOiBbLTEsIDAsIDBdLCAibWF4IjogWzEsIDEsIDBdfSwgeyJidWZmZXJWaWV3IjogMSwgImNvbXBvbmVudFR5cGUiOiA1MTI2LCAiY291bnQiOiA0LCAidHlwZSI6ICJWRUMzIn0sIHsiYnVmZmVyVmlldyI6IDIsICJjb21wb25lbnRUeXBlIjogNTEyNiwgImNvdW50IjogNCwgInR5cGUiOiAiVkVDMiJ9LCB7ImJ1ZmZlclZpZXciOiAzLCAiY29tcG9uZW50VHlwZSI6IDUxMjMsICJjb3VudCI6IDYsICJ0eXBlIjogIlNDQUxBUiJ9XSwgImJ1ZmZlclZpZXdzIjogW3siYnVmZmVyIjogMCwgImJ5dGVPZmZzZXQiOiAwLCAiYnl0ZUxlbmd0aCI6IDQ4fSwgeyJidWZmZXIiOiAwLCAiYnl0ZU9mZnNldCI6IDQ4LCAiYnl0ZUxlbmd0aCI6IDQ4fSwgeyJidWZmZXIiOiAwLCAiYnl0ZU9mZnNldCI6IDk2LCAiYnl0ZUxlbmd0aCI6IDMyfSwgeyJidWZmZXIiOiAwLCAiYnl0ZU9mZnNldCI6IDEyOCwgImJ5dGVMZW5ndGgiOiAxMn0sIHsiYnVmZmVyIjogMCwgImJ5dGVPZmZzZXQiOiAxNDAsICJieXRlTGVuZ3RoIjogNzV9XSwgImJ1ZmZlcnMiOiBbeyJieXRlTGVuZ3RoIjogMjE1fV19ICAg2AAAAEJJTgAAAIC/AAAAAAAAAAAAAIA/AAAAAAAAAAAAAIA/AACAPwAAAAAAAIC/AACAPwAAAAAAAAAAAAAAAAAAgD8AAAAAAAAAAAAAgD8AAAAAAAAAAAAAgD8AAAAAAAAAAAAAgD8AAAAAAAAAAAAAgD8AAAAAAACAPwAAgD8AAAAAAACAPwAAAQACAAAAAgADAIlQTkcNChoKAAAADUlIRFIAAAAEAAAABAgGAAAAqfGefgAAABJJREFUeJxj+M/A8B+EkSCpAgA0SB/hA64EAAAAAABJRU5ErkJgggA=";
        string texPath = System.IO.Path.Combine(dir, "smoke_texcar.glb");
        System.IO.File.WriteAllBytes(texPath, System.Convert.FromBase64String(texGlb64));
        ImportedCar.LoadedPath = "";
        ImportedCar.LoadInto(holder, texPath);
        t = Time.realtimeSinceStartup;
        while (ImportedCar.LoadedPath != texPath && Time.realtimeSinceStartup - t < 30f)
            yield return null;
        for (int i = 0; i < 300 && ImportedCar.TexturedCount(holder.transform) == 0; i++) yield return null;
        int textured = ImportedCar.TexturedCount(holder.transform);
        // recolour must reach the imported paint material (Valkyrie dark
        // paint could not be recoloured, lan 2026-12-20)
        for (int i = 0; i < 600 && ImportedCar.PaintCount(holder.transform) == 0; i++) yield return null;
        int paintBefore = CarPaint.Index;
        CarPaint.Index = 3; ImportedCar.RefreshPaint(holder.transform);
        int paintMats = ImportedCar.PaintCount(holder.transform);
        CarPaint.Index = paintBefore; ImportedCar.RefreshPaint(holder.transform);
        bool texOk = ImportedCar.LoadedPath == texPath && textured > 0 && paintMats > 0;
        Debug.Log($"SMOKE import textured glb ok={texOk} texturedMats={textured} paintMats={paintMats} status={ImportedCar.Status}");
        Destroy(holder);
        // bundled Valkyrie (lan 2026-12-21: 头朝尾 + 贴图改色不行, imported
        // fine): same pipeline as import, nose must face +Z (front wheels
        // ahead of rear wheels in holder space), textures decoded, paint
        // materials present and recolour reaches them
        var vroot = new GameObject("SmokeValkyrie");
        Material vpaint = null;
        ImportedCar.LoadBundledValkyrie(vroot, m => vpaint = m);
        t = Time.realtimeSinceStartup;
        while (vpaint == null && Time.realtimeSinceStartup - t < 60f) yield return null;
        for (int i = 0; i < 300 && ImportedCar.TexturedCount(vroot.transform) < 8; i++) yield return null;
        int vtex = ImportedCar.TexturedCount(vroot.transform);
        int vpaintMats = ImportedCar.PaintCount(vroot.transform);
        float frontZ = float.MinValue, rearZ = float.MaxValue;
        foreach (var r in vroot.GetComponentsInChildren<Renderer>(true)) {
            string n = r.gameObject.name;
            float z = vroot.transform.InverseTransformPoint(r.bounds.center).z;
            if (n.Contains("WHEEL") && !n.Contains("REAR")) frontZ = Mathf.Max(frontZ, z);
            if (n.Contains("WHEEL_REAR")) rearZ = Mathf.Min(rearZ, z);
        }
        CarPaint.Index = 3; ImportedCar.RefreshPaint(vroot.transform);
        float paintAmt = vpaint != null && vpaint.HasProperty("_PaintAmount") ? vpaint.GetFloat("_PaintAmount") : -1f;
        CarPaint.Index = paintBefore; ImportedCar.RefreshPaint(vroot.transform);
        bool valkOk = vpaint != null && vtex >= 8 && vpaintMats > 0 && frontZ > rearZ && paintAmt > 0.5f;
        Debug.Log($"SMOKE bundled valkyrie ok={valkOk} textured={vtex} paintMats={vpaintMats} frontZ={frontZ:0.00} rearZ={rearZ:0.00} paintAmt={paintAmt:0.0}");
        ImportedCar.DetachValkyrie(); Destroy(vroot);
        // untextured white model, generic material names (lan 2026-12-22:
        // imported white hypercar could not recolour): fallback must pick
        // the largest light material as main paint, glass/tyre unchanged,
        // swatch 0 restores the original colour
        var white = new GameObject("SmokeWhiteModel");
        Material BodyMat(string n, Color c) { var m = Urp.Lit(c, 0.1f, 0.6f); m.name = n; return m; }
        var bodyM = BodyMat("Material.001", Color.white);
        var glassM = BodyMat("Material.002", new Color(0.05f, 0.05f, 0.06f));
        var tyreM = BodyMat("Material.003", new Color(0.03f, 0.03f, 0.03f));
        void Part(string n, Material m, Vector3 pos) {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = n; go.transform.SetParent(white.transform, false);
            go.transform.localPosition = pos;
            go.GetComponent<Renderer>().sharedMaterial = m;
        }
        Part("Mesh", bodyM, Vector3.zero); Part("Mesh.001", bodyM, Vector3.right);
        Part("Mesh.002", bodyM, Vector3.right * 2); Part("Mesh.003", bodyM, Vector3.right * 3);
        Part("Mesh.004", glassM, Vector3.up); Part("Mesh.005", tyreM, Vector3.down);
        ImportedCar.FixMaterials(white.transform);
        CarPaint.Index = 3; ImportedCar.RefreshPaint(white.transform);
        bool whiteOk = bodyM.color == CarPaint.Color
                       && glassM.color.r < 0.1f && tyreM.color.r < 0.1f;
        CarPaint.Index = 0; ImportedCar.RefreshPaint(white.transform);
        whiteOk &= bodyM.color == Color.white;
        Debug.Log($"SMOKE import white-model fallback ok={whiteOk} body={bodyM.color} glass={glassM.color} tyre={tyreM.color}");
        Destroy(white);
        // single-material whole car with vertex colours: dark triangles
        // (glass/tyre) stay dark, light triangles recolour
        var single = new GameObject("SmokeSingleMat");
        var smesh = new Mesh {
            vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.right + Vector3.up,
                               Vector3.right * 2, Vector3.right * 3, Vector3.right * 2 + Vector3.up, Vector3.right * 3 + Vector3.up },
            triangles = new[] { 0, 1, 2, 1, 3, 2, 4, 5, 6, 5, 7, 6 },
            colors32 = new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255),
                               new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255),
                               new Color32(10, 10, 10, 255), new Color32(10, 10, 10, 255),
                               new Color32(10, 10, 10, 255), new Color32(10, 10, 10, 255) },
        };
        smesh.RecalculateNormals();
        var sgo = new GameObject("Mesh");
        sgo.transform.SetParent(single.transform, false);
        sgo.AddComponent<MeshFilter>().sharedMesh = smesh;
        var sren = sgo.AddComponent<MeshRenderer>();
        sren.sharedMaterial = BodyMat("Material.001", Color.white);
        ImportedCar.FixMaterials(single.transform);
        CarPaint.Index = 3; ImportedCar.RefreshPaint(single.transform);
        var sms = sren.sharedMaterials;
        bool singleOk = sms.Length == 2 && sms[0].color.r < 0.2f && sms[1].color == CarPaint.Color;
        CarPaint.Index = paintBefore;
        Debug.Log($"SMOKE import single-material vertex-colour split ok={singleOk} mats={sms.Length}");
        Destroy(single);
        // import guards (lan 2026-12-22: imported cars freezing/crashing,
        // phantom cars): oversized file refused before parsing, decoded
        // textures capped, concurrent loads single-flight (latest wins,
        // exactly one car in the holder)
        string bigPath = System.IO.Path.Combine(dir, "smoke_bigcar.glb");
        using (var fs = System.IO.File.Create(bigPath)) fs.SetLength(ImportedCar.MaxImportBytes + 1);
        bool sizeOk = !ImportedCar.CheckImportSize(bigPath, out string sizeMsg)
                      && sizeMsg.Length > 0
                      && ImportedCar.CheckImportSize(glbPath, out _);
        System.IO.File.Delete(bigPath);
        var bigTex = new Texture2D(4096, 64, TextureFormat.RGBA32, false);
        var capped = ImportedCar.CapTexture(bigTex);
        bool capOk = capped != null && capped.width <= ImportedCar.MaxImportTextureDim;
        if (capped != null) Destroy(capped);
        var race = new GameObject("SmokeImportRace");
        ImportedCar.LoadedPath = "";
        ImportedCar.LoadInto(race, texPath);
        ImportedCar.LoadInto(race, glbPath);   // supersedes the first at once
        t = Time.realtimeSinceStartup;
        while (ImportedCar.LoadedPath != glbPath && Time.realtimeSinceStartup - t < 30f)
            yield return null;
        yield return Frames(30);   // let the stale load finish (it must not parent)
        int raceCars = race.transform.childCount;
        bool raceOk = ImportedCar.LoadedPath == glbPath && raceCars == 1;
        Debug.Log($"SMOKE import guards ok={sizeOk && capOk && raceOk} sizeRefused={sizeOk} texCapped={capOk} singleFlight={raceOk} holderCars={raceCars} status={ImportedCar.Status}");
        Destroy(race);
        done(extractOk && loadOk && texOk && valkOk && whiteOk && singleOk && sizeOk && capOk && raceOk);
    }

    static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

    // Drive the real game code at ~130 km/h along the route with smooth (analog, PD) steering at a
    // fixed 1/60 s step, and measure how unevenly the car moves from frame to frame: second
    // differences of its height, pitch and roll, and of its position seen from the camera. Shake
    // from the road data or the physics shows here; float32 rendering precision does not.
    static IEnumerator Smoothness(PeakRoadGame game, (float at, float speed)[] stops) {
        bool trafficWas = Traffic.On;
        Traffic.On = false;                // collisions with traffic made the numbers random
        foreach (var (f, target) in stops) {
            game.TeleportForTest(f * game.RouteLength);
            game.fixedStep = 1f / 60f;
            var hy = new System.Collections.Generic.List<float>(); var pi = new System.Collections.Generic.List<float>();
            var ro = new System.Collections.Generic.List<float>(); var rel = new System.Collections.Generic.List<Vector3>();
            float vmax = 0;
            for (int k = 0; k < 420; k++) {
                game.steerOverride = Mathf.Clamp(-0.08f * game.RouteOffset - 2.0f * game.HeadingError, -1f, 1f);
                game.autoGas = game.Speed < target;
                yield return null;
                if (k < 300) continue;                       // 5 s to get up to speed
                var car = game.CarTransform; var e = car.eulerAngles;
                hy.Add(car.position.y); pi.Add(Mathf.DeltaAngle(0, e.x)); ro.Add(Mathf.DeltaAngle(0, e.z));
                rel.Add(game.Cam.transform.InverseTransformPoint(car.position));
                vmax = Mathf.Max(vmax, game.Speed);
            }
            game.autoGas = false; game.steerOverride = float.NaN; game.fixedStep = 0;
            float J(System.Collections.Generic.List<float> a) { double sum = 0; for (int i = 2; i < a.Count; i++) { double d2 = a[i] - 2 * a[i - 1] + a[i - 2]; sum += d2 * d2; } return (float)System.Math.Sqrt(sum / System.Math.Max(1, a.Count - 2)); }
            double rs = 0; for (int i = 2; i < rel.Count; i++) rs += (rel[i] - 2 * rel[i - 1] + rel[i - 2]).sqrMagnitude;
            float rj = (float)System.Math.Sqrt(rs / System.Math.Max(1, rel.Count - 2));
            Debug.Log($"SMOKE smooth at {f:0.00}: {vmax * 3.6f:0} km/h, frame-to-frame jerk (RMS of 2nd differences): height {J(hy) * 1000:0.00} mm, pitch {J(pi):0.000} deg, roll {J(ro):0.000} deg, car seen from the camera {rj * 1000:0.00} mm; {game.Status()}");
        }
        Traffic.On = trafficWas;
    }

    // mesh sizes in the scene (vertex/index buffers, estimated) and the engine's own counters
    static string MemoryReport() {
        long verts = 0, idx = 0; int meshes = 0;
        foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None)) {
            var m = mf.sharedMesh; if (m == null) continue;
            meshes++; verts += m.vertexCount;
            for (int i = 0; i < m.subMeshCount; i++) idx += m.GetIndexCount(i);
        }
        long est = verts * 40 + idx * 4;   // position, normal, uv, colour + 32-bit indices
        const float MB = 1024f * 1024f;
        return $"{meshes} meshes, {verts / 1e6f:0.00} M vertices, {idx / 3e6f:0.00} M triangles, mesh data ~{est / MB:0} MB; " +
               $"allocated {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / MB:0} MB, reserved {UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong() / MB:0} MB, " +
               $"managed {UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / MB:0} MB";
    }
}
