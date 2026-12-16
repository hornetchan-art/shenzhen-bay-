// HD tree impostors (URP): as PeakRoad/TreeImpostor, each tree is one quad that turns to face the
// camera (around the vertical axis) and shows whichever of 8 views matches the viewing direction,
// but the views come from a texture array (tree_impostors_8x24: slice = variant row * 8 + view,
// rendered in Blender from the same models TreeModels draws near the camera). Inside the near
// radius the impostor dithers out while the 3D model (PeakRoad/TreeModel) dithers in with the
// complementary test, so every pixel of the band shows exactly one of them.
//   POSITION  tree base (object space of the chunk)
//   TEXCOORD0 xy = corner (x -0.5..0.5, y 0..1), zw = quad width, height (m)
//   TEXCOORD1 x = variant row, y = tree rotation (radians)
//   COLOR     per-tree tint (sRGB)
Shader "PeakRoad/TreeImpostorHD" {
    Properties {
        [NoScaleOffset] _Atlas ("Impostor views", 2DArray) = "" {}
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.45
        _Views ("Views per variant", Float) = 8
        _Bright ("Brightness", Float) = 1
        _NearFade ("Near models: fade start, end (m)", Vector) = (0, 0, 0, 0)
    }
    SubShader {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" "DisableBatching" = "True" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        HLSLINCLUDE
        #pragma require 2darray
        #include "PeakRoadURP.hlsl"
        TEXTURE2D_ARRAY(_Atlas); SAMPLER(sampler_Atlas);
        CBUFFER_START(UnityPerMaterial)
            half _Cutoff;
            float _Views, _Bright;
            float4 _NearFade;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float4 uv : TEXCOORD0; float4 uv1 : TEXCOORD1; half4 color : COLOR; };
        struct Varyings { float4 positionCS : SV_POSITION; float3 uv : TEXCOORD0; half4 color : COLOR; half fog : TEXCOORD1; float fade : TEXCOORD2; };

        Varyings ImpostorVertex(Attributes v) {
            Varyings o;
            float3 base = TransformObjectToWorld(v.positionOS.xyz);
            float3 toCam = _WorldSpaceCameraPos - base; toCam.y = 0;
            float d = length(toCam);
            float fade = _NearFade.y > _NearFade.x ? saturate((d - _NearFade.x) / (_NearFade.y - _NearFade.x)) : 1;
            toCam /= max(d, 1e-3);
            // viewer's right in Unity's left-handed frame: Cross(up, forward), forward = -toCam
            float3 right = cross(float3(0, 1, 0), -toCam);
            float3 wp = base + right * (v.uv.x * v.uv.z) + float3(0, 1, 0) * (v.uv.y * v.uv.w);
            o.positionCS = fade <= 0 ? float4(2, 2, 2, 1) : TransformWorldToHClip(wp);   // the 3D model only
            // Blender view k was shot from direction (sin a, -cos a) with a = k * 45 deg;
            // in Unity (x east, z north) the tree->camera heading is phi = atan2(dx, dz),
            // so a = pi - (phi - rotation).
            float phi = atan2(toCam.x, toCam.z);
            float a = 3.14159265 - (phi - v.uv1.y);
            float k = fmod(round(a / (6.2831853 / _Views)) + _Views * 16, _Views);
            o.uv = float3(v.uv.x + 0.5, v.uv.y, v.uv1.x * _Views + k);
            o.color = half4(PR_VertexColor(v.color.rgb) * _Bright, 1);
            o.fog = ComputeFogFactor(o.positionCS.z);
            o.fade = fade;
            return o;
        }

        // alpha test, then the impostor's share of the near/far dither (impostor where dither < fade)
        half4 ImpostorTexel(Varyings i) {
            half4 c = SAMPLE_TEXTURE2D_ARRAY(_Atlas, sampler_Atlas, i.uv.xy, i.uv.z);
            clip(c.a - _Cutoff);
            if (i.fade < 1) clip(i.fade - PR_Dither(i.positionCS.xy) - 1e-4);
            return c;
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
                half4 c = ImpostorTexel(i);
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
                ImpostorTexel(i);
                return 0;
            }
            ENDHLSL
        }
    }
}
