using UnityEngine;

// One driving map = a track centreline + its scenery. The maps share the same game
// (arcade physics, timer, gates); only data and scenery differ.
// Each map's coordinates are metres east/north of its own origin; Origin is recorded so
// the maps can be placed into one world (the corridor map does that, see CorridorWorld).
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
    public bool MergedWorld;          // the open Shenzhen + Hong Kong world (CorridorWorld): the
                                      // Peak Road map and lan's city placed in one world
    public string TrackFrame;         // MergedWorld: "shenzhen" = track given in lan's city frame
    public string HudLabel;           // MergedWorld: name of the timed run in the HUD
    public float[] CheckpointFractions;
    public bool SegmentsOnly;         // fractions are split times only, no checkpoint gates/count (Journey, lan 2027-01-02: 深港不是检查点，只是分段+初始导航)
    public float FogStart, FogEnd;
    public double OriginLat, OriginLon;

    public static readonly MapConfig PeakRoad = new MapConfig {
        Id = "peak", Title = "香港 · 山顶道", TrackResource = "PeakRoad/track", BestKey = "peakroad.best",
        StartLabel = "START  PEAK ROAD", FinishLabel = "FINISH  THE PEAK",
        RoadHalf = 3.8f, Kerb = 0.45f, Lanes = 2, CentreDoubleLine = true,
        Photomesh = true, CheckpointFractions = new[] { 0.26f, 0.52f, 0.78f },
        FogStart = 400f, FogEnd = 4200f, OriginLat = 22.2675, OriginLon = 114.1600,
    };

    // 滨海大道 eastbound: Shenzhen Bay Bridge interchange -> Futian, 7.4 km, 4 lanes. A time trial
    // in the open Shenzhen + Hong Kong world (the same roads, city and terrain as the corridor).
    public static readonly MapConfig Binhai = new MapConfig {
        // track: OSRM along the corridor's own OSM ways (corridor_build.py), world frame
        Id = "binhai", Title = "深圳湾 · 滨海大道", TrackResource = "Corridor/binhai_track", BestKey = "binhai.v3.best",
        StartLabel = "START  BINHAI AVE", FinishLabel = "FINISH  FUTIAN",
        RoadHalf = 7.4f, Kerb = 0.6f, Lanes = 4, CentreDoubleLine = false,
        Photomesh = true, MergedWorld = true, HudLabel = "滨海大道计时",
        CheckpointFractions = new[] { 0.2f, 0.4f, 0.6f, 0.8f },
        FogStart = 1800f, FogEnd = 12000f, OriginLat = 22.525, OriginLon = 113.935,
    };

    // Shenzhen Bay -> Shenzhen Bay Bridge -> Kong Sham Western Hwy -> Yuen Long -> Tai Lam Tunnel
    // -> Ting Kau Bridge -> Cheung Tsing Tunnel -> West Kowloon -> Western Harbour Crossing ->
    // Mid-Levels -> Magazine Gap -> Peak Road -> The Peak, 54.2 km (OSRM route on OSM).
    // Segment splits (not checkpoints: no gates, finish does not require them):
    // end of the bridge, Tsing Long Hwy, Ting Kau Bridge, Tsing Kwai Hwy, Western
    // Harbour Crossing exit, Peak Road. Navigation to the finish is planned at
    // the start (initial navigation) and replanned on deviation.
    public static readonly MapConfig Journey = new MapConfig {
        Id = "corridor", Title = "深港全程 · 深圳湾→山顶", TrackResource = "Corridor/route_track", BestKey = "corridor.best",
        StartLabel = "START  SHENZHEN BAY", FinishLabel = "FINISH  THE PEAK",
        RoadHalf = 5.5f, Kerb = 0.5f, Lanes = 3, CentreDoubleLine = false,
        Photomesh = true, MergedWorld = true, HudLabel = "深港全程",
        SegmentsOnly = true, CheckpointFractions = new[] { 0.201f, 0.386f, 0.561f, 0.731f, 0.86f, 0.948f },
        FogStart = 1800f, FogEnd = 12000f, OriginLat = 22.40, OriginLon = 114.04,
    };

    public static MapConfig ById(string id) =>
        id == "corridor" || id == "journey" ? Journey : id == "binhai" || id == "shenzhen" ? Binhai : PeakRoad;
}
