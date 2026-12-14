// Glass curtain walls (URP) for the office towers - Hong Kong's glass buildings and lan's tall
// Shenzhen towers - instead of a photo texture: aluminium mullions every _Panel metres, a spandrel
// band at each floor slab every _Floor metres, and coated glass whose panels each sit at a
// slightly different angle (the broken-up reflections of a real curtain wall), with blinds and a
// dark interior behind it. Lit by URP's physically based lighting in the specular setup: the sky
// and the surroundings from the reflection probe (Fresnel: mirror-like at grazing angles), the
// sun's highlight, shadows, fog. Facade coordinates come from the object-space position and the
// face normal (from screen-space derivatives), so no UVs or tangents are needed (lan's walls share
// their corner vertices, so their vertex normals are bent) and the pattern stays put under the
// floating origin. The vertex colour (the measured facade colour in Hong Kong, a tint in lan's
// city) tints the glass; faces pointing up (lan's roofs) are diffuse in the vertex colour.
// Lines are box-filtered over the pixel (PR_PulseTrain) and the per-panel variation fades out
// with distance, so the far towers do not shimmer. With PR_FADE the building dithers into its
// photomesh model between _Near and _PR_PhotoFar, as PeakRoad/BuildingNear.
Shader "PeakRoad/GlassFacade" {
    Properties {
        _GlassTint ("Glass reflection tint", Color) = (0.62, 0.76, 0.95, 1)
        _TintFromColour ("Tint from the vertex colour", Range(0, 1)) = 0.45
        _Reflectance ("Glass reflectance head-on", Range(0, 1)) = 0.2
        _Interior ("Interior behind the glass", Color) = (0.03, 0.045, 0.06, 1)
        _Frame ("Mullion colour", Color) = (0.5, 0.53, 0.56, 1)
        _Panel ("Panel width (m)", Float) = 1.5
        _Floor ("Floor height (m)", Float) = 3.8
        _Mullion ("Mullion width (m)", Float) = 0.08
        _Spandrel ("Spandrel band height (m)", Float) = 0.95
        _Wobble ("Panel tilt (radians)", Float) = 0.014
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _Near ("Photomesh from (m)", Float) = 190
        _Band ("Cross-fade half width (m)", Float) = 25
        _Fade ("Has a photomesh model", Float) = 0
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull [_Cull]
        HLSLINCLUDE
        #define _SPECULAR_SETUP 1
        #include "PeakRoadURP.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _GlassTint, _Interior, _Frame;
            half _TintFromColour, _Reflectance;
            float _Panel, _Floor, _Mullion, _Spandrel, _Wobble, _Cull, _Near, _Band, _Fade;
        CBUFFER_END
        float _PR_PhotoFar;
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 centre : TEXCOORD1; half4 color : COLOR; };

        // as PeakRoad/BuildingNear: how far the building is into its photomesh range (1: collapsed)
        float GlassPhoto(inout float3 positionOS, float2 centre) {
        #if defined(PR_FADE)
            float3 c = TransformObjectToWorld(float3(centre.x, 0, centre.y));
            float d = distance(c.xz, _WorldSpaceCameraPos.xz);
            float f = saturate((d - _Near + _Band) / (2 * _Band)) * saturate((_PR_PhotoFar + _Band - d) / (2 * _Band)) * _Fade;
            if (f >= 0.999) positionOS = float3(centre.x, 0, centre.y);
            return f;
        #else
            return 0;
        #endif
        }
        void GlassClip(float photo, float2 pixel) {
        #if defined(PR_FADE)
            clip(PR_Dither(pixel) - photo);
        #endif
        }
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
            #pragma multi_compile_local _ PR_FADE
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            struct Varyings {
                float4 positionCS : SV_POSITION; float3 positionOS : TEXCOORD0; float3 positionWS : TEXCOORD1;
                half4 color : COLOR; float photo : TEXCOORD2; half fog : TEXCOORD3;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                float3 pos = v.positionOS.xyz;
                o.photo = GlassPhoto(pos, v.centre);
                VertexPositionInputs p = GetVertexPositionInputs(pos);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS; o.positionOS = pos;
                o.color = half4(PR_VertexColor(v.color.rgb), 1);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target {
                GlassClip(i.photo, i.positionCS.xy);
                // the face's own normal, towards the camera
                float3 nOS = normalize(cross(ddy(i.positionOS), ddx(i.positionOS)));
                float3 camOS = TransformWorldToObject(_WorldSpaceCameraPos);
                nOS = dot(nOS, camOS - i.positionOS) < 0 ? -nOS : nOS;
                // facade coordinates in panels (x, along the wall) and floors (y)
                float2 along = normalize(float2(-nOS.z, nOS.x) + float2(1e-5, 0));
                float2 cell = float2(dot(i.positionOS.xz, along) / _Panel, i.positionOS.y / _Floor);
                float2 fw = fwidth(cell);
                bool roof = abs(nOS.y) > 0.7;

                half3 nRoofWS = TransformObjectToWorldNormal(nOS);
                if (roof) {
                    half3 c = PR_Lambert(i.color.rgb, i.positionWS, normalize(nRoofWS));
                    return half4(MixFog(c, i.fog), 1);
                }

                // frame: vertical mullions, a transom at each slab and at the top of the spandrel
                float mx = _Mullion / _Panel, my = _Mullion / _Floor, sp = _Spandrel / _Floor;
                half mullion = PR_PulseTrain(cell.x + 0.5 * mx, mx, fw.x);
                half horz = max(PR_PulseTrain(cell.y + 0.5 * my, my, fw.y), PR_PulseTrain(cell.y - sp + 0.5 * my, my, fw.y));
                half frame = 1 - (1 - mullion) * (1 - horz);
                half spandrel = PR_PulseTrain(cell.y, sp, fw.y) * (1 - frame);
                half vision = saturate(1 - frame - spandrel);

                // per panel and per floor: tilt, interior brightness, blinds - fading out once a
                // panel is under ~3 pixels
                float2 id = floor(cell);
                float4 r = PR_Hash42(id + 0.5);
                float4 rf = PR_Hash42(float2(id.y * 1.37 + 0.5, 91.7));
                half detail = saturate((1 / max(max(fw.x, fw.y), 1e-4) - 1.5) * 0.5);
                float3 tOS = float3(along.x, 0, along.y);
                float3 nPanel = normalize(nOS + (tOS * (r.x - 0.5) + float3(0, 1, 0) * (r.y - 0.5)) * (2 * _Wobble * detail));
                half3 interior = _Interior.rgb * lerp(1, lerp(0.55, 1.7, r.z) * lerp(0.75, 1.3, rf.x), detail);
                float fy = frac(cell.y);
                half blinds = (r.w > 0.55 ? step(lerp(0.95, 0.45, rf.y), fy) : 0) * detail;   // lowered from the ceiling
                interior = lerp(interior, half3(0.16, 0.16, 0.15), blinds * 0.8);

                half3 vc = i.color.rgb;
                half3 hue = vc / max(max(vc.r, vc.g), max(vc.b, 0.001));
                half3 tint = lerp(_GlassTint.rgb, hue, _TintFromColour);
                half3 specGlass = tint * _Reflectance;

                SurfaceData s = (SurfaceData)0;
                s.albedo = frame * _Frame.rgb * 0.12 + spandrel * interior * 0.5 + vision * interior;
                s.specular = frame * _Frame.rgb + spandrel * specGlass * 1.2 + vision * specGlass;
                s.smoothness = frame * 0.55 + spandrel * 0.9 + vision * 0.965;
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.alpha = 1;

                half3 n = normalize(TransformObjectToWorldNormal(lerp(nPanel, nOS, frame)));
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
            #pragma multi_compile_local _ PR_FADE
            struct VaryingsShadow { float4 positionCS : SV_POSITION; float photo : TEXCOORD0; };
            VaryingsShadow vert(Attributes v) {
                VaryingsShadow o;
                float3 pos = v.positionOS.xyz;
                o.photo = GlassPhoto(pos, v.centre);
                o.positionCS = PR_ShadowPositionCS(TransformObjectToWorld(pos), TransformObjectToWorldNormal(v.normalOS));
                return o;
            }
            half4 frag(VaryingsShadow i) : SV_Target { GlassClip(i.photo, i.positionCS.xy); return 0; }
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
                o.photo = GlassPhoto(pos, v.centre);
                o.positionCS = TransformObjectToHClip(pos);
                return o;
            }
            half4 frag(VaryingsDepth i) : SV_Target { GlassClip(i.photo, i.positionCS.xy); return 0; }
            ENDHLSL
        }
    }
}
