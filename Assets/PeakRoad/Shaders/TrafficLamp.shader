// Traffic-light lamps (lan 2026-12-30: 随机黄灯闪烁5秒 红灯10秒):
// one merged kit per street-prop cell, no per-pole objects. uv1.x is
// the pole's random phase offset (0..30 s), uv1.y the lamp kind:
// 0 red, 1 amber, 2 green, 3 ped-red, 4 ped-green, 5 countdown.
// Cycle (keep in sync with TrafficSignals.cs): green 15 s, flashing
// yellow 5 s (0.5 s on / 0.5 s off), red 10 s. Ped lamps run opposite
// the vehicle lamps; the countdown box is green on green, red else.
// Unlit lamps stay as dark tinted lenses.
Shader "PeakRoad/TrafficLamp" {
    Properties { }
    SubShader {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "PeakRoadURP.hlsl"
            struct Attributes { float4 positionOS : POSITION; float2 uv1 : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv1 : TEXCOORD0; half fog : TEXCOORD1; };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.uv1 = v.uv1;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                float t = fmod(_Time.y + i.uv1.x, 30.0);
                float state = t < 15.0 ? 0.0 : t < 20.0 ? 1.0 : 2.0;   // 0 green 1 yellow 2 red
                float kind = floor(i.uv1.y + 0.5);
                half3 col; float on;
                if (kind < 0.5)      { col = half3(1.6, 0.15, 0.08); on = state > 1.5 ? 1.0 : 0.0; }
                else if (kind < 1.5) { col = half3(1.6, 0.85, 0.10);
                                       on = (state > 0.5 && state < 1.5 && fmod(t - 15.0, 1.0) < 0.5) ? 1.0 : 0.0; }
                else if (kind < 2.5) { col = half3(0.15, 1.5, 0.35); on = state < 0.5 ? 1.0 : 0.0; }
                else if (kind < 3.5) { col = half3(1.6, 0.15, 0.08); on = state < 0.5 ? 1.0 : 0.0; }        // ped red
                else if (kind < 4.5) { col = half3(0.15, 1.5, 0.35); on = state > 0.5 ? 1.0 : 0.0; }        // ped green
                else                 { col = state < 0.5 ? half3(0.15, 1.5, 0.35) : half3(1.6, 0.15, 0.08); on = 1.0; }  // countdown
                col *= on > 0.5 ? 1.0 : 0.055;   // unlit lens
                return half4(MixFog(col, i.fog), 1.0);
            }
            ENDHLSL
        }
    }
}
