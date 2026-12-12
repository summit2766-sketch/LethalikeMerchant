Shader "Dungeon Merchant/Mercenary Tavern"
{
    Properties
    {
        _MainTex ("Baked colour and lighting", 2D) = "white" {}
        _Exposure ("Brightness", Range(0.25,2)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Exposure;
            struct Varyings { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(float4 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(vertex);
                o.uv = uv;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                return half4(tex2D(_MainTex, i.uv).rgb * _Exposure, 1);
            }
            ENDCG
        }
    }
}
