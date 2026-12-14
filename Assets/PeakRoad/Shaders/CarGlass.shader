// Car windows (URP): dark tinted glass with the sky/scene reflection (reflection probe) by
// Fresnel and the sun's highlight; transparent, premultiplied.
Shader "PeakRoad/CarGlass" {
    Properties {
        _BaseColor ("Tint (a = opacity)", Color) = (0.03, 0.04, 0.05, 0.75)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.95
    }
    SubShader {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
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
                if (dot(n, view) < 0) n = -n;                     // the model's glass may face inwards
                half nv = saturate(dot(n, view));
                half fresnel = 0.04 + 0.96 * pow(1 - nv, 5);
                half roughness = PerceptualSmoothnessToPerceptualRoughness(_Smoothness);
                half3 refl = GlossyEnvironmentReflection(reflect(-view, n), roughness, 1);
                Light light = GetMainLight();
                half3 h = SafeNormalize(light.direction + view);
                half spec = pow(saturate(dot(n, h)), 400) * 6;
                half a = _BaseColor.a;
                half3 body = _BaseColor.rgb * a * (SampleSH(n) + light.color * saturate(dot(n, light.direction)));
                half3 col = body + refl * fresnel + light.color * spec;
                return half4(MixFog(col, i.fog), saturate(a + fresnel));
            }
            ENDHLSL
        }
    }
}
