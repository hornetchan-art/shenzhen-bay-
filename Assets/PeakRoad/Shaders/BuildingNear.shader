// Clean building boxes (corridor map, URP): facade texture x vertex colour (measured wall/roof colour).
// Buildings that also have a photomesh model (_Fade = 1) show as boxes only near the camera and very
// far away; in between the photomesh shows (PeakRoad/BuildingFar). The switch is per building,
// from its centre (TEXCOORD1 = x, z in object space), with a dithered cross-fade over 2 * _Band.
Shader "PeakRoad/BuildingNear" {
    Properties {
        _MainTex ("Facade", 2D) = "white" {}
        _Near ("Photomesh from (m)", Float) = 190
        _Far ("Photomesh to (m)", Float) = 1000
        _Band ("Cross-fade half width (m)", Float) = 25
        _Fade ("Has a photomesh model", Float) = 1
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
            float _Near, _Far, _Band, _Fade;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 centre : TEXCOORD1; half4 color : COLOR; };

        // how far the building is into the photomesh range (0 = box, 1 = photomesh); at 1 the
        // whole box collapses to a point so nothing is drawn
        float BuildingPhoto(inout float3 positionOS, float2 centre) {
            float3 c = TransformObjectToWorld(float3(centre.x, 0, centre.y));
            float d = distance(c.xz, _WorldSpaceCameraPos.xz);
            float f = saturate((d - _Near + _Band) / (2 * _Band)) * saturate((_Far + _Band - d) / (2 * _Band)) * _Fade;
            if (f >= 0.999) positionOS = float3(centre.x, 0, centre.y);
            return f;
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
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            struct Varyings {
                float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2; half4 color : COLOR; float photo : TEXCOORD3; half fog : TEXCOORD4;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                float3 pos = v.positionOS.xyz;
                o.photo = BuildingPhoto(pos, v.centre);
                VertexPositionInputs p = GetVertexPositionInputs(pos);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = half4(PR_VertexColor(v.color.rgb), 1);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                clip(PR_Dither(i.positionCS.xy) - i.photo);       // complement of BuildingFar
                half3 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb * i.color.rgb;
                return half4(MixFog(PR_Lambert(albedo, i.positionWS, normalize(i.normalWS)), i.fog), 1);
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
            struct VaryingsShadow { float4 positionCS : SV_POSITION; float photo : TEXCOORD0; };
            VaryingsShadow vert(Attributes v) {
                VaryingsShadow o;
                float3 pos = v.positionOS.xyz;
                o.photo = BuildingPhoto(pos, v.centre);
                o.positionCS = PR_ShadowPositionCS(TransformObjectToWorld(pos), TransformObjectToWorldNormal(v.normalOS));
                return o;
            }
            half4 frag(VaryingsShadow i) : SV_Target { clip(PR_Dither(i.positionCS.xy) - i.photo); return 0; }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct VaryingsDepth { float4 positionCS : SV_POSITION; float photo : TEXCOORD0; };
            VaryingsDepth vert(Attributes v) {
                VaryingsDepth o;
                float3 pos = v.positionOS.xyz;
                o.photo = BuildingPhoto(pos, v.centre);
                o.positionCS = TransformObjectToHClip(pos);
                return o;
            }
            half4 frag(VaryingsDepth i) : SV_Target { clip(PR_Dither(i.positionCS.xy) - i.photo); return 0; }
            ENDHLSL
        }
    }
}
