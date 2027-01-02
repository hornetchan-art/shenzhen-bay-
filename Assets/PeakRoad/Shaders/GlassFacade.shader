// Not used at the moment (the buildings use the facade texture array, PeakRoad/Facade); kept for
// later, available as Urp.GlassFacade(fade).
// Glass curtain walls (URP) for the office towers - Hong Kong's glass buildings and lan's tall
// Shenzhen towers - instead of a photo texture: aluminium mullions every _Panel metres, a spandrel
// band at each floor slab every _Floor metres, and reflective coated glass whose panels each sit
// at a slightly different angle (the broken-up reflections of a real curtain wall), with a dark
// interior behind it. Lit with PR_Reflective: the sky and the surroundings from the reflection
// probe (Fresnel: mirror-like at grazing angles, never darker than the sky light allows), the
// sun's highlight and shadows, fog. Facade coordinates come from the object-space position and the
// face normal (from screen-space derivatives), so no UVs or tangents are needed (lan's walls share
// their corner vertices, so their vertex normals are bent) and the pattern stays put under the
// floating origin. The vertex colour (the measured facade colour in Hong Kong, a tint in lan's
// city) tints the glass; faces pointing up (lan's roofs) are diffuse in the vertex colour.
// Lines are box-filtered over the pixel (PR_PulseTrain) and the per-panel variation fades out
// with distance, so the far towers do not shimmer. With PR_FADE the building dithers into its
// photomesh model between _Near and _PR_PhotoFar, as PeakRoad/BuildingNear.
Shader "PeakRoad/GlassFacade" {
    Properties {
        _GlassTint ("Glass reflection tint", Color) = (0.55, 0.72, 0.98, 1)
        _TintFromColour ("Tint from the vertex colour", Range(0, 1)) = 0.45
        _Reflectance ("Glass reflectance head-on", Range(0, 1)) = 0.38
        _Interior ("Interior behind the glass", Color) = (0.04, 0.055, 0.075, 1)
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
        _ZUp ("Mesh local space is Z-up (FBX landmarks)", Float) = 0
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull [_Cull]
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _GlassTint, _Interior, _Frame;
            half _TintFromColour, _Reflectance;
            float _Panel, _Floor, _Mullion, _Spandrel, _Wobble, _Cull, _Near, _Band, _Fade, _ZUp;
        CBUFFER_END
        float _PR_PhotoFar;
        float _PR_Night;   // landmark curtain walls light up at night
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
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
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
                // facade coordinates in panels (x, along the wall) and floors (y).
                // _ZUp: the ICC/HKCEC/Elements FBX meshes are Z-up in local
                // space (raw vertices: height on z, the node rotation stands
                // them up), so height is positionOS.z and the ground plane
                // is xy - reading y as height misjudged the north/south
                // main facades as roofs and turned the east/west grid 90
                // degrees (fix149). Procedural Y-up walls keep _ZUp = 0.
                bool zUp = _ZUp > 0.5;
                float2 groundPos = zUp ? i.positionOS.xy : i.positionOS.xz;
                float2 nGround = zUp ? nOS.xy : nOS.xz;
                float heightOS = zUp ? i.positionOS.z : i.positionOS.y;
                float nUp = zUp ? nOS.z : nOS.y;
                float2 along = normalize(float2(-nGround.y, nGround.x) + float2(1e-5, 0));
                float2 cell = float2(dot(groundPos, along) / _Panel, heightOS / _Floor);
                float2 fw = fwidth(cell);
                bool roof = abs(nUp) > 0.7;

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

                // per panel and per floor: tilt and interior brightness, fading out once a panel is
                // under ~3 pixels
                float2 id = floor(cell);
                float4 r = PR_Hash42(id + 0.5);
                float4 rf = PR_Hash42(float2(id.y * 1.37 + 0.5, 91.7));
                half detail = saturate((1 / max(max(fw.x, fw.y), 1e-4) - 1.5) * 0.5);
                float3 tOS = zUp ? float3(along.x, along.y, 0) : float3(along.x, 0, along.y);
                float3 upOS = zUp ? float3(0, 0, 1) : float3(0, 1, 0);
                float3 nPanel = normalize(nOS + (tOS * (r.x - 0.5) + upOS * (r.y - 0.5)) * (2 * _Wobble * detail));
                half3 interior = _Interior.rgb * lerp(1, lerp(0.75, 1.35, r.z) * lerp(0.85, 1.15, rf.x), detail);

                half3 vc = i.color.rgb;
                half3 hue = vc / max(max(vc.r, vc.g), max(vc.b, 0.001));
                half3 tint = lerp(_GlassTint.rgb, hue, _TintFromColour);
                half3 specGlass = tint * _Reflectance;

                // one lighting evaluation with the parts' surfaces blended by their coverage
                half3 albedo = frame * _Frame.rgb * 0.12 + spandrel * interior * 0.5 + vision * interior;
                half3 f0 = frame * _Frame.rgb + spandrel * specGlass * 1.1 + vision * specGlass;
                half gloss = frame * 0.55 + spandrel * 0.9 + vision * 0.965;
                half3 n = normalize(TransformObjectToWorldNormal(lerp(nPanel, nOS, frame)));
                half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 c = PR_Reflective(albedo, f0, gloss, n, v, i.positionWS, 0.45, false);
                // night (lan 2027-01-02: 地标建筑夜间发光): ~28% of the
                // vision panels lit warm, per-panel brightness, fading to
                // the average glow when panels go sub-pixel; frame/spandrel
                // keep a faint floodlit wash so the tower reads whole
                half lit = step(r.w, 0.28) * (0.55 + 0.7 * r.z);
                half glow = lerp(0.28 * 0.9, lit, detail);
                c += half3(1.0, 0.78, 0.50) * vision * glow * 0.85 * _PR_Night;
                c += tint * (frame + spandrel) * 0.10 * _PR_Night;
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
