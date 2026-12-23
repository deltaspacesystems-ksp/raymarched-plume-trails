// THE PLATES OF RIME that fall off a cold tank (IceFall.cs). Thin ice lets the light through: the side away from the sun is only a little darker than the lit one.
Shader "RaymarchedPlumeTrails/IceFall"
{
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Ice addshadow
        #pragma target 3.0
        struct Input { float3 worldPos; };
        half4 LightingIce(SurfaceOutput s, half3 lightDir, half atten)
        {
            return half4(s.Albedo * _LightColor0.rgb * (atten * (0.45 + 0.55 * abs(dot(s.Normal, lightDir)))), 1.0);
        }
        void surf(Input IN, inout SurfaceOutput o) { o.Albedo = half3(0.86, 0.91, 0.96); }
        ENDCG
    }
}
