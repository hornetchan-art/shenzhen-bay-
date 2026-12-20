// BaySpeed own-car paint (URP): the Hunyuan 4K base-colour map plus a paint mask
// (Resources/<car>_paintmask, generated from the texture's paint hue/value; the acid
// car's mask was render-verified 2026-12-18). Only mask texels are recoloured, to
// _PaintColor scaled by the texel's luminance over the paint's mean luminance
// (_PaintLum, per car), so shading/AO in the baked texture survives and glass, DRL,
// tail lights and wheels keep their colours -- tinting the whole map would dye them.
// _PaintAmount 0 = original baked paint (menu swatch 0), 1 = full recolour; the menu
// swatches (CarPaint.Colors) set any colour. Clear coat + metallic base as CarPaint.
Shader "PeakRoad/CarPaintMask" {
    Properties {
        [MainTexture] _BaseMap ("Base colour", 2D) = "white" {}
        _PaintMask ("Paint mask", 2D) = "black" {}
        [MainColor] _PaintColor ("Paint colour", Color) = (0.68, 0.04, 0.05, 1)
        _PaintAmount ("Recolour amount", Range(0, 1)) = 0
        _PaintLum ("Paint mean luminance", Float) = 0.4
        _AccentColor ("Accent colour (mask G channel)", Color) = (0.62, 0.85, 0.08, 1)
        _AccentAmount ("Accent recolour amount", Range(0, 1)) = 0
        _AutoMask ("Auto paint mask (imported cars: 1 texel rule, 2 main colour only)", Range(0, 2)) = 0
        _MainColor ("Texture main colour (imported cars)", Color) = (1, 1, 1, 1)
        _Metallic ("Base coat metalness", Range(0, 1)) = 0.55
        _Smoothness ("Base coat smoothness", Range(0, 1)) = 0.6
        _ClearCoatMask ("Clear coat", Range(0, 1)) = 1
        _ClearCoatSmoothness ("Clear coat smoothness", Range(0, 1)) = 0.96
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #define _CLEARCOAT 1
        #include "PeakRoadURP.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _PaintColor, _MainColor, _AccentColor;
            half _Metallic, _Smoothness, _ClearCoatMask, _ClearCoatSmoothness;
            half _PaintAmount, _PaintLum, _AutoMask, _AccentAmount;
        CBUFFER_END
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_PaintMask); SAMPLER(sampler_PaintMask);
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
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
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; half fog : TEXCOORD2; float2 uv : TEXCOORD3; };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.fog = ComputeFogFactor(p.positionCS.z); o.uv = v.uv;
                return o;
            }
            half4 frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target {
                half3 n = normalize(i.normalWS);
                n = IS_FRONT_VFACE(face, n, -n);
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.positionCS = i.positionCS;
                inputData.normalWS = n;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                inputData.fogCoord = i.fog;
                inputData.bakedGI = SampleSH(n);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb;
                half2 maskRG = SAMPLE_TEXTURE2D(_PaintMask, sampler_PaintMask, i.uv).rg;
                half maskTex = maskRG.r;
                // imported cars have no paint mask: derive one from the texel -
                // bright near-neutral (white/silver paint) or saturated (coloured
                // paint) counts, dark trim/glass/tyres stay untouched
                half mx = max(tex.r, max(tex.g, tex.b)), mn = min(tex.r, min(tex.g, tex.b));
                half sat = (mx - mn) / max(mx, 0.001h);
                half lum0 = dot(tex, half3(0.3333h, 0.3333h, 0.3333h));
                half autoMask = max(smoothstep(0.30h, 0.48h, lum0) * (1.0h - smoothstep(0.25h, 0.45h, sat)),
                                    smoothstep(0.35h, 0.55h, sat) * smoothstep(0.06h, 0.15h, lum0));
                // main-colour-only mode (lan, 2026-12-19): only texels near the
                // texture's dominant colour recolour - livery stripes, decals,
                // lights and trim keep their colours. Chromaticity distance, so
                // baked shading of the same paint still counts.
                half3 chroma = tex / max(lum0, 0.001h);
                half mainLum = max(dot(_MainColor.rgb, half3(0.3333h, 0.3333h, 0.3333h)), 0.001h);
                half3 mainChroma = _MainColor.rgb / mainLum;
                half dist = length(chroma - mainChroma);
                half mainMask = (1.0h - smoothstep(0.16h, 0.34h, dist))
                              * smoothstep(0.15h, 0.32h, lum0 / mainLum);
                half derived = _AutoMask > 1.5h ? mainMask : autoMask;
                half mask = lerp(maskTex, derived, saturate(_AutoMask)) * _PaintAmount;
                half lum = dot(tex, half3(0.3333h, 0.3333h, 0.3333h));
                half3 paint = _PaintColor.rgb * clamp(lum / max(_PaintLum, 0.05h), 0.30h, 1.30h);
                // livery accent (U9X race car): mask G = acid stripes/decals,
                // recoloured as a pair with the body colour by CarPaint schemes;
                // _AccentAmount stays 0 for every other car (grayscale masks)
                half accentMask = maskRG.g * _AccentAmount * _PaintAmount * (1.0h - saturate(_AutoMask));
                half3 accent = _AccentColor.rgb * (0.55h + lum);
                SurfaceData s = (SurfaceData)0;
                s.albedo = lerp(lerp(tex, paint, mask), accent, accentMask);
                s.metallic = lerp(0.15h, _Metallic, max(mask, accentMask));
                s.smoothness = lerp(0.65h, _Smoothness, max(mask, accentMask));
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.alpha = 1;
                s.clearCoatMask = _ClearCoatMask * lerp(0.35h, 1.0h, max(mask, accentMask));
                s.clearCoatSmoothness = _ClearCoatSmoothness;
                half4 c = UniversalFragmentPBR(inputData, s);
                return half4(MixFog(c.rgb, i.fog), 1);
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
            float4 vert(Attributes v) : SV_POSITION {
                return PR_ShadowPositionCS(TransformObjectToWorld(v.positionOS.xyz), TransformObjectToWorldNormal(v.normalOS));
            }
            half4 frag() : SV_Target { return 0; }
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
