// The dynamic-stage engine's quads: unlit, vertex-coloured, alpha-blended (additive for the particles, through
// _SrcBlend and _DstBlend), with the texture coordinate divided by its third component per pixel. NextSekaiQuadMesh
// writes (u q, v q, q) for each corner of a quad, which interpolates a trapezoid the way a perspective plane would,
// instead of folding the texture along the diagonal.
Shader "Sekai/NextSekai/Quad"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination Blend", Float) = 10
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend [_SrcBlend] [_DstBlend]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0

            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float4 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float4 texcoord : TEXCOORD0;
            };

            sampler2D _MainTex;

            v2f vert(appdata_t v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.texcoord = v.texcoord;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 tex = tex2D(_MainTex, i.texcoord.xy / i.texcoord.z);
                fixed light = dot(tex.rgb, fixed3(0.299, 0.587, 0.114));
                fixed3 styled = lerp(0, i.color.rgb, saturate(light * 2));
                styled = lerp(styled, 1, saturate(light * 2 - 1));
                fixed3 rgb = lerp(tex.rgb * i.color.rgb, styled, i.texcoord.w);
                return fixed4(rgb, tex.a * i.color.a);
            }
            ENDCG
        }
    }
}
