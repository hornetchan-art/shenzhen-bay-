// Shenzhen taxi near model (Hunyuan 500k high -> topology/UV/texture low,
// 28,165 faces incl. fitted glass panels): one mesh, four
// material submeshes (0 body, 1 glass, 2 front wheels, 3 rear wheels; _Part per
// material, set by Traffic). fix97: part data was TEXCOORD1 in fix95 and the glass
// came out wrong on device (no .fbx.meta in repo, UV2 channel through Unity's FBX
// import not trustworthy), so parts are submeshes now - no UV2 anywhere. Glass
// faces (side/rear windows plus a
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
        _Part ("Part 0 body 1 glass 2 wheelF 3 wheelR", Float) = 0
        _UnitScale ("Mesh local units per metre", Float) = 1
        _ZUp ("Mesh local z-up (1) / y-up (0)", Float) = 1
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
            float _Part;
            float _UnitScale;
            float _ZUp;
            half _ClearCoatSmoothness;
        CBUFFER_END
        struct Attributes {
            float4 positionOS : POSITION; float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
        };
        // Mesh-local frame (FBX readback fix97): geometry is Blender frame, metres -
        // x width, y length (front -y), z up; the FBX node carries -90 deg X and
        // scale 100 (Unity file scale 0.01), which Traffic keeps on the transform.
        // fix95 assumed y-up/z-length here, so the pivot was axis-swapped and the
        // wheels orbited the car centre - gone on device. _UnitScale/_ZUp are set
        // by Traffic from the imported mesh bounds, so a different Unity import
        // bake (metres vs cm, z-up vs y-up) still pivots on the axles:
        // fix106 low model measured axles: front y=-1.38, rear y=+1.36,
        // hub height 0.36, tyre r~0.36 (the old 41k model's -1.45/+1.54
        // pivots would orbit these wheels; arch shell stays in body slot).
        void RotateWheel(inout float3 pos, inout float3 nrm) {
            if (_Part < 1.5) return;
            float axleY = (_Part < 2.5 ? -1.38 : 1.36) * _UnitScale;
            float s = sin(_WheelAngle), c = cos(_WheelAngle);
            float h = 0.36 * _UnitScale;
            if (_ZUp > 0.5) {
                float2 d = float2(pos.y - axleY, pos.z - h);
                pos.y = axleY + d.x * c - d.y * s;
                pos.z = h + d.x * s + d.y * c;
                float2 nd = float2(nrm.y, nrm.z);
                nrm.y = nd.x * c - nd.y * s;
                nrm.z = nd.x * s + nd.y * c;
            } else {
                // y-up frame: length along z, front +z, so axle z = -axleY
                float2 d = float2(pos.y - h, pos.z + axleY);
                pos.y = h + d.x * c - d.y * s;
                pos.z = -axleY + d.x * s + d.y * c;
                float2 nd = float2(nrm.y, nrm.z);
                nrm.y = nd.x * c - nd.y * s;
                nrm.z = nd.x * s + nd.y * c;
            }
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
                float2 uv : TEXCOORD2; half fog : TEXCOORD3;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                float3 pos = v.positionOS.xyz; float3 nrm = v.normalOS;
                RotateWheel(pos, nrm);
                VertexPositionInputs p = GetVertexPositionInputs(pos);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(nrm);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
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
                s.smoothness = _Part > 1.5 ? 0.45 : 0.62;
                s.metallic = 0.05;
                bool glass = _Part > 0.5 && _Part < 1.5;
                if (glass) {
                    // dark fake glass: fresnel sky reflection over near-black blue-grey
                    half3 v = inputData.viewDirectionWS;
                    half fres = pow(1.0 - saturate(dot(n, v)), 5.0);
                    half3 refl = reflect(-v, n);
                    half3 sky = lerp(half3(0.30, 0.40, 0.52), half3(0.08, 0.20, 0.40),
                                     saturate(refl.y * 1.6));
                    s.albedo = lerp(half3(0.008, 0.012, 0.018), sky, 0.06 + 0.80 * fres);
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
