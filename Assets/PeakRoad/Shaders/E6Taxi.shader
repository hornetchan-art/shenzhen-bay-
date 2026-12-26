// Shenzhen BYD e6 taxi near model (Hunyuan 50k, fragment cleaned): one mesh, one material,
// one draw call. TEXCOORD0 = livery texture (TAXI lettering), TEXCOORD1 = baked part data
// (x: 0 body, 0.5 glass, 1-4 wheel; y: smoothness). Glass faces (side/rear windows plus a
// fitted windscreen panel sealing the generated opening) render as dark fake glass with a
// fresnel sky reflection, opaque like the procedural traffic glass - no extra draw, no
// transparency sorting. Wheel vertices rotate in the vertex shader around their axle by
// _WheelAngle (per-car MaterialPropertyBlock from Traffic, angle += speed / radius * dt),
// so spinning wheels cost no extra meshes, draw calls or triangles: only a sin/cos and a
// 2D rotation per vertex of the near model, and one property-block update per detailed e6.
Shader "PeakRoad/E6Taxi" {
    Properties {
        _BaseMap ("Livery", 2D) = "white" {}
        _WheelAngle ("Wheel angle", Float) = 0
        _ClearCoatSmoothness ("Clear coat smoothness", Range(0, 1)) = 0.92
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #define _CLEARCOAT 1
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float _WheelAngle;
            half _ClearCoatSmoothness;
        CBUFFER_END
        struct Attributes {
            float4 positionOS : POSITION; float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0; float2 data : TEXCOORD1;
        };
        // object space: x width, y up, z length (front +z); axles y 0.34, z +/-1.42
        void RotateWheel(inout float3 pos, inout float3 nrm, float code) {
            if (code < 0.75) return;
            float pivotZ = code < 2.5 ? 1.42 : -1.42;
            float s = sin(_WheelAngle), c = cos(_WheelAngle);
            float2 d = float2(pos.y - 0.34, pos.z - pivotZ);
            pos.y = 0.34 + d.x * c - d.y * s;
            pos.z = pivotZ + d.x * s + d.y * c;
            float2 nd = float2(nrm.y, nrm.z);
            nrm.y = nd.x * c - nd.y * s;
            nrm.z = nd.x * s + nd.y * c;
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
                float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2; half2 data : TEXCOORD3; half fog : TEXCOORD4;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                float3 pos = v.positionOS.xyz; float3 nrm = v.normalOS;
                RotateWheel(pos, nrm, v.data.x);
                VertexPositionInputs p = GetVertexPositionInputs(pos);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(nrm);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.data = v.data;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                half3 n = normalize(i.normalWS);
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

                SurfaceData s = (SurfaceData)0;
                s.albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb;
                s.smoothness = i.data.y;
                s.metallic = 0.05;
                bool glass = i.data.x > 0.25 && i.data.x < 0.75;
                if (glass) {
                    // dark fake glass: fresnel sky reflection over near-black blue-grey
                    half3 v = inputData.viewDirectionWS;
                    half fres = pow(1.0 - saturate(dot(n, v)), 3.0);
                    half3 refl = reflect(-v, n);
                    half3 sky = lerp(half3(0.30, 0.40, 0.52), half3(0.08, 0.20, 0.40),
                                     saturate(refl.y * 1.6));
                    s.albedo = lerp(half3(0.015, 0.03, 0.05), sky, 0.25 + 0.65 * fres);
                    s.smoothness = 0.98;
                    s.metallic = 0.1;
                }
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.alpha = 1;
                s.clearCoatMask = glass ? 0.2h : 0.55h;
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
                float3 pos = v.positionOS.xyz; float3 nrm = v.normalOS;
                RotateWheel(pos, nrm, v.data.x);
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
                RotateWheel(pos, nrm, v.data.x);
                return TransformObjectToHClip(pos);
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
