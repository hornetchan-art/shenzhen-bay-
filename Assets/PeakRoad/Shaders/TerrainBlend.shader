// Rebuilt Peak Road verge: ground texture blended into rock on steep slopes.
// Vertex colour: rgb = tint (darker under canopy), a = rock amount (from slope).
// World-space UVs so chunks tile seamlessly; rock uses a triplanar lookup so steep
// cuttings do not stretch.
Shader "PeakRoad/TerrainBlend" {
    Properties {
        _Ground ("Ground", 2D) = "white" {}
        _Ground2 ("Ground 2", 2D) = "white" {}
        _Rock ("Rock", 2D) = "white" {}
        _Scale ("Metres per tile", Float) = 6
    }
    SubShader {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Lambert vertex:vert fullforwardshadows
        #pragma target 3.0
        sampler2D _Ground, _Ground2, _Rock;
        float _Scale;
        float4 _WorldOrigin;   // floating origin (PeakRoadGame): texture coordinates stay in world metres
        struct Input { float3 worldPos; float3 worldNormal; float4 color; };
        void vert(inout appdata_full v, out Input o) {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.color = v.color;
        }
        void surf(Input IN, inout SurfaceOutput o) {
            float3 p = (IN.worldPos + _WorldOrigin.xyz) / _Scale;
            // two ground textures at different scales break up visible tiling
            float3 g1 = tex2D(_Ground, p.xz).rgb;
            float3 g2 = tex2D(_Ground2, p.xz * 0.37 + 0.21).rgb;
            float mixG = saturate(tex2D(_Ground2, p.xz * 0.05).g * 2.2 - 0.6);
            float3 ground = lerp(g1, g2, mixG);
            float3 n = abs(normalize(IN.worldNormal));
            n /= (n.x + n.y + n.z);
            float3 rock = tex2D(_Rock, p.zy).rgb * n.x + tex2D(_Rock, p.xz).rgb * n.y + tex2D(_Rock, p.xy).rgb * n.z;
            o.Albedo = lerp(ground, rock, IN.color.a) * IN.color.rgb;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
