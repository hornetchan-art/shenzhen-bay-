// Realistic trees as impostors: each tree is one quad that turns to face the camera
// (around the vertical axis) and shows whichever of 8 pre-rendered views of a CC0 Poly
// Haven tree matches the viewing direction. Views were rendered in Blender (Cycles) with
// soft sky light; atlas rows = species, columns = views.
//   POSITION  tree base (world, the chunk object sits at the origin)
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
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Cull Off
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Cutoff, _Views, _Rows, _Bright;
            struct appdata { float4 vertex : POSITION; float4 uv : TEXCOORD0; float4 uv1 : TEXCOORD1; fixed4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; UNITY_FOG_COORDS(1) };

            v2f vert(appdata v) {
                v2f o;
                float3 base = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)).xyz;
                float3 toCam = _WorldSpaceCameraPos - base; toCam.y = 0;
                toCam /= max(length(toCam), 1e-3);
                // viewer's right in Unity's left-handed frame: Cross(up, forward), forward = -toCam
                float3 right = cross(float3(0, 1, 0), -toCam);
                float3 wp = base + right * (v.uv.x * v.uv.z) + float3(0, 1, 0) * (v.uv.y * v.uv.w);
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                // Blender view k was shot from direction (sin a, -cos a) with a = k * 45 deg;
                // in Unity (x east, z north) the tree->camera heading is phi = atan2(dx, dz),
                // so a = pi - (phi - rotation).
                float phi = atan2(toCam.x, toCam.z);
                float a = 3.14159265 - (phi - v.uv1.y);
                float k = fmod(round(a / (6.2831853 / _Views)) + _Views * 16, _Views);
                o.uv = float2((k + v.uv.x + 0.5) / _Views, 1 - (v.uv1.x + 1 - v.uv.y) / _Rows);
                o.color = v.color * _Bright;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target {
                fixed4 c = tex2D(_MainTex, i.uv);
                clip(c.a - _Cutoff);
                c.rgb *= i.color.rgb;
                UNITY_APPLY_FOG(i.fogCoord, c);
                return fixed4(c.rgb, 1);
            }
            ENDCG
        }
    }
}
