using System.Collections;
using System.IO;
using UnityEngine;

// Automated visual check for CI (no device needed):
//   ShenzhenBay -autoshot <dir>
// Visits a few points on Peak Road, drives a short stretch, writes PNG screenshots and
// a status log into <dir>, then quits.
public class AutoShot : MonoBehaviour {
    IEnumerator Start() {
        var args = System.Environment.GetCommandLineArgs();
        string dir = "autoshot";
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-autoshot") dir = args[i + 1];
        Directory.CreateDirectory(dir);
        var game = GetComponent<PeakRoadGame>();
        var log = new StringWriter();
        yield return new WaitForSeconds(2f);

        float[] stops = { 8f, 620f, 1650f, 2700f, 3600f };
        for (int k = 0; k < stops.Length; k++) {
            game.Teleport(stops[k]);
            yield return WaitTiles(12f);
            yield return Shot(dir, $"{k:00}_s{stops[k]:0000}_parked", game, log);
            game.autoGas = true; game.autoSteer = true;
            yield return new WaitForSeconds(4f);
            game.autoGas = false;
            yield return WaitTiles(6f);
            yield return Shot(dir, $"{k:00}_s{stops[k]:0000}_driving", game, log);
            game.autoSteer = false;
        }
        File.WriteAllText(Path.Combine(dir, "status.txt"), log.ToString());
        Debug.Log("AUTOSHOT DONE\n" + log);
        Application.Quit(0);
    }

    IEnumerator WaitTiles(float maxSeconds) {
        var tiles = FindAnyObjectByType<PhotoTiles>();
        float t = 0;
        while (t < maxSeconds && tiles != null && tiles.Pending > 0) { t += Time.unscaledDeltaTime; yield return null; }
        yield return new WaitForSeconds(0.5f);
    }

    IEnumerator Shot(string dir, string name, PeakRoadGame game, StringWriter log) {
        yield return new WaitForEndOfFrame();
        // read the back buffer (the ScreenCapture module is not in this project's packages)
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(dir, name + ".jpg"), tex.EncodeToJPG(80));
        Destroy(tex);
        string line = $"{name}: {game.Status()} fps={1f / Mathf.Max(1e-4f, Time.smoothDeltaTime):0}";
        log.WriteLine(line);
        Debug.Log("AUTOSHOT " + line);
    }
}
