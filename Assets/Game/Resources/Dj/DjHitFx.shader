Shader "OpenSekai/DJ/HitFX"
{
    Properties
    {
        [PerRendererData] _MainTex ("UI", 2D) = "white" {}
        _Star ("Star", 2D) = "black" {}
        _Flare ("Flare", 2D) = "black" {}
        _Shock ("Shock", 2D) = "black" {}
        _Spark ("Spark", 2D) = "black" {}
        _Slash ("Slash", 2D) = "black" {}
        _Aura ("Distortion", 2D) = "gray" {}
        _Noise ("Dissolve", 2D) = "white" {}
        _Glint ("Glint", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask RGB
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _Star, _Flare, _Shock, _Spark, _Slash, _Aura, _Noise, _Glint;
            struct Input { float4 position:POSITION; float2 uv:TEXCOORD0; half4 color:COLOR; };
            struct Output { float4 position:SV_POSITION; float4 data:TEXCOORD0; half4 color:COLOR; };
            Output vert(Input v)
            {
                Output o;
                o.position = UnityObjectToClipPos(v.position);
                float2 meta = floor(v.uv * .5);
                o.data = float4(v.uv - meta * 2, meta.x, meta.y / 100);
                o.color = v.color;
                return o;
            }
            half4 frag(Output i):SV_Target
            {
                float2 uv = i.data.xy;
                float id = i.data.z;
                float age = i.data.w;
                half mask;
                half rim = 0;
                if (id < .5) mask = tex2D(_Star, uv).r;
                else if (id < 1.5) mask = tex2D(_Flare, uv).r;
                else if (id < 2.5) mask = tex2D(_Shock, uv).r;
                else if (id < 3.5) mask = tex2D(_Spark, uv).r;
                else if (id < 4.5)
                {
                    // Advect the aura along the local blade and erode its trailing edge first.
                    float2 drift = frac(uv * float2(1.45, 1.1) - float2(.72, .36) * age);
                    float2 warp = tex2D(_Aura, drift).rg - .5;
                    float2 p = saturate(uv + warp * (.024 + age * .086));
                    half blade = tex2D(_Slash, p).r;
                    half noise = tex2D(_Noise, p).r;
                    half front = noise + .16 * (uv.x - .5) - age;
                    half keep = smoothstep(-.19, .055, front);
                    mask = blade * keep;
                    rim = blade * (4 * keep * (1 - keep) + .38 * smoothstep(.54, .98, blade) * keep);
                }
                else if (id < 5.5) mask = tex2D(_Glint, uv).a;
                else if (id > 6.5)
                {
                    float2 d = (uv - .5) * 2;
                    half glow = saturate(1 - dot(d, d));
                    mask = glow * glow * glow * glow;
                }
                else mask = 1 - smoothstep(.014, .045, abs(length(uv - .5) - .44));
                half a = saturate(mask * i.color.a);
                half3 light = i.color.rgb * a + rim * i.color.a * half3(.86, .92, 1);
                if (id < .5)
                {
                    light += smoothstep(.46, .94, mask) * i.color.a;
                    light += i.color.rgb * (sqrt(saturate(mask)) - mask) * i.color.a * .56;
                }
                else if (id < 1.5) light += smoothstep(.6, 1, mask) * i.color.a * .52;
                // Preserve a coloured edge on white notes. Other layers use additive light.
                return half4(light, id < .5 ? a * .88 : 0);
            }
            ENDCG
        }
    }
}
