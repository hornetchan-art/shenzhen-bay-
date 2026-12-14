// Sea water (URP): wind waves from a tileable wave normal map (Resources/PeakRoad/pbr/sea_normal,
// made from a Phillips spectrum, hk-race/tools/unity_bake/ocean_normal.py) sampled three times at
// different scales, directions and drift speeds so it never visibly repeats, lit by URP's
// physically based lighting in the specular setup: water's 2 % reflectance head-on rising to a
// mirror at grazing angles (Fresnel) shows the sky and the surroundings from the reflection probe,
// the sun leaves a glitter path (HDR, so it blooms), and the water body is a dark green-blue that
// lightens where the waves face the sun. Far away the waves blur into a rougher surface, so the
// glitter widens towards the horizon as on a real sea instead of shimmering. World-space
// coordinates with the floating origin (_WorldOrigin), so no UVs are needed.
Shader "PeakRoad/Water" {
    Properties {
        [Normal][NoScaleOffset] _NormalMap ("Wave normal map", 2D) = "bump" {}
        _Deep ("Water colour", Color) = (0.025, 0.07, 0.08, 1)
        _Shallow ("Lit wave colour", Color) = (0.05, 0.13, 0.12, 1)
        _Tile ("Metres per wave tile", Float) = 64
        _Strength ("Wave strength", Float) = 0.7
        _Speed ("Wave drift (m/s)", Float) = 0.6
        _Smooth ("Smoothness near", Range(0, 1)) = 0.93
        _SmoothFar ("Smoothness far away", Range(0, 1)) = 0.72
        _FarDistance ("Distance of the far smoothness (m)", Float) = 900
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #define _SPECULAR_SETUP 1
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
        CBUFFER_START(UnityPerMaterial)
            half4 _Deep, _Shallow;
            float _Tile, _Strength, _Speed, _Smooth, _SmoothFar, _FarDistance;
        CBUFFER_END
        float4 _WorldOrigin;   // floating origin (PeakRoadGame)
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
                // three layers; the large swell matters more far away, the small ripples near
                float2 tilt = Waves(xz, _Tile, float2(0.83, 0.56), _Speed, 0.0) * 0.6
                             + Waves(xz, _Tile * 0.37, float2(-0.35, 0.94), _Speed * 0.55, 0.65) * lerp(0.55, 0.2, far)
                             + Waves(xz, _Tile * 3.9, float2(0.97, -0.24), _Speed * 1.6, -0.4) * lerp(0.25, 0.6, far);
                tilt *= _Strength;
                half3 n = normalize(half3(tilt.x, 1, tilt.y));

                half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                Light sun = GetMainLight();
                // water body: dark, lighter where the waves face the sun and the viewer
                half facing = saturate(dot(n, sun.direction)) * saturate(dot(n, v));
                SurfaceData s = (SurfaceData)0;
                s.albedo = lerp(_Deep.rgb, _Shallow.rgb, facing);
                s.specular = half3(0.02, 0.02, 0.02);
                s.smoothness = lerp(_Smooth, _SmoothFar, far);
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.alpha = 1;

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.positionCS = i.positionCS;
                inputData.normalWS = n;
                inputData.viewDirectionWS = v;
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                inputData.fogCoord = i.fog;
                inputData.bakedGI = SampleSH(n);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);
                half4 c = UniversalFragmentPBR(inputData, s);
                return half4(MixFog(c.rgb, i.fog), 1);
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
