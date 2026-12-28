// Taxi near models (Shenzhen e6 Hunyuan low 28,127 faces; Hong Kong taxi
// 15,155 faces): one mesh, material submeshes (0 body, 1 front wheels,
// 2 rear wheels, 3 rear glass (e6 only), 4 plates; _Part per material,
// set by Traffic). The e6's rear window + rear side windows are solid
// dark fake glass (lan 2026-12-27 evening, restored 2026-12-28 after
// fix128 cut them out - he said don't touch his Shenzhen taxi); the Hong
// Kong model's windows are openings with interior, no part 3.
// Plates are added quads with a Shenzhen
// NEV green plate texture (the generated texture plates were blank). Wheel
// vertices rotate in the vertex shader around their axle by
// _WheelAngle (per-car MaterialPropertyBlock from Traffic, angle += speed / radius * dt),
// so spinning wheels cost no extra meshes, draw calls or triangles: only a sin/cos and a
// 2D rotation per vertex of the near model, and one property-block update per detailed e6.
Shader "PeakRoad/E6Taxi" {
    Properties {
        _BaseMap ("Livery", 2D) = "white" {}
        _PaintMask ("Paint mask (HK taxi)", 2D) = "black" {}
        _PlateMap ("Plate", 2D) = "white" {}
        _WheelAngle ("Wheel angle", Float) = 0
        _Part ("Part 0 body 1 wheelF 2 wheelR 3 glass 4 plate", Float) = 0
        _UnitScale ("Mesh local units per metre", Float) = 1
        _AxleF ("Front axle |z| m", Float) = 1.3826
        _AxleR ("Rear axle |z| m", Float) = 1.3640
        _HubF ("Front hub height m", Float) = 0.3402
        _HubR ("Rear hub height m", Float) = 0.3424
        _ClearCoatSmoothness ("Clear coat smoothness", Range(0, 1)) = 0.92
        _PaintColor ("Recolour paint (linear)", Color) = (0.515, 0.010, 0.010, 1)
        _PaintAmount ("Recolour amount (HK taxi liveries)", Range(0, 1)) = 0
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #define _CLEARCOAT 1
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_PaintMask); SAMPLER(sampler_PaintMask);
        TEXTURE2D(_PlateMap); SAMPLER(sampler_PlateMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _PaintMask_ST;
            float4 _PlateMap_ST;
            float _WheelAngle;
            float _Part;
            float _UnitScale;
            float _AxleF; float _AxleR; float _HubF; float _HubR;
            half _ClearCoatSmoothness;
            half4 _PaintColor;
            half _PaintAmount;
        CBUFFER_END
        struct Attributes {
            float4 positionOS : POSITION; float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
        };
        // Mesh-local frame is baked into the FBX geometry itself
        // (bake_space_transform, fix108): x width, y up, z length, front +z,
        // centimetres, node identity - Unity file scale 0.01 makes metres.
        // The old export left geometry in Blender frame behind a -90 deg
        // node and this shader guessed the imported frame from bounds; on
        // device the wheels rolled around the wrong axis (lan 2026-12-27
        // "轮子是自转不是旋转"). No guessing now: axles measured on the
        // shipped FBX raw vertices, front z=+1.38, rear z=-1.36, hub y=0.34,
        // tyre r~0.34. _UnitScale is local units per metre from bounds
        // (100 if Unity keeps cm, 1 if it bakes metres) - the only unknown
        // left, and it cannot change the axis.
        void RotateWheel(inout float3 pos, inout float3 nrm) {
            if (_Part < 0.5 || _Part > 2.5) return;   // wheels only
            // exact wheel-submesh bbox centres on the shipped FBX (cm):
            // front y34.02 z138.26, rear y34.24 z-136.40. Magnitude from the
            // part, sign from the vertex side: the pivot is exact whichever
            // way the FBX import orients z (fix115 took both from the side,
            // which put each pivot ~2 cm off its hub - a visible wobble).
            // axle magnitudes are per-model uniforms (e6 defaults above;
            // Hong Kong taxi sets its own measured 1.4527/1.2447, hub 0.2878)
            float axleZ = (pos.z > 0 ? 1.0 : -1.0) * (_Part < 1.5 ? _AxleF : _AxleR) * _UnitScale;
            float h = (_Part < 1.5 ? _HubF : _HubR) * _UnitScale;
            float s = sin(_WheelAngle), c = cos(_WheelAngle);
            // rolling forward (+z): top of tyre moves +z, rotation about +x
            float2 d = float2(pos.y - h, pos.z - axleZ);
            pos.y = h + d.x * c - d.y * s;
            pos.z = axleZ + d.x * s + d.y * c;
            float2 nd = float2(nrm.y, nrm.z);
            nrm.y = nd.x * c - nd.y * s;
            nrm.z = nd.x * s + nd.y * c;
        }
        ENDHLSL

        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off   // window faces are single-sided shell: backface culling read as transparent holes on device (lan 2026-12-28)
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
                if (dot(n, GetWorldSpaceNormalizeViewDir(i.positionWS)) < 0) n = -n;   // Cull Off backfaces lit like front faces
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
                half4 texel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                s.albedo = texel.rgb;
                if (_PaintAmount > 0.001h && _Part < 0.5) {
                    // HK taxi solid-colour paint (lan 2026-12-29: pure
                    // colour texture so recolouring is easy): hk_taxi_tex
                    // paint texels are ONE flat red (190,25,25, same as
                    // the procedural far model) and hk_taxi_paintmask is
                    // the paint-coverage mask (large red components only -
                    // body panels and the roof-sign lettering, which takes
                    // the livery colour like the real sign; tail lights and
                    // interior reds are not in it and keep their colour). A livery
                    // is just _PaintColor: urban red amount 0 (texture
                    // red), NT green amount 1, Lantau blue the same way
                    // if a region is ever split out. No luminance factor:
                    // the old hue-hunt multiplied paint by up to 1.3 and
                    // the green read mint (lan 2026-12-29). The e6 has no
                    // mask texture (black default) and its amount stays 0.
                    half mask = SAMPLE_TEXTURE2D(_PaintMask, sampler_PaintMask, i.uv).r;
                    s.albedo = lerp(texel.rgb, _PaintColor.rgb, mask * _PaintAmount);
                }
                s.smoothness = _Part > 0.5 ? 0.45 : 0.62;
                s.metallic = 0.05;
                s.clearCoatMask = 0.55h;
                if (_Part > 3.5) {          // plate quad: NEV green plate texture
                    s.albedo = SAMPLE_TEXTURE2D(_PlateMap, sampler_PlateMap, i.uv).rgb;
                    s.smoothness = 0.5; s.metallic = 0.0; s.clearCoatMask = 0;
                } else if (_Part > 2.5) {   // e6 rear glass: solid dark, NOT transparent
                    // fix117's sky fresnel + clear coat read as see-through
                    // glass on device (lan 2026-12-28: 后面透明玻璃？) - plain
                    // near-black opaque fake glass, no sky lerp, no clear coat
                    s.albedo = half3(0.015, 0.02, 0.025);
                    s.smoothness = 0.35; s.metallic = 0.0; s.clearCoatMask = 0;
                }
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.alpha = 1;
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
