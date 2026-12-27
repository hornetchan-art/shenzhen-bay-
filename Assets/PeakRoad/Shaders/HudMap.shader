// The HUD minimap (MiniMap.cs), drawn by IMGUI with Graphics.DrawTexture: the coverage texture
// (r minor roads, g major roads, b route, a water; road values are distances clamped to a ramp,
// see MiniMap.Stroke) turned with the car's heading around the car, coloured like Apple Maps'
// dark mode, with the panel's rounded corners cut out.
//   _Car  xy: the car in texture UV, zw: cos, sin of the heading
//   _View x: the view's width in UV, y: the rect's aspect (w / h), zw: the car in the rect (0..1, y up)
//   _Rect xy: the rect in pixels, z: corner radius in pixels, w: opacity
Shader "PeakRoad/HudMap" {
    Properties {
        _MainTex ("Coverage", 2D) = "black" {}
        _Land ("Land", Color) = (0.165, 0.173, 0.196, 1)
        _Water ("Water", Color) = (0.106, 0.165, 0.247, 1)
        _Minor ("Minor roads", Color) = (0.42, 0.43, 0.47, 1)
        _Major ("Major roads", Color) = (0.72, 0.73, 0.76, 1)
        _Route ("Route", Color) = (0.04, 0.52, 1, 1)
        _RouteEdge ("Route edge", Color) = (0.36, 0.67, 1, 1)
        _Thresh ("Line thresholds", Vector) = (0.5, 0.5, 0.5, 0.2)
    }
    SubShader {
        Tags { "Queue" = "Overlay" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Car, _View, _Rect, _Thresh;
            half4 _Land, _Water, _Minor, _Major, _Route, _RouteEdge;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata v) {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            // a clamped distance ramp -> a sharp, anti-aliased edge at threshold t
            float Edge(float c, float t) {
                float w = max(fwidth(c), 1e-3) * 0.75;
                return smoothstep(t - w, t + w, c);
            }

            float RoundRect(float2 p, float2 b, float r) {
                float2 q = abs(p) - b + r;
                return length(max(q, 0)) + min(max(q.x, q.y), 0) - r;
            }

            half4 frag(v2f i) : SV_Target {
                float2 l = i.uv - _View.zw;                              // from the car, in rect units
                float2 m = float2(l.x, l.y / _View.y) * _View.x;         // in texture UV (square texels)
                float2 uv = _Car.xy + float2(m.x * _Car.z + m.y * _Car.w, m.y * _Car.z - m.x * _Car.w);
                float inside = step(0, uv.x) * step(uv.x, 1) * step(0, uv.y) * step(uv.y, 1);
                float4 c = tex2D(_MainTex, saturate(uv)) * inside;
                half3 col = lerp(_Land.rgb, _Water.rgb, smoothstep(0.3, 0.7, c.a));
                col = lerp(col, _Minor.rgb, Edge(c.r, _Thresh.x));
                col = lerp(col, _Major.rgb, Edge(c.g, _Thresh.y));
                col = lerp(col, _RouteEdge.rgb, Edge(c.b, _Thresh.w));
                col = lerp(col, _Route.rgb, Edge(c.b, _Thresh.z));
                float d = RoundRect((i.uv - 0.5) * _Rect.xy, _Rect.xy * 0.5, _Rect.z);
                return half4(col, saturate(0.5 - d) * _Rect.w);
            }
            ENDCG
        }
    }
}
