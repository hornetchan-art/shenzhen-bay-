using UnityEngine;

// One driving map = a track centreline + its scenery. Both maps share the same game
// (rebuilt road, guardrails, arcade physics, timer); only data and scenery differ.
// Each map's coordinates are metres east/north of its own origin; Origin is recorded so
// the two maps can be placed into one world later (see docs/UNITY_ROADMAP.md).
public class MapConfig {
    public string Id, Title, TrackResource, BestKey;
    public string StartLabel, FinishLabel;
    public float RoadHalf, Kerb;
    public int Lanes;                 // painted lanes on the carriageway
    public bool CentreDoubleLine;     // two-way road (double white) vs one-way (dashed lanes)
    public bool Photomesh;            // stream the baked LandsD photomesh
    public bool ShenzhenCity;         // lan's OSM city (buildings, landmarks, streets) + DEM ground
    public bool OpenNetwork;          // drive anywhere on the road network (no guardrails); the
                                      // track only provides the start and the checkpoint gates
    public float[] CheckpointFractions;
    public float FogStart, FogEnd;
    public double OriginLat, OriginLon;

    public static readonly MapConfig PeakRoad = new MapConfig {
        Id = "peak", Title = "香港 · 山顶道", TrackResource = "PeakRoad/track", BestKey = "peakroad.best",
        StartLabel = "START  PEAK ROAD", FinishLabel = "FINISH  THE PEAK",
        RoadHalf = 3.8f, Kerb = 0.45f, Lanes = 2, CentreDoubleLine = true,
        Photomesh = true, CheckpointFractions = new[] { 0.26f, 0.52f, 0.78f },
        FogStart = 400f, FogEnd = 4200f, OriginLat = 22.2675, OriginLon = 114.1600,
    };

    // 滨海大道 eastbound: Shenzhen Bay Bridge interchange -> Futian, 7.4 km, 4 lanes.
    public static readonly MapConfig Binhai = new MapConfig {
        Id = "binhai", Title = "深圳湾 · 滨海大道", TrackResource = "Shenzhen/binhai_track", BestKey = "binhai.best",
        StartLabel = "START  BINHAI AVE", FinishLabel = "FINISH  FUTIAN",
        RoadHalf = 7.4f, Kerb = 0.6f, Lanes = 4, CentreDoubleLine = false,
        ShenzhenCity = true, OpenNetwork = true, CheckpointFractions = new[] { 0.2f, 0.4f, 0.6f, 0.8f },
        FogStart = 1500f, FogEnd = 9000f, OriginLat = 22.525, OriginLon = 113.935,
    };

    public static MapConfig ById(string id) => id == "binhai" || id == "shenzhen" ? Binhai : PeakRoad;
}
