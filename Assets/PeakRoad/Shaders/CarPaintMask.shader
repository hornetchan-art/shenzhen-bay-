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
        _Tint ("Tint (wheel materials)", Color) = (1, 1, 1, 1)
        _AlphaClip ("Alpha clip (tyre alpha texture)", Range(0, 1)) = 0
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.5
        _WheelAngle ("Wheel angle", Float) = 0
        _WheelPart ("Wheel part 0 body 1 front 2 rear", Float) = 0
        _AxleF ("Front axle z (m, front +z)", Float) = 1.4
        _AxleR ("Rear axle z (m, rear -z)", Float) = 1.45
        _HubY ("Hub height (m)", Float) = 0.36
        _UnitScale ("Mesh local units per metre", Float) = 100
        _ZUp ("Mesh stored Z-up", Float) = 0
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
            half4 _Tint;
            half _AlphaClip, _Cutoff;
            float _WheelAngle, _WheelPart, _AxleF, _AxleR, _HubY, _UnitScale, _ZUp;
        CBUFFER_END
        // Rolling wheels (lan 2026-12-27 "对手车和我的轮子也要转"): wheel
        // faces were split offline into wheelspin_f_*/wheelspin_r_* material
        // submeshes (build_wheelspin.py, e6 taxi pattern); those materials
        // carry _WheelPart 1/2 and rotate their vertices about the measured
        // axle in the vertex shader. Geometry is baked Unity frame (x width,
        // y up, z length, front +z, cm), so _UnitScale is 100 or 1 from the
        // imported bounds - it cannot change the axis. _WheelAngle is set
        // per frame from speed / hub radius (player PeakRoadGame, rival
        // Traffic). Body submesh (_WheelPart 0) is untouched.
        void RotateWheel(inout float3 pos, inout float3 nrm) {
            if (_WheelPart < 0.5) return;
            float axleZ = (_WheelPart < 1.5 ? _AxleF : -_AxleR) * _UnitScale;
            float h = _HubY * _UnitScale;
            float sn = sin(_WheelAngle), cs = cos(_WheelAngle);
            // U8 mesh is stored Z-up (y length, -z height) behind a 90 degree node: work in the car frame
            bool zUp = _ZUp > 0.5;
            if (zUp) { pos = float3(pos.x, -pos.z, pos.y); nrm = float3(nrm.x, -nrm.z, nrm.y); }
            float2 d = float2(pos.y - h, pos.z - axleZ);
            // arch faces caught in the wheel split lie outside the tyre: leave them still
            if (zUp && length(d) > h * 1.04) { pos = float3(pos.x, pos.z, -pos.y); nrm = float3(nrm.x, nrm.z, -nrm.y); return; }
            pos.y = h + d.x * cs - d.y * sn;
            pos.z = axleZ + d.x * sn + d.y * cs;
            float2 nd = float2(nrm.y, nrm.z);
            nrm.y = nd.x * cs - nd.y * sn;
            nrm.z = nd.x * sn + nd.y * cs;
            if (zUp) { pos = float3(pos.x, pos.z, -pos.y); nrm = float3(nrm.x, nrm.z, -nrm.y); }
        }
        float _PR_Night;   // 1 at night: head/tail lamps lit (lan 2027-01-02)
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
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; half fog : TEXCOORD2; float2 uv : TEXCOORD3; float3 localM : TEXCOORD4; };
            Varyings vert(Attributes v) {
                Varyings o;
                float3 pos = v.positionOS.xyz; float3 nrm = v.normalOS;
                // car-frame position in metres (front +z) for the night
                // lamp zones; taken before the wheel rotation
                float3 lp = pos / max(_UnitScale, 0.001);
                o.localM = _ZUp > 0.5 ? float3(lp.x, -lp.z, lp.y) : lp;
                RotateWheel(pos, nrm);
                VertexPositionInputs p = GetVertexPositionInputs(pos);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(nrm);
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

                half4 tex4 = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                if (_AlphaClip > 0.5h) clip(tex4.a - _Cutoff);
                half3 tex = tex4.rgb * _Tint.rgb;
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
                half mf = max(max(mask, accentMask), step(0.5h, (half)_WheelPart));
                s.metallic = lerp(0.15h, _Metallic, mf);
                s.smoothness = lerp(0.65h, _Smoothness, mf);
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.alpha = 1;
                s.clearCoatMask = _ClearCoatMask * lerp(0.35h, 1.0h, max(mask, accentMask));
                s.clearCoatSmoothness = _ClearCoatSmoothness;
                // night lamps (lan 2027-01-02: 车头车尾灯夜间行驶亮灯):
                // the lamps are baked into the texture with no slot of
                // their own, so light them by place + colour: front
                // corners bright near-neutral texels = head lamp/DRL,
                // rear corners saturated red = tail lamp. The paint mask
                // gates it (white/red paint never glows), wheels are out,
                // the centre (plate/grille) is out. _UnitScale/_ZUp are
                // set on the body material by CarChoice/Traffic.
                if (_PR_Night > 0.01 && _WheelPart < 0.5) {
                    float3 lp = i.localM;
                    half side = smoothstep(0.32h, 0.48h, (half)abs(lp.x));
                    half hgt = smoothstep(0.30h, 0.45h, (half)lp.y) * (1.0h - smoothstep(1.05h, 1.25h, (half)lp.y));
                    half notPaint = 1.0h - saturate(maskTex) * (1.0h - saturate(_AutoMask));
                    half headZone = smoothstep(1.45h, 1.75h, (half)lp.z) * side * hgt * notPaint;
                    half tailZone = smoothstep(1.45h, 1.75h, (half)-lp.z) * side * hgt * notPaint;
                    half headTex = smoothstep(0.28h, 0.55h, lum0) * (1.0h - smoothstep(0.30h, 0.50h, sat));
                    half tailTex = smoothstep(0.18h, 0.35h, tex.r)
                                 * smoothstep(1.6h, 2.4h, tex.r / max(max(tex.g, tex.b), 0.001h));
                    s.emission = half3(1.0h, 0.92h, 0.78h) * headZone * headTex * 2.4h * _PR_Night
                               + half3(1.0h, 0.05h, 0.06h) * tailZone * tailTex * 1.8h * _PR_Night;
                }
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
                float3 pos = v.positionOS.xyz; float3 nrm = v.normalOS;
                RotateWheel(pos, nrm);
                return PR_ShadowPositionCS(TransformObjectToWorld(pos), TransformObjectToWorldNormal(nrm));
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
            float4 vert(Attributes v) : SV_POSITION {
                float3 pos = v.positionOS.xyz; float3 nrm = v.normalOS;
                RotateWheel(pos, nrm);
                return TransformObjectToHClip(pos);
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
