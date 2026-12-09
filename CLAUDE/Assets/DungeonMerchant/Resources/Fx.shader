// 화면 효과: 밝은 곳 번짐, 가장자리 어둡게, 색감, 잔 알갱이. Looks.cs의 Fx가 쓴다.
Shader "Hidden/DM/Fx"
{
    Properties { _MainTex ("", 2D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex; float4 _MainTex_TexelSize;
        sampler2D _Bloom;
        float _Threshold, _BloomPower, _Vignette, _Grain, _Exposure, _Saturation, _Gamma;
        float4 _Tint;

        half4 Blur(float2 uv, float spread)
        {
            float4 o = _MainTex_TexelSize.xyxy * float4(-1, -1, 1, 1) * spread;
            return (tex2D(_MainTex, uv + o.xy) + tex2D(_MainTex, uv + o.zy) + tex2D(_MainTex, uv + o.xw) + tex2D(_MainTex, uv + o.zw)) * 0.25;
        }

        half4 fragBright(v2f_img i) : SV_Target
        {
            half4 c = Blur(i.uv, 1.0);
            half top = max(c.r, max(c.g, c.b));
            c.rgb *= max(top - _Threshold, 0) / max(top, 0.0001);
            c.rgb = min(c.rgb, 4.0);
            return c;
        }

        half4 fragDown(v2f_img i) : SV_Target { return Blur(i.uv, 1.0); }
        half4 fragUp(v2f_img i) : SV_Target { return Blur(i.uv, 0.5); }

        half4 fragFinal(v2f_img i) : SV_Target
        {
            half3 c = tex2D(_MainTex, i.uv).rgb * _Exposure;
            c += tex2D(_Bloom, i.uv).rgb * _BloomPower;
            half grey = dot(c, half3(0.299, 0.587, 0.114));
            c = lerp(grey.xxx, c, _Saturation) * _Tint.rgb;
            float2 d = i.uv - 0.5;
            c *= saturate(1.0 - _Vignette * dot(d, d) * 2.0);
            float n = frac(sin(dot(i.uv * _ScreenParams.xy + _Time.y * 61.0, float2(12.9898, 78.233))) * 43758.5453);
            c += (n - 0.5) * _Grain;
            c = pow(saturate(c), _Gamma);   // 밝기 설정: 어두운 곳부터 들어 올린다
            return half4(c, 1);
        }
        ENDCG

        Pass { CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragBright
            ENDCG }
        Pass { CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragDown
            ENDCG }
        Pass { Blend One One
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragUp
            ENDCG }
        Pass { CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragFinal
            ENDCG }
    }
    Fallback Off
}
