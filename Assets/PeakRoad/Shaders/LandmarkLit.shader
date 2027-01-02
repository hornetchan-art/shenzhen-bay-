// Landmark towers (URP): textured / plain slots of IFC, Henderson inner,
// BOC, Ping An, C tower and the ICC/HKCEC/Elements frame parts. Same
// lighting family as the other PeakRoad shaders (PR_Lambert /
// PR_Reflective: main light + shadows, ambient, reflection probe, the
// player headlights as additional lights). At night the lit windows are
// a world-space pane grid (1.5 m panels, 3.8 m floors, ~20% of panes
// warm, inset inside the cell) instead of URP Lit emission of the whole
// facade texture, which lit frame and glass together as one yellow
// sheet (lan 2027-01-03). Plain frame/stone slots set _PaneGlow 0 and
// only take the faint _NightWash. The grid keys on true world metres
// (render position + _WorldOrigin) so the floating origin cannot make
// the panes swim, and fades to the average glow when a pane is
// sub-pixel, so distant towers do not shimmer.
Shader "PeakRoad/LandmarkLit" {
    Properties {
        _BaseMap ("Facade texture", 2D) = "white" {}
        [HideInInspector] _MainTex ("Main texture (alias)", 2D) = "white" {}
        _Color ("Colour (alias)", Color) = (1, 1, 1, 1)
        _BaseColor ("Base colour", Color) = (1, 1, 1, 1)
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        _PaneGlow ("Lit pane strength (0 = frame/stone)", Float) = 1
        _NightWash ("Night flood wash", Float) = 0.04
        _Panel ("Panel width (m)", Float) = 1.5
        _Floor ("Floor height (m)", Float) = 3.8
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull [_Cull]
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _Color, _BaseColor;
            half _Metallic, _Smoothness, _PaneGlow, _NightWash;
            float _Panel, _Floor, _Cull;
        CBUFFER_END
        float _PR_Night;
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
            struct Varyings {
                float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1; half3 normalWS : TEXCOORD2; half fog : TEXCOORD3;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 n = normalize(i.normalWS);
                if (dot(n, v) < 0) n = -n;   // double-sided sheets (BOC glass)
                half3 c;
                UNITY_BRANCH
                if (_Smoothness > 0.6) {
                    half3 f0 = lerp(half3(0.04, 0.04, 0.04), albedo, _Metallic);
                    c = PR_Reflective(albedo, f0, _Smoothness, n, v, i.positionWS, 0.45, false);
                } else {
                    c = PR_Lambert(albedo, i.positionWS, n);
                }
                if (_PR_Night > 0.01) {
                    // faint flood wash so the silhouette reads; the panes
                    // below carry the actual window light
                    c += albedo * _NightWash * _PR_Night;
                    if (_PaneGlow > 0.01) {
                        float3 wp = i.positionWS + _WorldOrigin.xyz;
                        half vertical = smoothstep(0.85, 0.55, abs(n.y));
                        float2 nGround = normalize(n.xz + float2(1e-5, 0));
                        float2 along = float2(-nGround.y, nGround.x);
                        float2 cell = float2(dot(wp.xz, along) / _Panel, wp.y / _Floor);
                        float2 fw = fwidth(cell);
                        half detail = saturate((1.0 / max(max(fw.x, fw.y), 1e-4) - 1.5) * 0.5);
                        float2 id = floor(cell);
                        float4 r = PR_Hash42(id + 0.5);
                        float2 sub = frac(cell);
                        half pane = step(0.08, sub.x) * step(sub.x, 0.92)
                                  * step(0.10, sub.y) * step(sub.y, 0.90);
                        // glass reads darker / bluer than white frame and
                        // crown: keep the panes off the near-white parts
                        half lum = dot(albedo, half3(0.299, 0.587, 0.114));
                        half glassy = saturate(0.30 + 0.70 * max(smoothstep(0.80, 0.35, lum),
                                                                 saturate((albedo.b - albedo.r) * 2.5 + 0.25)));
                        half lit = step(r.w, 0.20) * (0.55 + 0.75 * r.z);
                        half glow = lerp(0.20 * 0.85, lit * pane, detail);
                        half3 warm = lerp(half3(1.0, 0.62, 0.28), half3(1.0, 0.85, 0.58), r.x);
                        c += warm * glow * glassy * vertical * _PaneGlow * 0.85 * _PR_Night;
                    }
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
            struct VaryingsShadow { float4 positionCS : SV_POSITION; };
            VaryingsShadow vert(Attributes v) {
                VaryingsShadow o;
                o.positionCS = PR_ShadowPositionCS(TransformObjectToWorld(v.positionOS.xyz),
                                                   TransformObjectToWorldNormal(v.normalOS));
                return o;
            }
            half4 frag(VaryingsShadow i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct VaryingsDepth { float4 positionCS : SV_POSITION; };
            VaryingsDepth vert(Attributes v) {
                VaryingsDepth o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half4 frag(VaryingsDepth i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
