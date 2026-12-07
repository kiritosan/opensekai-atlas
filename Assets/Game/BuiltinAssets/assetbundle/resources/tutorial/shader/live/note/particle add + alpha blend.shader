Shader "Sekai/Note/Particles/Additive+AlphaBlend"
{
    Properties
    {
        _MainTex ("Particle Texture", 2D) = "white" {}
        [PerRendererData] _HitFxLayout ("Hit effect scale delta and pivot", Vector) = (0,0,0,0)
        [PerRendererData] _NextRushPalette ("NextRUSH Palette", Color) = (0,0,0,0)
        [PerRendererData] _HitFxMapX ("Screen map row x", Vector) = (1,0,0,0)
        [PerRendererData] _HitFxMapY ("Screen map row y", Vector) = (0,1,0,0)
        [PerRendererData] _HitFxMapW ("Screen map row w", Vector) = (0,0,1,0)
        [Toggle] _UseFlipMatrix ("UseFlipMatrix", Float) = 0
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
        ZTest Always
        Blend One OneMinusSrcAlpha

        Pass
        {
            Name "Default"

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0

            #include "UnityCG.cginc"
            #include "NextRushPalette.cginc"

            struct appdata_t
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float3 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                half blendGate : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _HitFxLayout;
            // A dynamic stage's map of the screen (HitFxScreenMap): rows over device coordinates with y up.
            float4 _HitFxMapX;
            float4 _HitFxMapY;
            float4 _HitFxMapW;
            float _UseFlipMatrix;
            float4x4 _TapEffectViewMatrix;
            float4x4 _TapEffectProjectionMatrix;
            // The stage frame over device coordinates with y up: (scale - 1, shift x, shift y); all zero, the
            // value of an unset global, leaves the effect where it is.
            float4 _LiveStageClip;

            v2f vert(appdata_t v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float4 worldPos = mul(unity_ObjectToWorld, v.vertex);
                worldPos.xy += (worldPos.xy - _HitFxLayout.zw) * _HitFxLayout.xy;
                float4 viewPos = mul(_TapEffectViewMatrix, worldPos);
                float projectionYSign = UNITY_MATRIX_P[1][1] < 0.0 ? -1.0 : 1.0;
                float4x4 tapProjection = _TapEffectProjectionMatrix;
                tapProjection[1] *= projectionYSign;
                float4 customClip = mul(tapProjection, viewPos);
                float4 unityClip = UnityWorldToClipPos(worldPos.xyz);
                float4 clip = lerp(unityClip, customClip, step(0.5, _UseFlipMatrix));
                float3 device = float3(clip.x, clip.y * projectionYSign, clip.w);
                float3 mapped = float3(dot(_HitFxMapX.xyz, device), dot(_HitFxMapY.xyz, device), dot(_HitFxMapW.xyz, device));
                // The stage frame (LiveStageFrame) last: the map above puts the effect on the designed stage, with
                // a dynamic stage's perspective, and the frame then scales and moves that picture like the stage.
                mapped.xy = (1.0 + _LiveStageClip.x) * mapped.xy + _LiveStageClip.yz * mapped.z;
                clip.x = mapped.x;
                clip.y = mapped.y * projectionYSign;
                // Keep homogeneous w = mapped.z so GPU near-plane clipping and rasterisation stay projective-linear
                // when _HitFxMapW has perspective tilt (ZWrite Off / ZTest Always makes depth itself unused).
                clip.z = 0.5 * mapped.z;
                clip.w = mapped.z;
                o.vertex = clip;
                o.color = v.color;
                o.texcoord = TRANSFORM_TEX(v.texcoord.xy, _MainTex);
                o.blendGate = v.texcoord.z;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 color = tex2D(_MainTex, i.texcoord) * i.color;
                color.rgb = nextRushColor(color.rgb);
                fixed originalAlpha = color.a;
                color.rgb *= originalAlpha;
                color.a = originalAlpha * step(i.blendGate, 0.5);
                return color;
            }
            ENDCG
        }
    }
}
