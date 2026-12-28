// Dark fresnel glass (URP), shared by the Shenzhen e6 taxi rear glass,
// procedural traffic-car glass and the ICC/HKCEC landmark glass
// (lan 2026-12-29: 的士 程序车的玻璃透明度是0.5): face-on alpha from
// _BaseColor.a (0.5), fresnel rising to 1.0 at grazing angles with the
// reflection scaled down so it stays dark; premultiplied, depth write
// off, Cull Off (single-sided shells / FBX winding flips).
Shader "PeakRoad/E6Glass" {
    Properties {
        _BaseColor ("Tint (a = face-on opacity)", Color) = (0.012, 0.018, 0.024, 0.50)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.96
        _ReflTint ("Reflection tint", Color) = (1, 1, 1, 1)
        _ReflScale ("Reflection scale", Range(0, 1)) = 1
        _FresnelMax ("Fresnel alpha max", Range(0, 1)) = 1
    }
    SubShader {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "PeakRoadURP.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Smoothness;
                half4 _ReflTint;
                half _ReflScale;
                half _FresnelMax;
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
                if (dot(n, view) < 0) n = -n;
                half nv = saturate(dot(n, view));
                half fresnel = pow(1 - nv, 3);
                half a = lerp(_BaseColor.a, _FresnelMax, fresnel);
                half roughness = PerceptualSmoothnessToPerceptualRoughness(_Smoothness);
                half3 refl = GlossyEnvironmentReflection(reflect(-view, n), roughness, 1);
                Light light = GetMainLight();
                half3 h = SafeNormalize(light.direction + view);
                half spec = pow(saturate(dot(n, h)), 400) * 6;
                half3 col = _BaseColor.rgb * a * (SampleSH(n) + light.color * saturate(dot(n, light.direction)))
                          + refl * _ReflTint.rgb * _ReflScale * (0.02 + 0.33 * fresnel) + light.color * _ReflTint.rgb * spec * 0.4 * _ReflScale;
                return half4(MixFog(col, i.fog), a);
            }
            ENDHLSL
        }
    }
}
