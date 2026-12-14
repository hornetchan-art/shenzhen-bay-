// LandsD photomesh buildings (corridor map): shown only between _Near and _Far from the camera
// (up close the photomesh looks melted; PeakRoad/BuildingNear draws clean boxes there). Per
// building from its centre (TEXCOORD1), dithered to complement BuildingNear exactly.
Shader "PeakRoad/BuildingFar" {
    Properties {
        _MainTex ("Photo", 2D) = "white" {}
        _Near ("From (m)", Float) = 190
        _Far ("To (m)", Float) = 1000
        _Band ("Cross-fade half width (m)", Float) = 25
    }
    SubShader {
        Tags { "RenderType" = "Opaque" }
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Near, _Far, _Band;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float2 c : TEXCOORD1; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float photo : TEXCOORD1; UNITY_FOG_COORDS(2) };
            v2f vert(appdata v) {
                v2f o;
                float3 c = mul(unity_ObjectToWorld, float4(v.c.x, 0, v.c.y, 1)).xyz;
                float d = distance(c.xz, _WorldSpaceCameraPos.xz);
                o.photo = saturate((d - _Near + _Band) / (2 * _Band)) * saturate((_Far + _Band - d) / (2 * _Band));
                float4 p = v.vertex;
                if (o.photo <= 0.001) p.xyz = float3(v.c.x, 0, v.c.y);              // whole building collapses
                o.pos = UnityObjectToClipPos(p);
                o.uv = v.uv;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target {
                float n = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(0.06711056, 0.00583715))));
                clip(i.photo - n - 1e-4);
                fixed4 col = tex2D(_MainTex, i.uv);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }
    }
}
