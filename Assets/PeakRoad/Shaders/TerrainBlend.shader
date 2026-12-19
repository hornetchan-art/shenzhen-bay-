// Ground: texture blended into rock on steep slopes (URP).
// Vertex colour: rgb = tint (darker under canopy), a = rock amount (from slope).
// World-space UVs so chunks tile seamlessly; rock uses a triplanar lookup so steep
// cuttings do not stretch.
Shader "PeakRoad/TerrainBlend" {
    Properties {
        _Ground ("Ground", 2D) = "white" {}
        _Ground2 ("Ground 2", 2D) = "white" {}
        _Rock ("Rock", 2D) = "white" {}
        _Scale ("Metres per tile", Float) = 6
        _ZoneMask ("Zone mask", 2D) = "black" {}
        _ZoneRect ("Zone rect", Vector) = (0,0,0,0)
        _ShenzhenOffset ("Shenzhen offset", Vector) = (0,0,0,0)
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_Ground); SAMPLER(sampler_Ground);
        TEXTURE2D(_Ground2); SAMPLER(sampler_Ground2);
        TEXTURE2D(_Rock); SAMPLER(sampler_Rock);
        TEXTURE2D(_ZoneMask); SAMPLER(sampler_ZoneMask);
        half3 ZoneCol(float r, float g, float b) { return pow(half3(r, g, b), 2.2); }  // sRGB -> linear
        float ZoneHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
        float CoastY(float x) {
            float t = saturate((x - 400.0) / 4743.0), u = 1.0 - t;
            return u * u * -1280.0 + 2.0 * u * t * -1250.0 + t * t * -560.0;
        }
        float Ellipse(float2 p, float2 c, float2 r) { float2 q = (p - c) / r; return dot(q, q); }
        CBUFFER_START(UnityPerMaterial)
            float _Scale;
            float4 _ZoneRect;        // Shenzhen bbox: minX, minZ, sizeX, sizeZ (GroundZones)
            float4 _ShenzhenOffset;  // Shenzhen local -> absolute world xz
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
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
                half4 color : COLOR; half fog : TEXCOORD2;
            };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = half4(PR_VertexColor(v.color.rgb), v.color.a);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                PR_GarageClip(i.positionWS + _WorldOrigin.xyz);
                float3 p = (i.positionWS + _WorldOrigin.xyz) / _Scale;
                // two ground textures at different scales break up visible tiling
                half3 g1raw = SAMPLE_TEXTURE2D(_Ground, sampler_Ground, p.xz).rgb;
                // mountains: previous less-green forest texture, desaturated olive/rock
                // (city park/golf zones below keep their saturated greens)
                half g1lum = dot(g1raw, half3(0.333, 0.334, 0.333));
                half3 g1 = lerp(half3(g1lum, g1lum, g1lum), g1raw, 0.62) * half3(0.96, 1.02, 0.90);
                half3 g2 = SAMPLE_TEXTURE2D(_Ground2, sampler_Ground2, p.xz * 0.37 + 0.21).rgb;
                half mixG = saturate(SAMPLE_TEXTURE2D(_Ground2, sampler_Ground2, p.xz * 0.05).g * 2.2 - 0.6);
                half3 ground = lerp(g1, g2, mixG);
                half3 nrm = normalize(i.normalWS);
                half3 w = abs(nrm); w /= (w.x + w.y + w.z);
                half3 rock = SAMPLE_TEXTURE2D(_Rock, sampler_Rock, p.zy).rgb * w.x
                           + SAMPLE_TEXTURE2D(_Rock, sampler_Rock, p.xz).rgb * w.y
                           + SAMPLE_TEXTURE2D(_Rock, sampler_Rock, p.xy).rgb * w.z;
                half3 albedo = lerp(ground, rock, i.color.a) * i.color.rgb;
                // ---- plan-image zones in Shenzhen coordinates (lan, 2026-12-19) ----
                float2 sz = i.positionWS.xz + _WorldOrigin.xz - _ShenzhenOffset.xy;
                // sunken Chunsun lake: cut the flat ground inside its outline
                // (GroundZones builds basin/water/bank below; roads draw above)
                if (_ZoneRect.z > 1.0 && Ellipse(sz, float2(680, -1120), float2(452, 163)) < 1.0) discard;
                float2 zuv = (sz - _ZoneRect.xy) / max(_ZoneRect.zw, 1.0);
                float inRect = step(0.0, zuv.x) * step(zuv.x, 1.0) * step(0.0, zuv.y) * step(zuv.y, 1.0) * step(1.0, _ZoneRect.z);
                {
                    half4 mask = SAMPLE_TEXTURE2D(_ZoneMask, sampler_ZoneMask, saturate(zuv)) * inRect;
                    float detail = 0.82 + 0.36 * g1.g;   // texture detail over flat zone colours
                    // city open ground: muted grass, not the brown mountain texture
                    albedo = lerp(albedo, g2, 0.85 * inRect);   // normal lawn texture (lan)
                    // park grass (bright, plan image) and forest hills (dark)
                    half3 park = g2 * 1.06;   // normal lawn, slightly fresher in parks
                    albedo = lerp(albedo, park, saturate(mask.g * 1.4 - 0.25) * 0.85);
                    half3 forest = g1 * 1.55 * (0.80 + 0.35 * g1.g);   // natural dry forest, not lawn
                    albedo = lerp(albedo, forest, mask.b * 0.8);
                    // golf course: mowing stripes, lighter greens, sand bunkers
                    float2 golfMin = float2(2950, -50), golfMax = float2(4050, 2050);
                    float golf = smoothstep(golfMin.x - 25, golfMin.x + 25, sz.x) * (1.0 - smoothstep(golfMax.x - 25, golfMax.x + 25, sz.x))
                               * smoothstep(golfMin.y - 25, golfMin.y + 25, sz.y) * (1.0 - smoothstep(golfMax.y - 25, golfMax.y + 25, sz.y));
                    if (golf > 0.001) {
                        float band = step(0.5, frac((sz.x * 0.72 + sz.y * 0.72) / 24.0));
                        half3 gc = g2 * lerp(0.92, 1.10, band);   // lawn texture, mowing stripes as brightness
                        float green = min(min(Ellipse(sz, float2(3250, 250), float2(95, 95)),
                                              Ellipse(sz, float2(3700, 1150), float2(110, 110))),
                                          min(Ellipse(sz, float2(3350, 1750), float2(90, 90)),
                                              Ellipse(sz, float2(3900, 450), float2(80, 80))));
                        gc = lerp(g2 * 1.22, gc, smoothstep(0.7, 1.0, green));
                        float bunker = min(min(Ellipse(sz, float2(3380, 420), float2(55, 28)),
                                               Ellipse(sz, float2(3820, 980), float2(60, 30))),
                                           min(Ellipse(sz, float2(3200, 1450), float2(50, 26)),
                                               Ellipse(sz, float2(3980, 1650), float2(58, 30))));
                        gc = lerp(ZoneCol(0.90, 0.84, 0.66) * detail, gc, smoothstep(0.75, 1.05, bunker));
                        albedo = lerp(albedo, gc, golf * 0.95);
                    }
                    // urban wash around building clusters (city blocks are not lawn)
                    albedo = lerp(albedo, ZoneCol(0.62, 0.63, 0.58) * detail, saturate(mask.r * 3.0) * 0.72);
                    // stone paving under/around buildings + Chunsun lake plaza ring:
                    // 3 m tiles, per-tile shade, dark grout (plan image 石道)
                    float plaza = 1.0 - smoothstep(1.02, 1.18, Ellipse(sz, float2(680, -1120), float2(430, 155)));
                    float stoneAmt = saturate(max(mask.r * 1.65 - 0.05, plaza * 0.95));
                    if (stoneAmt > 0.001) {
                        float2 tp = sz / 3.0;
                        float2 cell = floor(tp), f = frac(tp);
                        float grout = smoothstep(0.0, 0.055, min(min(f.x, 1 - f.x), min(f.y, 1 - f.y)));
                        float shade = 0.86 + 0.22 * ZoneHash(cell);
                        half3 stone = ZoneCol(0.78, 0.77, 0.72) * shade * (0.88 + 0.24 * g2.g);
                        stone *= lerp(0.55, 1.0, grout);
                        float ring = 0.94 + 0.06 * sin(Ellipse(sz, float2(680, -1120), float2(430, 155)) * 42.0);
                        albedo = lerp(albedo, stone * lerp(1.0, ring, plaza), stoneAmt);
                    }
                    // sandy shore band along the curved coastline (land side)
                    if (sz.x > 400.0) {
                        float dCoast = sz.y - CoastY(sz.x);
                        float sand = smoothstep(-6.0, 4.0, dCoast) * (1.0 - smoothstep(14.0, 38.0, dCoast));
                        albedo = lerp(albedo, ZoneCol(0.86, 0.79, 0.60) * detail, sand * 0.9);
                    }
                    float redGrass = 1.0 - smoothstep(0.85, 1.0, Ellipse(sz, float2(1400, -680), float2(520, 480)));
                    albedo = lerp(albedo, g2, redGrass * inRect);   // marked area: grass, not lake (lan)
                    albedo = lerp(albedo, rock * i.color.rgb, i.color.a);   // steep slopes stay rock
                }
                return half4(MixFog(PR_Lambert(albedo, i.positionWS, nrm), i.fog), 1);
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
