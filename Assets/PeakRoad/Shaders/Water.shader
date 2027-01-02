// Sea water (URP): wind waves from a tileable wave normal map (Resources/PeakRoad/pbr/sea_normal,
// made from a Phillips spectrum, hk-race/tools/unity_bake/ocean_normal.py) sampled three times at
// different scales, directions and drift speeds so it never visibly repeats, lit with
// PR_Reflective: water's 2 % reflectance head-on rising to 55 % at grazing angles (Fresnel)
// shows the sky and the surroundings from the reflection probe (kept above the horizon, so the
// waves do not mirror the shore under the probe), the sun leaves a glitter path (HDR, so it
// blooms), and the water body is a dark green-blue that lightens where the waves face the sun. Far away the waves blur into a rougher surface, so the
// glitter widens towards the horizon as on a real sea instead of shimmering. World-space
// coordinates with the floating origin (_WorldOrigin), so no UVs are needed.
Shader "PeakRoad/Water" {
    Properties {
        [Normal][NoScaleOffset] _NormalMap ("Wave normal map", 2D) = "bump" {}
        _Deep ("Water colour", Color) = (0.015, 0.10, 0.14, 1)
        _Shallow ("Lit wave colour", Color) = (0.03, 0.20, 0.22, 1)
        _FresnelMax ("Reflectance at grazing angles", Range(0, 1)) = 0.55
        _Tile ("Metres per wave tile", Float) = 64
        _Strength ("Wave strength", Float) = 0.7
        _Speed ("Wave drift (m/s)", Float) = 0.6
        _Smooth ("Smoothness near", Range(0, 1)) = 0.93
        _SmoothFar ("Smoothness far away", Range(0, 1)) = 0.72
        _FarDistance ("Distance of the far smoothness (m)", Float) = 900
        _ShenzhenOffset ("Shenzhen offset", Vector) = (0,0,0,0)
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
        float WaterCoastY(float x) {
            float t = saturate((x - 400.0) / 4743.0), u = 1.0 - t;
            return u * u * -1280.0 + 2.0 * u * t * -1250.0 + t * t * -560.0;
        }
        CBUFFER_START(UnityPerMaterial)
            half4 _Deep, _Shallow;
            float _Tile, _Strength, _Speed, _Smooth, _SmoothFar, _FarDistance, _FresnelMax;
            float4 _ShenzhenOffset;  // Shenzhen local -> absolute world xz (GroundZones)
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; };
        ENDHLSL

        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half fog : TEXCOORD1; };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            // how far one layer tilts the normal towards x and z (the normal is (tilt.x, 1, tilt.y)):
            // tile in metres, direction and speed of its drift, rotation of the layer
            float2 Waves(float2 xz, float tile, float2 dir, float speed, float angle) {
                float s = sin(angle), c = cos(angle);
                float2 uv = float2(c * xz.x - s * xz.y, s * xz.x + c * xz.y) / tile + dir * (speed * _Time.y / tile);
                half3 n = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv));
                float2 tilt = n.xy / max(n.z, 0.2);
                return float2(c * tilt.x + s * tilt.y, -s * tilt.x + c * tilt.y);   // back to world axes
            }

            half4 frag(Varyings i) : SV_Target {
                float2 xz = i.positionWS.xz + _WorldOrigin.xz;
                float dist = distance(i.positionWS, _WorldSpaceCameraPos);
                float far = saturate(dist / _FarDistance);
                // three layers: the small ripples matter near, the large swell everywhere
                float2 tilt = Waves(xz, _Tile, float2(0.83, 0.56), _Speed, 0.0) * 0.6
                             + Waves(xz, _Tile * 0.37, float2(-0.35, 0.94), _Speed * 0.55, 0.65) * lerp(0.55, 0.2, far)
                             + Waves(xz, _Tile * 3.9, float2(0.97, -0.24), _Speed * 1.6, -0.4) * lerp(0.3, 0.35, far);
                tilt *= _Strength;
                half3 n = normalize(half3(tilt.x, 1, tilt.y));

                half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                Light sun = GetMainLight();
                // water body: dark, lighter where the waves face the sun and the viewer
                half facing = saturate(dot(n, sun.direction)) * saturate(dot(n, v));
                half3 body = lerp(_Deep.rgb, _Shallow.rgb, facing);
                // plan image: deep navy offshore -> turquoise shallows at the curved
                // Shenzhen shoreline; the Chunsun lake is teal with a deep centre
                float2 sz = xz - _ShenzhenOffset.xy;
                if (sz.x > 400.0 && sz.x < 5200.0 && sz.y > -2600.0 && sz.y < 600.0) {
                    float dCoast = WaterCoastY(sz.x) - sz.y;   // metres offshore
                    float shallow = 1.0 - smoothstep(40.0, 650.0, dCoast);
                    half3 turquoise = pow(half3(0.08, 0.55, 0.55), 2.2);
                    half3 navy = pow(half3(0.015, 0.22, 0.38), 2.2);
                    body = lerp(lerp(navy, turquoise, shallow), body, 0.45);
                    float foam = (1.0 - smoothstep(2.0, 14.0, abs(dCoast - 4.0))) * (0.5 + 0.5 * facing);
                    body += foam * 0.10;
                }
                float2 lq = (sz - float2(680, -1120)) / float2(430, 155);
                float lakeE = dot(lq, lq);
                if (lakeE < 1.6) {
                    half3 teal = pow(half3(0.05, 0.55, 0.58), 2.2);
                    half3 deepTeal = pow(half3(0.01, 0.28, 0.38), 2.2);
                    body = lerp(body, lerp(deepTeal, teal, smoothstep(0.05, 0.95, lakeE)), 0.75);
                }
                half3 c = PR_Reflective(body, half3(0.02, 0.02, 0.02), lerp(_Smooth, _SmoothFar, far), n, v, i.positionWS, 0.3, true, _FresnelMax);
                return half4(MixFog(c, i.fog), 1);
            }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert(Attributes v) : SV_POSITION { return TransformObjectToHClip(v.positionOS.xyz); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
