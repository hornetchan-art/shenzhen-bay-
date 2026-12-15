// LandsD photomesh buildings (corridor map, URP): shown only between _Near and the global
// _PR_PhotoFar (Urp.PhotoFar) from the camera
// (up close the photomesh looks melted; PeakRoad/BuildingNear draws clean boxes there). Per
// building from its centre (TEXCOORD1), dithered to complement BuildingNear exactly. The photo
// already contains the light, so it is drawn unlit.
Shader "PeakRoad/BuildingFar" {
    Properties {
        _MainTex ("Photo", 2D) = "white" {}
        _Near ("From (m)", Float) = 190
        _Band ("Cross-fade half width (m)", Float) = 25
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
            float _Near, _Band;
        CBUFFER_END
        float _PR_PhotoFar;
        struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float2 centre : TEXCOORD1; };
        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float photo : TEXCOORD1; half fog : TEXCOORD2; };

        Varyings FarVertex(Attributes v) {
            Varyings o;
            float3 c = TransformObjectToWorld(float3(v.centre.x, 0, v.centre.y));
            float d = distance(c.xz, _WorldSpaceCameraPos.xz);
            o.photo = saturate((d - _Near + _Band) / (2 * _Band)) * saturate((_PR_PhotoFar + _Band - d) / (2 * _Band));
            float3 pos = v.positionOS.xyz;
            if (o.photo <= 0.001) pos = float3(v.centre.x, 0, v.centre.y);              // whole building collapses
            o.positionCS = TransformObjectToHClip(pos);
            o.uv = v.uv;
            o.fog = ComputeFogFactor(o.positionCS.z);
            return o;
        }
        ENDHLSL

        Pass {
            Name "Unlit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex FarVertex
            #pragma fragment frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            half4 frag(Varyings i) : SV_Target {
                clip(i.photo - PR_Dither(i.positionCS.xy) - 1e-4);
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
            #pragma vertex FarVertex
            #pragma fragment frag
            half4 frag(Varyings i) : SV_Target { clip(i.photo - PR_Dither(i.positionCS.xy) - 1e-4); return 0; }
            ENDHLSL
        }
    }
}
