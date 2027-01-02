// The Henderson transparent glass shell (URP): duplicate of the tower mesh scaled
// XY x1.018 over the original textured model. Dark smoked semi-transparent
// glass (lan 2026-12-24: 深色的): face-on alpha 0.38 dark tint, fresnel
// rising to 0.88 at grazing angles with the reflection scaled down so it
// stays dark; premultiplied, depth write off, front only.
Shader "PeakRoad/HendersonGlass" {
    Properties {
        _BaseColor ("Tint (a = face-on opacity)", Color) = (0.05, 0.08, 0.12, 0.38)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.96
    }
    SubShader {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "PeakRoadURP.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Smoothness;
            CBUFFER_END
            float _PR_Night;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; half fog : TEXCOORD2; };
            Varyings vert(Attributes v) {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                half3 n = normalize(i.normalWS);
                half3 view = GetWorldSpaceNormalizeViewDir(i.positionWS);
                if (dot(n, view) < 0) n = -n;
                half nv = saturate(dot(n, view));
                half fresnel = pow(1 - nv, 3);
                half a = lerp(_BaseColor.a, 0.88, fresnel);
                half roughness = PerceptualSmoothnessToPerceptualRoughness(_Smoothness);
                half3 refl = GlossyEnvironmentReflection(reflect(-view, n), roughness, 1);
                Light light = GetMainLight();
                half3 h = SafeNormalize(light.direction + view);
                half spec = pow(saturate(dot(n, h)), 400) * 6;
                half3 col = _BaseColor.rgb * a * (SampleSH(n) + light.color * saturate(dot(n, light.direction)))
                          + refl * (0.02 + 0.33 * fresnel) + light.color * spec * 0.4;
                // night: faint blue-white wash on the shell so the tower
                // silhouette glows over the lit inner model
                col += half3(0.45, 0.60, 0.85) * (0.03 + 0.10 * fresnel) * _PR_Night;
                return half4(MixFog(col, i.fog), a);
            }
            ENDHLSL
        }
    }
}
