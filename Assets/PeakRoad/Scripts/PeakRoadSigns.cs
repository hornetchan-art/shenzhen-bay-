using UnityEngine;

// Road signs in the merged world (RoadSigns): the load stage, and a test hook that parks the car on
// a given road level (autoshot sign spots under or beside other roads)
public partial class PeakRoadGame {
    RoadSigns signs;
    public RoadSigns Signs => signs;

    // street trees, forest trees and street lamps are not placed inside a sign's footprint
    // (SignFootprints: legs + panel plan + 0.5 m), read on first use, before the 行道树 stage
    SignFootprints signFoot; bool signFootRead;
    readonly int[] signCleared = new int[3];    // street trees, forest trees, lamps not placed
    bool InSign(Vector2 p, int what) {
        if (!signFootRead) { signFoot = SignFootprints.Load(); signFootRead = true; }
        if (signFoot == null || !signFoot.Blocks(p)) return false;
        signCleared[what]++;
        return true;
    }
    public string SignClearance =>
        $"not placed inside the footprints of {(signFoot != null ? signFoot.Signs : 0)} signs (legs + panel plan + {SignFootprints.Clear} m): " +
        $"street trees {signCleared[0]}, forest trees {signCleared[1]}, lamps {signCleared[2]}";

    void BuildSigns() {
        if (world == null) return;
        signs = new GameObject("RoadSigns").AddComponent<RoadSigns>();
        signs.transform.SetParent(world.transform, false);
        signs.Load(world, szCity);
    }

    // PlaceAtForTest, but on the road nearest to height yHint (within 3 m) instead of the highest
    // one; falls back to the highest road at the point (or the ground beside it)
    public void PlaceOnRoadForTest(Vector2 xz, float yawDeg, float yHint) {
        if (world == null) return;
        x = xz.x; z = xz.y; yaw = yawDeg * Mathf.Deg2Rad; v = 0;
        var hit = world.Query(xz, yHint, false, 3f);
        if (!hit.ok) hit = world.Query(xz, 1000f, true, 2000f);
        y = (hit.ok ? hit.h : world.OffSurface(xz, 0)) - PeakTrack.RoadLift;
        onStruct = hit.ok && hit.structure; curRoad = hit.ok ? hit.road : -1;
        state = State.Free; msg = null;
        Recentre(true);
        PlaceCar(0, true);
        if (tiles.follow != null) tiles.Preload(car.position, tiles.LoadRadius);              // render coordinates
        if (photoBld != null && photoBld.follow != null) photoBld.Preload(car.position, 600f);
        if (traffic != null) traffic.Populate();
    }
}
