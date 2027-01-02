// Street-lamp light pool (lan 2027-01-01: 路灯不会照亮路面): the lamp
// heads only glowed, the asphalt stayed black. One instanced additive
// ellipse under each lamp head (same matrices as pole/head, CorridorWorld),
// radial falloff in uv, on at night only via the _PR_Night global.
// Fake light: no per-lamp Unity lights, one extra instanced draw.
Shader "PeakRoad/LampPool" {
    Properties {
        _PoolColor ("Pool colour", Color) = (1.0, 0.82, 0.58, 1)
        _PoolStrength ("Pool strength", Float) = 0.55
        _Strip ("Strip pool (player headlights: uv.y 0 nose -> 1 far)", Float) = 0
    }
    SubShader {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "PeakRoadURP.hlsl"
            float _PR_Night;
            half4 _PoolColor; half _PoolStrength, _Strip;
            struct Attributes {
                float4 positionOS : POSITION; float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half fog : TEXCOORD1; };
            Varyings vert(Attributes v) {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.uv = v.uv;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                // ground reflection of a real lamp (lan 2027-01-02):
                // bright core under the head, wide soft skirt to the
                // ellipse edge instead of one quadratic blob
                float r = length(i.uv * 2.0 - 1.0);
                float fall = pow(saturate(1.0 - r), 1.5) * 0.85
                           + smoothstep(1.0, 0.35, r) * 0.30;
                if (_Strip > 0.5) {
                    // segmented headlight strip laid on the road surface
                    // (DuskLighting.UpdateHeadlightPool): bright core just
                    // ahead of the nose, fading across and with distance
                    float across = abs(i.uv.x * 2.0 - 1.0);
                    float along = i.uv.y;
                    fall = pow(saturate(1.0 - across), 1.6)
                         * (pow(saturate(1.0 - along), 1.35) * 0.95
                            + smoothstep(0.0, 0.10, along) * smoothstep(0.55, 0.12, along) * 0.35);
                }
                half3 col = _PoolColor.rgb * fall * _PoolStrength * _PR_Night;
                return half4(MixFog(col, i.fog), 1.0);
            }
            ENDHLSL
        }
    }
}
