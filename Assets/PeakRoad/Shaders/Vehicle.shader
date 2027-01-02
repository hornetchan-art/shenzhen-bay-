// Traffic vehicles (URP): every vertex carries its colour (sRGB) and its surface in TEXCOORD0 -
// smoothness, metalness, emission, clear coat - so a whole vehicle (paint, glass, tyres, rims,
// chrome, lights, plates) is one mesh, one material and one draw call (VehicleModels, Traffic).
// URP's physically based lighting: sun with shadows, sky light, reflections from the probe, a
// clear coat over the paint; lights and displays glow (HDR, bloom).
Shader "PeakRoad/Vehicle" {
    Properties {
        _ClearCoatSmoothness ("Clear coat smoothness", Range(0, 1)) = 0.92
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #define _CLEARCOAT 1
        #include "PeakRoadURP.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half _ClearCoatSmoothness;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; float4 surface : TEXCOORD0; };
        float _PR_Night;   // 1 at night: head/tail lamps lit (lan 2027-01-02)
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
                float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1;
                half4 color : COLOR; half4 surface : TEXCOORD2; half fog : TEXCOORD3;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = half4(PR_VertexColor(v.color.rgb), 1);
                o.surface = v.surface;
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
                s.albedo = i.color.rgb;
                s.smoothness = i.surface.x;
                s.metallic = i.surface.y;
                half emit = max(i.surface.z, 0);
                // night lamps (lan 2027-01-02: 车头车尾灯夜间行驶亮灯):
                // the daytime emission (head 0.8 / tail 0.35) is under the
                // night bloom threshold, and the tail colour is dark red,
                // so at night add the lamp colour normalised to full
                // strength - white head lamps ~2.1, red tail ~0.9, taxi
                // sign and LED display lit too. Same draw, no new lights.
                half3 lampCol = i.color.rgb / max(max(i.color.r, i.color.g), max(i.color.b, 0.001h));
                s.emission = i.color.rgb * emit + lampCol * min(emit * 2.6h, 2.2h) * _PR_Night;
                if (i.surface.z < -0.5) {
                    // glass marker (VehicleModels P.Glass): Traffic splits
                    // these tris to the alpha-0.5 E6Glass material, so this
                    // branch is only a fallback if a glass tri stays here -
                    // fresnel sky reflection over a dark blue-grey base
                    half3 v = inputData.viewDirectionWS;
                    half fres = pow(1.0 - saturate(dot(n, v)), 3.0);
                    half3 refl = reflect(-v, n);
                    half3 sky = lerp(half3(0.36, 0.44, 0.54), half3(0.10, 0.22, 0.42),
                                     saturate(refl.y * 1.6));
                    s.albedo = lerp(i.color.rgb, sky, 0.30 + 0.62 * fres);
                    s.smoothness = 0.98;
                    s.metallic = 0.1;
                }
                s.clearCoatMask = i.surface.w;
                s.clearCoatSmoothness = _ClearCoatSmoothness;
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.alpha = 1;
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
                return PR_ShadowPositionCS(TransformObjectToWorld(v.positionOS.xyz), TransformObjectToWorldNormal(v.normalOS));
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
            float4 vert(Attributes v) : SV_POSITION { return TransformObjectToHClip(v.positionOS.xyz); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
