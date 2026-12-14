// Realistic trees as impostors (URP): each tree is one quad that turns to face the camera
// (around the vertical axis) and shows whichever of 8 pre-rendered views of a CC0 Poly
// Haven tree matches the viewing direction. Views were rendered in Blender (Cycles) with
// soft sky light; atlas rows = species, columns = views.
//   POSITION  tree base (object space of the chunk)
//   TEXCOORD0 xy = corner (x -0.5..0.5, y 0..1), zw = quad width, height (m)
//   TEXCOORD1 x = species row, y = tree rotation (radians)
//   COLOR     per-tree tint
Shader "PeakRoad/TreeImpostor" {
    Properties {
        _MainTex ("Atlas", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.5
        _Views ("Views per species", Float) = 8
        _Rows ("Species rows", Float) = 4
        _Bright ("Brightness", Float) = 1
    }
    SubShader {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" "DisableBatching" = "True" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        HLSLINCLUDE
        #include "PeakRoadURP.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
            half _Cutoff;
            float _Views, _Rows, _Bright;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float4 uv : TEXCOORD0; float4 uv1 : TEXCOORD1; half4 color : COLOR; };
        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; half fog : TEXCOORD1; };

        Varyings ImpostorVertex(Attributes v) {
            Varyings o;
            float3 base = TransformObjectToWorld(v.positionOS.xyz);
            float3 toCam = _WorldSpaceCameraPos - base; toCam.y = 0;
            toCam /= max(length(toCam), 1e-3);
            // viewer's right in Unity's left-handed frame: Cross(up, forward), forward = -toCam
            float3 right = cross(float3(0, 1, 0), -toCam);
            float3 wp = base + right * (v.uv.x * v.uv.z) + float3(0, 1, 0) * (v.uv.y * v.uv.w);
            o.positionCS = TransformWorldToHClip(wp);
            // Blender view k was shot from direction (sin a, -cos a) with a = k * 45 deg;
            // in Unity (x east, z north) the tree->camera heading is phi = atan2(dx, dz),
            // so a = pi - (phi - rotation).
            float phi = atan2(toCam.x, toCam.z);
            float a = 3.14159265 - (phi - v.uv1.y);
            float k = fmod(round(a / (6.2831853 / _Views)) + _Views * 16, _Views);
            o.uv = float2((k + v.uv.x + 0.5) / _Views, 1 - (v.uv1.x + 1 - v.uv.y) / _Rows);
            o.color = half4(PR_VertexColor(v.color.rgb) * _Bright, 1);
            o.fog = ComputeFogFactor(o.positionCS.z);
            return o;
        }
        ENDHLSL

        Pass {
            Name "Unlit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex ImpostorVertex
            #pragma fragment frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            half4 frag(Varyings i) : SV_Target {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                clip(c.a - _Cutoff);
                return half4(MixFog(c.rgb * i.color.rgb, i.fog), 1);
            }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex ImpostorVertex
            #pragma fragment frag
            half4 frag(Varyings i) : SV_Target {
                clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
}
