// Facade texture x vertex colour, diffuse lit, two-sided (URP). Also used for lane markings
// (white texture, colour from the vertices).
Shader "ShenzhenBay/FacadeVertexColor" {
    Properties { _MainTex ("Facade", 2D) = "white" {} }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off
        HLSLINCLUDE
        #include "Assets/PeakRoad/Shaders/PeakRoadURP.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
        CBUFFER_END
        float _PR_Night;
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; };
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
            struct Varyings {
                float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2; half4 color : COLOR; half fog : TEXCOORD3;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = half4(PR_VertexColor(v.color.rgb), 1);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                PR_GarageClip(i.positionWS + _WorldOrigin.xyz);
                half3 raw = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb;
                half3 albedo = raw * i.color.rgb;
                half3 c = PR_Lambert(albedo, i.positionWS, normalize(i.normalWS));
                if (_PR_Night > 0.01) {
                    // Lit windows, redone (lan 2027-01-01 "窗灯不行"): the
                    // night9 version clipped to white slabs (brightness to
                    // 1.75, 32% lit, no pane frame, same world grid on every
                    // building, roofs lit, shimmering at distance). Now:
                    // per-building seed from the vertex tint, pane inset
                    // with a dark frame, 24% lit, brightness capped at 1.0
                    // skewed dim, warm-dominant tint, walls only, and the
                    // emissive fades to its average when a pane is sub-pixel
                    // so distant blocks read as a soft glow, not slabs.
                    float3 wp = i.positionWS + _WorldOrigin.xyz;
                    float3 n = normalize(i.normalWS);
                    float along = abs(n.x) > abs(n.z) ? wp.z : wp.x;
                    float seed = dot(i.color.rgb, float3(17.13, 31.71, 47.37));
                    float2 g = float2(along / 1.5, wp.y / 3.0) + seed;
                    float2 cell = floor(g) - 512.0 * floor(floor(g) / 512.0);   // wrap (no mod() in HLSL): hash frac() dies at world-scale coords
                    float2 sub = frac(g);
                    // hash without sin (sin banded into stripes at metre scale)
                    float h1 = frac((cell.x * 0.1031 + cell.y * 0.1030) * (cell.x * 0.1031 + cell.y * 0.1030 + 33.33));
                    float h2 = frac((cell.x * 0.1137 + cell.y * 0.0973) * (cell.x * 0.1137 + cell.y * 0.0973 + 21.17));
                    float h3 = frac((cell.x * 0.1271 + cell.y * 0.3117) * (cell.x * 0.1271 + cell.y * 0.3117 + 13.73));
                    float h4 = frac((cell.x * 0.2695 + cell.y * 0.1833) * (cell.x * 0.2695 + cell.y * 0.1833 + 27.91));
                    half lum = dot(raw, half3(0.299, 0.587, 0.114));
                    half win = (1.0 - smoothstep(0.08, 0.22, lum)) * step(raw.b, raw.r + 0.12);
                    half wall = step(abs(n.y), 0.6);
                    // pane inset: dark frame around each lit window
                    half pane = smoothstep(0.14, 0.24, sub.x) * (1.0 - smoothstep(0.80, 0.90, sub.x))
                              * smoothstep(0.18, 0.30, sub.y) * (1.0 - smoothstep(0.82, 0.92, sub.y));
                    half curtain = step(sub.x, 0.30 + 0.70 * h4);
                    half lit = step(h1, 0.24) * pane * curtain;
                    half bright = 0.25 + 0.75 * h2 * h2;      // skewed dim, capped
                    half3 tint = lerp(half3(1.0, 0.66, 0.34), half3(0.92, 0.94, 1.0), step(0.85, h3));
                    half3 emis = tint * lit * bright;
                    // sub-pixel panes: fade to the statistical average
                    float fw = max(fwidth(g.x), fwidth(g.y));
                    half fade = smoothstep(0.35, 1.2, fw);
                    emis = lerp(emis, half3(1.0, 0.70, 0.40) * 0.11, fade);
                    c += albedo * half3(0.10, 0.12, 0.18) * _PR_Night;   // moonlit fill: silhouette reads at night
                    c += emis * win * wall * 1.5 * _PR_Night;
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
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };
            Varyings vert(Attributes v) {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = PR_ShadowPositionCS(o.positionWS, TransformObjectToWorldNormal(v.normalOS));
                return o;
            }
            half4 frag(Varyings i) : SV_Target { PR_GarageClip(i.positionWS + _WorldOrigin.xyz); return 0; }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };
            Varyings vert(Attributes v) {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { PR_GarageClip(i.positionWS + _WorldOrigin.xyz); return 0; }
            ENDHLSL
        }
    }
}
