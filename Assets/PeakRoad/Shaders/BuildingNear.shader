// Clean building boxes (corridor map): facade texture x vertex colour (measured wall/roof colour).
// Buildings that also have a photomesh model (_Fade = 1) show as boxes only near the camera and very
// far away; in between the photomesh shows (PeakRoad/BuildingFar). The switch is per building,
// from its centre (TEXCOORD1 = x, z in object space), with a dithered cross-fade over 2 * _Band.
Shader "PeakRoad/BuildingNear" {
    Properties {
        _MainTex ("Facade", 2D) = "white" {}
        _Near ("Photomesh from (m)", Float) = 190
        _Far ("Photomesh to (m)", Float) = 1000
        _Band ("Cross-fade half width (m)", Float) = 25
        _Fade ("Has a photomesh model", Float) = 1
    }
    SubShader {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Lambert vertex:vert addshadow
        #pragma target 3.0
        sampler2D _MainTex;
        float _Near, _Far, _Band, _Fade;
        struct Input { float2 uv_MainTex; float4 color : COLOR; float photo; float4 screenPos; };
        void vert(inout appdata_full v, out Input o) {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            float3 c = mul(unity_ObjectToWorld, float4(v.texcoord1.x, 0, v.texcoord1.y, 1)).xyz;
            float d = distance(c.xz, _WorldSpaceCameraPos.xz);
            float f = saturate((d - _Near + _Band) / (2 * _Band)) * saturate((_Far + _Band - d) / (2 * _Band)) * _Fade;
            o.photo = f;
            o.color = v.color;
            if (f >= 0.999) v.vertex.xyz = float3(v.texcoord1.x, 0, v.texcoord1.y);   // whole building collapses: nothing drawn
        }
        void surf(Input IN, inout SurfaceOutput o) {
            float2 px = IN.screenPos.xy / max(IN.screenPos.w, 1e-5) * _ScreenParams.xy;
            float n = frac(52.9829189 * frac(dot(floor(px), float2(0.06711056, 0.00583715))));
            clip(n - IN.photo);
            o.Albedo = tex2D(_MainTex, IN.uv_MainTex).rgb * IN.color.rgb;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
