using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

// -autoshot-cars (autoshot.yml mode cars): the four brand cars (Carrera 4S /
// Huracán STO / GT3 RS / 女武神) parked on the Shenzhen Bay Bridge, front and
// rear 3/4 at swatch 0 (factory) and swatch 3 (赛道红), proving only the main
// paint recolours - glass/tyres/carbon/lights/interior/badges/driver stay,
// and the STO rear-deck panel stays glass. CI software-render shots, not
// device screenshots.
public partial class AutoShot {
    IEnumerator CarSpots(string dir, PeakRoadGame game, StringWriter log, Stopwatch clock) {
        phase = "brand cars";
        game.Teleport(0.12f * game.RouteLength);
        yield return Frames(2);
        var car = game.CarTransform; var cam = game.Cam;
        if (car == null || cam == null) yield break;
        game.enabled = false;                       // camera stays where it is put
        foreach (var r in car.GetComponentsInChildren<Renderer>()) r.enabled = false;
        var f = car.forward; f.y = 0; f.Normalize();
        var rgt = Vector3.Cross(Vector3.up, f);
        int origPaint = CarPaint.Index;
        // U8 first (lan 2027-01-01: SUV yaw 180 in the horizontal plane -
        // front shot must show the nose, rear shot the tail), then brand cars
        var spots = new System.Collections.Generic.List<(int ci, string tag)> { (2, "u8_suv") };
        string[] tags = { "carrera4s", "huracan", "gt3rs", "valkyrie", "deepblue_gt500k", "white_angular" };
        for (int ci = CarChoice.CarreraIndex; ci <= CarChoice.WhiteAngularIndex; ci++) spots.Add((ci, tags[ci - 8]));
        foreach (var (ci, tag) in spots) {
            var root = new GameObject("BrandCar " + tag);
            root.transform.position = car.position + f * 11f + rgt * 3.4f;
            root.transform.rotation = Quaternion.LookRotation(f);   // nose forward (+Z local)
            Material paint = null;
            if (ci == CarChoice.ValkyrieIndex) {
                ImportedCar.LoadBundledValkyrie(root, m => paint = m);
                float t0 = Time.realtimeSinceStartup;
                while (paint == null && Time.realtimeSinceStartup - t0 < 120f) yield return Frames(1);
                yield return Frames(3);
            } else {
                var prefab = Resources.Load<GameObject>(CarChoice.Models[ci]);
                if (prefab == null) { log.WriteLine($"{tag}: model missing"); Destroy(root); continue; }
                var inst = Instantiate(prefab);
                CityBuilder.NormalizeCarModel(inst, CarChoice.Lengths[ci]);
                inst.transform.SetParent(root.transform, false);
                foreach (var c in inst.GetComponentsInChildren<Collider>()) Destroy(c);
                paint = CarChoice.ApplyMaterials(inst, ci);
                yield return Frames(2);
            }
            // counts + bounds for the log (draw calls ~ material slots)
            var rends = root.GetComponentsInChildren<Renderer>();
            var mats = new HashSet<string>(); long tris = 0; int slots = 0;
            Bounds b = rends.Length > 0 ? rends[0].bounds : new Bounds();
            foreach (var r in rends) {
                b.Encapsulate(r.bounds); slots += r.sharedMaterials.Length;
                foreach (var m in r.sharedMaterials) if (m != null) mats.Add(m.name);
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) tris += (int)mf.sharedMesh.GetIndexCount(0) / 3;
            }
            string line = $"{tag}: renderers={rends.Length} slots={slots} materials={mats.Count} tris={tris} " +
                          $"bounds=({b.size.x:0.00},{b.size.y:0.00},{b.size.z:0.00}) paint={(paint != null ? paint.name : "null")}";
            log.WriteLine(line); Debug.Log("AUTOSHOT " + line);
            var centre = root.transform.position + Vector3.up * 0.55f;
            void CamAt(Vector3 local) {
                cam.transform.position = root.transform.TransformPoint(local);
                cam.transform.LookAt(centre);
            }
            foreach (int sw in new[] { 0, 3 }) {
                CarPaint.Index = sw;
                if (paint != null) CarPaint.Apply(new List<Material> { paint });
                yield return Frames(2);
                CamAt(new Vector3(4.6f, 2.0f, 5.2f));    // front 3/4
                yield return Frames(2);
                yield return Shot(dir, $"car_{tag}_sw{sw}_front", game, log, clock);
                CamAt(new Vector3(4.6f, 2.4f, -5.2f));   // rear 3/4 (STO deck, GT3 wing/driver)
                yield return Frames(2);
                yield return Shot(dir, $"car_{tag}_sw{sw}_rear", game, log, clock);
            }
            if (ci == CarChoice.Gt3Index) {
                // driver kept (lan): side view + cockpit view from the seat
                CamAt(new Vector3(6.5f, 1.1f, 0f));
                yield return Frames(2);
                yield return Shot(dir, "car_gt3rs_side_driver", game, log, clock);
                cam.transform.position = root.transform.TransformPoint(new Vector3(0.32f, 1.05f, -0.35f));
                cam.transform.LookAt(root.transform.TransformPoint(new Vector3(0.32f, 0.95f, 6f)));
                yield return Frames(2);
                yield return Shot(dir, "car_gt3rs_cockpit_driver", game, log, clock);
            }
            Destroy(root);
            yield return Frames(1);
        }
        CarPaint.Index = origPaint;
        foreach (var r in car.GetComponentsInChildren<Renderer>()) r.enabled = true;
        game.enabled = true;
    }
}
