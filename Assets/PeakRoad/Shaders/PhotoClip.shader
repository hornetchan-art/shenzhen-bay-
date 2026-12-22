// LandsD photomesh with the Bank of China Tower cut out (standalone Peak Road map): our own
// landmark model stands there, so the photomesh tower inside its oriented footprint box
// (centre 161.6, 1303.2 in the Peak frame, axes U/V, half 29 m) above the podium
// (y 11.5) is clipped per fragment. Assigned by PhotoTiles only to tiles whose circle
// meets the box; every other tile keeps the plain unlit material. The photo already
// contains the light, so it is drawn unlit, as Urp.Unlit does for the other tiles.
Shader "PeakRoad/PhotoClip" {
    Properties {
        _MainTex ("Photo", 2D) = "white" {}
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionOS : TEXCOORD1; half fog : TEXCOORD2; };

        Varyings ClipVertex(Attributes v) {
            Varyings o;
            o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
            o.uv = v.uv;
            o.positionOS = v.positionOS.xyz;   // Peak frame metres (the tile object sits at its origin)
            o.fog = ComputeFogFactor(o.positionCS.z);
            return o;
        }
        // inside the BOC footprint box above the podium: not drawn
        void BocClip(float3 p) {
            float2 d = p.xz - float2(161.6, 1303.2);
            float u = dot(d, float2(0.962, -0.274));
            float v = dot(d, float2(0.274, 0.962));
            if (p.y >= 11.5 && abs(u) <= 29.0 && abs(v) <= 29.0) clip(-1);
            // The Henderson (Peak frame E230/N1390, half 42 m): our 500k
            // landmark stands here, photomesh original cut out above ground
            float2 hd = p.xz - float2(230.0, 1390.0);
            if (p.y >= 8.0 && abs(hd.x) <= 42.0 && abs(hd.y) <= 42.0) clip(-1);
        }
        ENDHLSL

        Pass {
            Name "Unlit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex ClipVertex
            #pragma fragment frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            half4 frag(Varyings i) : SV_Target {
                BocClip(i.positionOS);
                half3 col = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb;
                return half4(MixFog(col, i.fog), 1);
            }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex ClipVertex
            #pragma fragment frag
            half4 frag(Varyings i) : SV_Target { BocClip(i.positionOS); return 0; }
            ENDHLSL
        }
    }
}
