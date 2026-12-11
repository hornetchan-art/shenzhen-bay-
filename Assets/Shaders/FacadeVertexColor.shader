Shader "ShenzhenBay/FacadeVertexColor" {
    Properties { _MainTex ("Facade", 2D) = "white" {} }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Lambert vertex:vert
        sampler2D _MainTex;
        struct Input { float2 uv_MainTex; float4 color; };
        void vert(inout appdata_full v, out Input o) {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.color = v.color;
        }
        void surf(Input IN, inout SurfaceOutput o) {
            o.Albedo = tex2D(_MainTex, IN.uv_MainTex).rgb * IN.color.rgb;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
