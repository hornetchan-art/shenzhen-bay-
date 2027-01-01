// Building facades (URP): one texture array of facade photos and facades made after photos
// (hk-race/tools/unity_bake/facades.py: Shenzhen and Hong Kong residential blocks, urban villages,
// ribbon windows, CC0 office towers, glass curtain walls, shop fronts, roofs) with a smoothness
// array, so every building of a city chunk is one mesh and one draw call whatever its facade.
// Per vertex: TEXCOORD0 facade coordinates in tiles, TEXCOORD1 the building centre (x, z) for the
// photomesh cross-fade, TEXCOORD2.x the slice, COLOR a tint (x 2, linear: Hong Kong's measured
// wall colours over the slice's own mean colour). Matte parts (tiles, concrete) are diffuse;
// glass and glazed parts get Fresnel reflections of the sky and the surroundings from the
// reflection probe and the sun's highlight (PR_Reflective). With PR_FADE the building dithers into
// its photomesh model between _Near and _PR_PhotoFar, as PeakRoad/BuildingNear.
Shader "PeakRoad/Facade" {
    Properties {
        [NoScaleOffset] _Colors ("Facades", 2DArray) = "" {}
        [NoScaleOffset] _Masks ("Smoothness", 2DArray) = "" {}
        _Albedo ("Albedo scale", Float) = 0.85
        _Near ("Photomesh from (m)", Float) = 190
        _Band ("Cross-fade half width (m)", Float) = 25
        _Fade ("Has a photomesh model", Float) = 0
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #pragma require 2darray
        #include "PeakRoadURP.hlsl"
        TEXTURE2D_ARRAY(_Colors); SAMPLER(sampler_Colors);
        TEXTURE2D_ARRAY(_Masks); SAMPLER(sampler_Masks);
        CBUFFER_START(UnityPerMaterial)
            float _Albedo, _Near, _Band, _Fade;
        CBUFFER_END
        float _PR_PhotoFar;
        float _PR_Night;   // 0 day, 1 dusk: window/shop emissive in the same draw
        struct Attributes {
            float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0;
            float2 centre : TEXCOORD1; float2 slice : TEXCOORD2; half4 color : COLOR;
        };

        float FacadePhoto(inout float3 positionOS, float2 centre) {
        #if defined(PR_FADE)
            float3 c = TransformObjectToWorld(float3(centre.x, 0, centre.y));
            float d = distance(c.xz, _WorldSpaceCameraPos.xz);
            float f = saturate((d - _Near + _Band) / (2 * _Band)) * saturate((_PR_PhotoFar + _Band - d) / (2 * _Band)) * _Fade;
            if (f >= 0.999) positionOS = float3(centre.x, 0, centre.y);    // the whole building collapses
            return f;
        #else
            return 0;
        #endif
        }
        void FacadeClip(float photo, float2 pixel) {
        #if defined(PR_FADE)
            clip(PR_Dither(pixel) - photo);
        #endif
        }
        ENDHLSL

        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_local _ PR_FADE
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            struct Varyings {
                float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2; half3 tint : TEXCOORD3; float slice : TEXCOORD4;
                float photo : TEXCOORD5; half fog : TEXCOORD6; float2 centre : TEXCOORD7;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                float3 pos = v.positionOS.xyz;
                o.photo = FacadePhoto(pos, v.centre);
                VertexPositionInputs p = GetVertexPositionInputs(pos);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                o.tint = v.color.rgb * 2 * _Albedo;
                o.slice = floor(v.slice.x + 0.5); o.centre = v.centre;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                FacadeClip(i.photo, i.positionCS.xy);
                half3 raw = SAMPLE_TEXTURE2D_ARRAY(_Colors, sampler_Colors, i.uv, i.slice).rgb;
                half3 albedo = raw * i.tint;
                half gloss = SAMPLE_TEXTURE2D_ARRAY(_Masks, sampler_Masks, i.uv, i.slice).r;
                half3 n = normalize(i.normalWS);
                half3 c;
                UNITY_BRANCH
                if (gloss < 0.35) c = PR_Lambert(albedo, i.positionWS, n);                 // tiles, paint, concrete
                else {                                                                     // glass, glazed tiles, metal
                    half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                    half glass = saturate((gloss - 0.5) * 2.5);
                    c = PR_Reflective(albedo, lerp(0.04, 0.09, glass).xxx, gloss, n, v, i.positionWS, 0.4, false);
                }
                if (_PR_Night > 0.01) {
                    // Lit windows, redone (lan 2027-01-01 "窗灯不行"): see
                    // FacadeVertexColor. Per-building seed from the centre,
                    // pane inset with dark frame, 24% lit, brightness
                    // capped at 1.0 skewed dim, warm-dominant, walls only,
                    // sub-pixel panes fade to the average glow.
                    float seed = dot(i.centre, float2(0.371, 0.733));
                    float2 g = i.uv * float2(28, 20) + i.slice * 31.7 + seed;
                    float2 cell = floor(g) - 512.0 * floor(floor(g) / 512.0);   // wrap (no mod() in HLSL): hash frac() dies at world-scale coords
                    float2 sub = frac(g);
                    float h1 = frac((cell.x * 0.1031 + cell.y * 0.1030) * (cell.x * 0.1031 + cell.y * 0.1030 + 33.33));
                    float h2 = frac((cell.x * 0.1137 + cell.y * 0.0973) * (cell.x * 0.1137 + cell.y * 0.0973 + 21.17));
                    float h3 = frac((cell.x * 0.1271 + cell.y * 0.3117) * (cell.x * 0.1271 + cell.y * 0.3117 + 13.73));
                    float h4 = frac((cell.x * 0.2695 + cell.y * 0.1833) * (cell.x * 0.2695 + cell.y * 0.1833 + 27.91));
                    half lum = dot(raw, half3(0.299, 0.587, 0.114));
                    half win = step(0.55, gloss) * (1.0 - smoothstep(0.18, 0.40, lum));
                    half wall = step(abs(n.y), 0.6);
                    half pane = smoothstep(0.14, 0.24, sub.x) * (1.0 - smoothstep(0.80, 0.90, sub.x))
                              * smoothstep(0.18, 0.30, sub.y) * (1.0 - smoothstep(0.82, 0.92, sub.y));
                    half curtain = step(sub.x, 0.30 + 0.70 * h4);
                    half lit = step(h1, 0.24) * pane * curtain;
                    half bright = 0.25 + 0.75 * h2 * h2;
                    half3 tint = lerp(half3(1.0, 0.66, 0.34), half3(0.92, 0.94, 1.0), step(0.85, h3));
                    half3 emis = tint * lit * bright;
                    float fw = max(fwidth(g.x), fwidth(g.y));
                    half fade = smoothstep(0.35, 1.2, fw);
                    emis = lerp(emis, half3(1.0, 0.70, 0.40) * 0.11, fade);
                    c += albedo * half3(0.10, 0.12, 0.18) * _PR_Night;   // moonlit fill: silhouette reads at night
                    c += emis * win * wall * 1.5 * _PR_Night;
                    // ground-floor shopfront slice (22): saturated sign colours glow
                    half sat = max(raw.r, max(raw.g, raw.b)) - min(raw.r, min(raw.g, raw.b));
                    half shop = step(21.5, i.slice) * step(i.slice, 22.5);
                    c += raw * shop * smoothstep(0.18, 0.45, sat) * 1.8 * _PR_Night;
                }
                return half4(MixFog(c, i.fog), 1);
            }
            ENDHLSL
        }

        Pass {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ PR_FADE
            struct VaryingsShadow { float4 positionCS : SV_POSITION; float photo : TEXCOORD0; };
            VaryingsShadow vert(Attributes v) {
                VaryingsShadow o;
                float3 pos = v.positionOS.xyz;
                o.photo = FacadePhoto(pos, v.centre);
                o.positionCS = PR_ShadowPositionCS(TransformObjectToWorld(pos), TransformObjectToWorldNormal(v.normalOS));
                return o;
            }
            half4 frag(VaryingsShadow i) : SV_Target { FacadeClip(i.photo, i.positionCS.xy); return 0; }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ PR_FADE
            struct VaryingsDepth { float4 positionCS : SV_POSITION; float photo : TEXCOORD0; };
            VaryingsDepth vert(Attributes v) {
                VaryingsDepth o;
                float3 pos = v.positionOS.xyz;
                o.photo = FacadePhoto(pos, v.centre);
                o.positionCS = TransformObjectToHClip(pos);
                return o;
            }
            half4 frag(VaryingsDepth i) : SV_Target { FacadeClip(i.photo, i.positionCS.xy); return 0; }
            ENDHLSL
        }
    }
}
