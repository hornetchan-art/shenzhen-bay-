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
                    // Shenzhen facade textures: fine per-pane grid in metres
                    // (lan 2027-01-01: the first version's coarse cells merged
                    // into big white slabs). Each pane has its own on/off,
                    // skewed-dim brightness, warm..cool tint and curtain
                    // coverage, so lit windows never form one block.
                    float3 wp = i.positionWS + _WorldOrigin.xyz;
                    float3 n = normalize(i.normalWS);
                    float along = abs(n.x) > abs(n.z) ? wp.z : wp.x;
                    float2 g = float2(along / 1.6, wp.y / 3.0);
                    float2 cell = floor(g);
                    float h1 = frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
                    float h2 = frac(sin(dot(cell, float2(269.5, 183.3))) * 28001.8384);
                    float h3 = frac(sin(dot(cell, float2(113.5, 271.9))) * 12543.1234);
                    float h4 = frac(sin(dot(cell, float2(419.2, 371.9))) * 9876.5432);
                    half lum = dot(raw, half3(0.299, 0.587, 0.114));
                    half win = step(lum, 0.16) * step(raw.b, raw.r + 0.12) * step(h1, 0.32);
                    float2 sub = frac(g);
                    half curtain = step(sub.x, 0.25 + 0.75 * h4) * step(0.15 * h3, sub.y);
                    half bright = 0.30 + 1.35 * h2 * h2;      // skewed dim
                    half3 tint = lerp(half3(1.0, 0.62, 0.30), half3(0.90, 0.92, 1.0), h3 * h3 * h3);
                    c += tint * win * curtain * bright * _PR_Night;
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
