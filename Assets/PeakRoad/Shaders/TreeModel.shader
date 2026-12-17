// Near 3D trees (URP, GPU instancing: TreeModels.cs draws one Graphics.DrawMeshInstanced per
// variant). Mobile models made in Blender from CC0 Poly Haven trees (tree_models.py): textured
// leaf cards and a decimated trunk, unlit, with the sky light baked into the vertex colours.
// Inside the near radius the model shows where the dither threshold >= fade and
// PeakRoad/TreeImpostorHD where it is < fade, so the two cross-fade without gaps or doubles.
//   POSITION  object space, origin at the trunk base
//   TEXCOORD0 xy = uv (bark repeats), z = slice of tree_parts_4x5
//   COLOR     baked light x leaf colour (linear)
//   _TreeTint per instance (linear)
Shader "PeakRoad/TreeModel" {
    Properties {
        [NoScaleOffset] _Parts ("Leaf sprites and bark", 2DArray) = "" {}
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.45
        _Bright ("Brightness", Float) = 1
        _NearFade ("Near models: fade start, end (m)", Vector) = (0, 0, 0, 0)
    }
    SubShader {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        HLSLINCLUDE
        #pragma require 2darray
        #include "PeakRoadURP.hlsl"
        TEXTURE2D_ARRAY(_Parts); SAMPLER(sampler_Parts);
        CBUFFER_START(UnityPerMaterial)
            half _Cutoff;
            float _Bright;
            float4 _NearFade;
        CBUFFER_END
        UNITY_INSTANCING_BUFFER_START(TreeProps)
            UNITY_DEFINE_INSTANCED_PROP(float, _TreeTint)
        UNITY_INSTANCING_BUFFER_END(TreeProps)
        struct Attributes {
            float4 positionOS : POSITION; float3 uv : TEXCOORD0; half4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings { float4 positionCS : SV_POSITION; float3 uv : TEXCOORD0; half3 light : COLOR; half fog : TEXCOORD1; float fade : TEXCOORD2; };

        Varyings ModelVertex(Attributes v) {
            Varyings o;
            UNITY_SETUP_INSTANCE_ID(v);
            float3 origin = TransformObjectToWorld(float3(0, 0, 0));
            float d = length((origin - _WorldSpaceCameraPos).xz);
            float fade = _NearFade.y > _NearFade.x ? saturate((d - _NearFade.x) / (_NearFade.y - _NearFade.x)) : 1;
            o.positionCS = fade >= 1 ? float4(2, 2, 2, 1) : TransformObjectToHClip(v.positionOS.xyz);   // the impostor only
            o.uv = v.uv;
            o.light = v.color.rgb * (UNITY_ACCESS_INSTANCED_PROP(TreeProps, _TreeTint) * _Bright);
            o.fog = ComputeFogFactor(o.positionCS.z);
            o.fade = fade;
            return o;
        }

        // alpha test, then the model's share of the near/far dither (model where dither >= fade)
        half4 ModelTexel(Varyings i) {
            half4 c = SAMPLE_TEXTURE2D_ARRAY(_Parts, sampler_Parts, i.uv.xy, i.uv.z);
            clip(c.a - _Cutoff);
            if (i.fade > 0) clip(PR_Dither(i.positionCS.xy) - i.fade);
            return c;
        }
        ENDHLSL

        Pass {
            Name "Unlit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex ModelVertex
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            half4 frag(Varyings i) : SV_Target {
                half4 c = ModelTexel(i);
                return half4(MixFog(c.rgb * i.light, i.fog), 1);
            }
            ENDHLSL
        }

        Pass {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex ModelVertex
            #pragma fragment frag
            #pragma multi_compile_instancing
            half4 frag(Varyings i) : SV_Target {
                ModelTexel(i);
                return 0;
            }
            ENDHLSL
        }
    }
}
