// The moving stages the shop sells, drawn on the sprite that otherwise shows the default stage (default.png). They
// use that picture's own coordinates: 2048 x 2048, y down, the lane ending at (1024, 516); see
// docs/plans/live-backgrounds.md. Everything is a function of _StageTime, the stage's own clock: it runs from the
// music-info page until the scene is left and stops only while the live is paused. The project renders in gamma space, so the colours are the interface's tokens
// as written.
//
// Layered rendering: Pass 1 bakes only the soft low-frequency background glow into a small 256x256 RenderTexture
// (_StageGlowTex, baked once for static-glow stages and refreshed lazily for deepSpace's slow-drifting clouds),
// while Pass 0 renders all crisp thin lines, stars, rings, and frames at native resolution on top of it.
Shader "OpenSekai/Live/Stage"
{
    Properties
    {
        [PerRendererData] _MainTex ("Default stage", 2D) = "black" {}
        _StageGlowTex ("Baked glow layer", 2D) = "black" {}
        _UseGlowTex ("Sample baked glow texture", Float) = 0
        _StageMode ("1 deep space, 2 aurora plain, 3 orbit tunnel, 4 prism corridor", Float) = 1
        _StageTime ("Stage clock in seconds", Float) = 0
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    sampler2D _StageGlowTex;
    float _UseGlowTex;
    float _StageMode;
    float _StageTime;

    struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
    struct v2f
    {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
        fixed4 color : COLOR;
        // Per-frame time-only values computed once per vertex instead of per pixel.
        // stageA: (sin(sway), cos(sway * 1.3), cos(sway * 0.8), 0)
        // stageB: (moon.x, moon.y, 1.0 - moonBehind, 0)
        float4 stageA : TEXCOORD1;
        float4 stageB : TEXCOORD2;
    };

    static const float PI = 3.14159265;
    static const float INV_TWO_PI = 0.15915494;
    static const float2 FAR = float2(1024.0, 516.0);
    static const float LANE_SLOPE = 7.14 / 8.42;
    static const float PLANET_RADIUS = 104.0;
    static const float2 PLANET_AXES = float2(222.0, 52.0);
    // cos(-0.32) and sin(-0.32)
    static const float TILT_C = 0.94923542;
    static const float TILT_S = -0.31456656;

    // How far apart the frames of the two ways through stand, and how many pass a second. A note crosses the
    // lane in well under a second; a frame takes about three to come from the cover card to the screen's edge.
    static const float TUNNEL_REACH = 3200.0, TUNNEL_SPEED = 0.8;
    static const float CORRIDOR_REACH = 2800.0, CORRIDOR_SPEED = 0.9;
    // How much of each stage's light is kept over the ground colour. At full strength they drew the eye
    // away from the notes; the planet is the only part of deep space that did, and the aurora plain was dark enough.
    static const half TUNNEL_CALM = 0.68h, CORRIDOR_CALM = 0.42h, PLANET_CALM = 0.45h;

    static const half3 GROUND = half3(12, 15, 20) / 255.0h;
    static const half3 PERIWINKLE = half3(120, 156, 255) / 255.0h;
    static const half3 VIOLET = half3(172, 146, 255) / 255.0h;
    static const half3 ROSE = half3(255, 150, 210) / 255.0h;
    static const half3 TEAL = half3(110, 214, 192) / 255.0h;
    static const half3 GLOW_BLUE = half3(37, 52, 92) / 255.0h;
    static const half3 GLOW_VIOLET = half3(62, 46, 108) / 255.0h;
    static const half3 GLOW_ROSE = half3(92, 42, 78) / 255.0h;
    static const half3 PRISM_PINK = half3(255, 146, 214) / 255.0h;
    static const half3 PRISM_VIOLET = half3(186, 158, 255) / 255.0h;
    static const half3 PRISM_CYAN = half3(112, 224, 255) / 255.0h;

    v2f vertStage(appdata v)
    {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.uv = v.uv;
        o.color = v.color;

        float sway = _StageTime * 0.05;
        o.stageA = float4(sin(sway), cos(sway * 1.3), cos(sway * 0.8), 0.0);

        float around = _StageTime * 0.12;
        float2 moon = float2(cos(around), sin(around)) * PLANET_AXES;
        float2 moonUnrotated = float2(moon.x * TILT_C - moon.y * TILT_S, moon.x * TILT_S + moon.y * TILT_C);
        float moonBehind = step(moon.y, 0.0) * smoothstep(PLANET_RADIUS + 6.0, PLANET_RADIUS - 6.0, length(moonUnrotated));
        o.stageB = float4(moon.x, moon.y, 1.0 - moonBehind, 0.0);
        return o;
    }

    // Sin-free scalar hash (Dave Hoskins) to avoid 5-10 sin() calls per pixel inside stream().
    float hash(float n)
    {
        n = frac(n * 0.1031);
        n *= n + 33.33;
        n *= n + n;
        return frac(n);
    }

    // The interface's round glow: full in the middle, nothing at its rim.
    half light(float2 p, float2 c, float2 r)
    {
        half t = (half)saturate(1.0 - length((p - c) / r));
        return t * t * (3.0h - 2.0h * t);
    }

    // 0 on the lane, 1 well clear of it.
    half laneClear(float2 p)
    {
        float edge = max(0.0, p.y - FAR.y) * LANE_SLOPE;
        return (half)smoothstep(-20.0, 260.0, abs(p.x - FAR.x) - edge);
    }

    half3 prism(float t)
    {
        half k = (half)(1.0 - abs(frac(t) * 2.0 - 1.0));
        return k < 0.5h ? lerp(PRISM_PINK, PRISM_VIOLET, k * 2.0h) : lerp(PRISM_VIOLET, PRISM_CYAN, k * 2.0h - 1.0h);
    }

    half3 brand(float t)
    {
        return t < 0.55 ? PERIWINKLE : t < 0.86 ? VIOLET : ROSE;
    }

    // The ground and the light at the far end that every stage starts from.
    half3 farLight(float2 p, half3 wide, half3 main, half strength)
    {
        half3 c = GROUND;
        c = lerp(c, wide, 0.36h * strength * light(p, FAR, float2(1500.0, 1080.0)));
        c = lerp(c, main, 0.58h * strength * light(p, FAR - float2(0.0, 30.0), float2(1220.0, 780.0)));
        c = lerp(c, PERIWINKLE, 0.11h * strength * light(p, FAR, float2(800.0, 380.0)));
        return c;
    }

    // Low-frequency dark glow layer for each stage, safe to bake into a small 256x256 RT.
    half3 evaluateGlow(float2 p, float4 stageA)
    {
        if (_StageMode < 1.5)
        {
            half3 c = farLight(p, GLOW_VIOLET, GLOW_BLUE, 0.88h);
            c = lerp(c, GLOW_VIOLET, 0.6h * light(p, float2(1720.0 + 40.0 * stageA.x, 820.0 + 30.0 * stageA.y), float2(700.0, 520.0)));
            c = lerp(c, GLOW_ROSE, 0.34h * light(p, float2(300.0 + 50.0 * stageA.z, 1380.0), float2(760.0, 460.0)));
            return c;
        }
        if (_StageMode < 2.5)
        {
            half3 c = farLight(p, GLOW_VIOLET, GLOW_BLUE, 0.74h);
            c = lerp(c, GLOW_ROSE, 0.2h * light(p, float2(FAR.x, 1580.0), float2(1150.0, 400.0)));
            return c;
        }
        if (_StageMode < 3.5)
        {
            half3 c = farLight(p, GLOW_VIOLET, GLOW_BLUE, 0.9h);
            c = lerp(c, GLOW_ROSE, 0.2h * light(p, float2(FAR.x, 1580.0), float2(1150.0, 400.0)));
            return c;
        }
        else
        {
            half3 c = farLight(p, GLOW_VIOLET * 0.8h, GLOW_BLUE * 0.8h, 0.7h);
            c = lerp(c, GLOW_ROSE, 0.16h * light(p, float2(FAR.x, 1580.0), float2(1150.0, 400.0)));
            return c;
        }
    }

    // Round-ended points of light streaming away from the far end. Reuses precomputed r and turn
    // (atan2(d.y, d.x) / (2*PI) + 0.5) so callers never evaluate atan2 or length twice per pixel.
    half stream(float r, float turn, float slices, float speed, float stretch, float seed, out float tone)
    {
        float slice = floor(turn * slices);
        float h = hash(slice + seed * 71.0);
        tone = hash(slice * 3.7 + seed);
        float at = (slice + 0.25 + 0.5 * hash(slice * 1.9 + seed)) / slices;
        float travel = frac(h + _StageTime * speed * (0.6 + 0.8 * hash(slice * 5.3 + seed)));
        float head = 170.0 * exp(travel * 2.7);
        float size = 1.2 + 1.6 * hash(slice * 9.1 + seed);
        float tail = head * stretch;
        float across = abs(turn - at) * 2.0 * PI * r;
        float along = head - r;
        float body = smoothstep(size + 1.2, size - 0.2, across) * step(0.0, along) * saturate(1.0 - along / max(tail, 1.0));
        float tip = smoothstep(size + 1.2, size - 0.2, length(float2(across, along)));
        float fade = smoothstep(0.0, 0.25, travel) * smoothstep(1.0, 0.85, travel);
        return (half)(max(body * 0.8, tip) * fade * (0.25 + 0.75 * hash(slice * 2.3 + seed)));
    }

    // A way through frames standing one behind the other: the depth a pixel looks at, the frame nearest to
    // it, and how far from that frame's line the pixel is, in pixels. metric is the pixel's apart from the
    // far end in the frame's own shape (a circle, a square, a diamond).
    void frames(float metric, float reach, float speed, out float id, out float apart, out float behind)
    {
        float depth = reach / max(metric, 1.0) + _StageTime * speed;
        id = floor(depth + 0.5);
        float offset = depth - id;
        apart = abs(offset) * metric * metric / reach;
        behind = offset;
    }

    // ---------------------------------------------------------------- 1: deep space

    half3 deepSpace(float2 p, half3 baseGlow, float4 stageB)
    {
        float2 d = p - FAR;
        float r = length(d);
        float turn = atan2(d.y, d.x) * INV_TWO_PI + 0.5;
        half open = laneClear(p);
        half3 c = baseGlow;

        float tone;
        half stars = stream(r, turn, 150.0, 0.035, 0.03, 1.0, tone);
        c += lerp(half3(1.0h, 1.0h, 1.0h), brand(tone), 0.6h) * stars * 0.75h * (0.25h + 0.75h * open);
        stars = stream(r, turn, 90.0, 0.06, 0.06, 2.0, tone);
        c += lerp(half3(1.0h, 1.0h, 1.0h), brand(tone), 0.5h) * stars * 0.9h * (0.25h + 0.75h * open);

        // The planet: a tinted disc, one lighter band, a ring as a line and a satellite on it.
        // Skip >92% of pixels outside the planet+ring+moon bounding box.
        float2 q = p - float2(300.0, 1000.0);
        if (abs(q.x) < 280.0 && abs(q.y) < 280.0)
        {
            float qLen = length(q);
            half disc = (half)smoothstep(PLANET_RADIUS + 1.0, PLANET_RADIUS - 1.0, qLen);
            float2 e = float2(q.x * TILT_C + q.y * TILT_S, q.y * TILT_C - q.x * TILT_S);
            float k0 = length(e / PLANET_AXES), k1 = length(e / (PLANET_AXES * PLANET_AXES));
            float ringDistance = abs(k0 * (k0 - 1.0) / max(k1, 1e-5));
            half front = (half)step(0.0, e.y);
            half ring = (half)smoothstep(2.4, 0.8, ringDistance) * lerp(1.0h - disc, 1.0h, front);
            half3 face = lerp(half3(0.16h, 0.2h, 0.42h), half3(0.3h, 0.27h, 0.6h), (half)saturate(0.5 - q.y / PLANET_RADIUS * 0.5));
            half band = (half)(smoothstep(9.0, 7.0, abs(e.y + 27.0)) * 0.5 + smoothstep(4.0, 2.5, abs(e.y - 41.0)) * 0.35);
            half3 sky = c;
            c = lerp(c, lerp(face, half3(0.5h, 0.52h, 0.86h), band), disc);
            c = lerp(c, lerp(PERIWINKLE, half3(1.0h, 1.0h, 1.0h), 0.35h), disc * (half)smoothstep(3.0, 0.5, abs(qLen - PLANET_RADIUS + 1.5)) * 0.7h);
            c = lerp(c, lerp(VIOLET, half3(1.0h, 1.0h, 1.0h), 0.3h), ring * 0.8h);
            c = lerp(sky, c, PLANET_CALM);
            float moonDistance = length(e - stageB.xy);
            half moonGlow = (half)(smoothstep(5.5, 4.0, moonDistance) + 0.35 * exp(-moonDistance * moonDistance / 220.0));
            c += lerp(PERIWINKLE, half3(1.0h, 1.0h, 1.0h), 0.6h) * moonGlow * (half)stageB.z * PLANET_CALM;
        }
        return c;
    }

    // ---------------------------------------------------------------- 2: aurora plain

    half3 auroraPlain(float2 p, half3 baseGlow)
    {
        float2 d = p - FAR;
        half open = laneClear(p);
        half3 c = baseGlow;

        // The home page's aurora, hanging over the far part of the plain: three ribbons with rays in them.
        // Below y = 1200 both body and rise are effectively zero; skip the 3-layer loop for the lower half.
        if (p.y < 1200.0)
        {
            half3 tints[3] = { PERIWINKLE, VIOLET, ROSE };
            for (int i = 0; i < 3; i++)
            {
                float fi = float(i);
                float middle = 640.0 + fi * 96.0 + 46.0 * sin(p.x * 0.0041 + _StageTime * 0.13 + fi * 1.7)
                    + 22.0 * sin(p.x * 0.0093 - _StageTime * 0.09 + fi * 3.1);
                float height = 70.0 + 26.0 * sin(p.x * 0.0027 + fi * 2.3 + _StageTime * 0.05);
                float dy = (p.y - middle) / height;
                half body = (half)exp(-(dy * dy));
                half rise = (half)(smoothstep(middle + height * 0.2, middle - height * 2.2, p.y) * smoothstep(middle - height * 3.4, middle - height * 0.4, p.y));
                half rays = (half)(0.62 + 0.38 * sin(p.x * 0.045 + sin(p.x * 0.011 + _StageTime * 0.2 + fi) * 2.0));
                half along = (half)(0.5 + 0.5 * sin(p.x * 0.0036 - _StageTime * 0.07 + fi * 2.1));
                half strength = (i == 2 ? 0.2h : 0.34h) * (0.35h + 0.65h * along);
                c += tints[i] * (body * 0.75h + rise * rays * 0.5h) * strength * (0.35h + 0.65h * open);
            }
        }

        // The plain: the lanes carried on to both sides, and lines across them rolling toward the player.
        float below = max(d.y, 1.0);
        float lanes = abs(d.x) / (below * LANE_SLOPE) * 6.0;
        float laneLine = abs(lanes - floor(lanes + 0.5)) * below * LANE_SLOPE / 6.0;
        float outside = smoothstep(5.6, 6.4, lanes) * smoothstep(34.0, 20.0, lanes);
        float id, apart, behind;
        frames(below, 2600.0, 1.1, id, apart, behind);
        half nearer = (half)smoothstep(60.0, 420.0, d.y);
        half edgeFade = (half)smoothstep(1700.0, 500.0, abs(d.x));
        half laneMask = (half)smoothstep(5.2, 6.6, lanes);
        half grid = (half)max(smoothstep(1.8, 0.5, laneLine) * outside, smoothstep(2.0, 0.6, apart) * laneMask) * nearer;
        half3 stroke = lerp(PERIWINKLE, VIOLET, (half)saturate(d.y / 900.0));
        c += stroke * grid * 0.34h * edgeFade;
        // Every fourth line across is the page's accent.
        half accent = frac(id * 0.25 + 0.125) < 0.25 ? 1.0h : 0.0h;
        c += ROSE * accent * (half)smoothstep(2.6, 0.8, apart) * laneMask * nearer * 0.26h * edgeFade;
        return c;
    }

    // ---------------------------------------------------------------- 3: orbit tunnel

    half3 orbitTunnel(float2 p, half3 baseGlow)
    {
        float2 d = p - FAR;
        float r = length(d);
        half open = laneClear(p);
        half3 c = baseGlow;

        float id, apart, behind;
        frames(r, TUNNEL_REACH, TUNNEL_SPEED, id, apart, behind);
        float tone = hash(id * 7.3);
        half3 ink = tone < 0.62 ? PERIWINKLE : VIOLET;
        float angle = atan2(d.y, d.x);
        float turn = angle * INV_TWO_PI + 0.5;
        // Each ring turns at its own pace; its light is strongest where its satellite is.
        float at = hash(id * 3.1) * 2.0 * PI + _StageTime * (hash(id * 5.7) - 0.5) * 0.5;
        half cosAlign = (half)(0.5 + 0.5 * cos(angle - at));
        half along = 0.3h + 0.7h * (cosAlign * cosAlign);
        half arrive = (half)(smoothstep(300.0, 640.0, r) * smoothstep(2100.0, 1500.0, r));
        float width = 1.1 + r * 0.0016;
        half ring = (half)smoothstep(width + 1.2, width - 0.2, apart);
        // The finer ring inside it, a little further on.
        float innerDepth = TUNNEL_REACH / max(r, 1.0) + _StageTime * TUNNEL_SPEED - id - 0.06;
        half inner = (half)smoothstep(1.6, 0.4, abs(innerDepth) * r * r / TUNNEL_REACH) * 0.4h;
        half hidden = 0.3h + 0.7h * open;
        c += ink * (ring + inner) * along * arrive * 0.62h * hidden;

        // The satellite: a point with a halo, riding the ring.
        float ringRadius = TUNNEL_REACH / max(id - _StageTime * TUNNEL_SPEED, 0.2);
        float2 satellite = float2(cos(at), sin(at)) * ringRadius;
        float away = length(d - satellite);
        float size = 2.6 + ringRadius * 0.0026;
        c += lerp(ink, half3(1.0h, 1.0h, 1.0h), 0.6h) * (half)(smoothstep(size + 1.0, size - 0.6, away) + 0.5 * exp(-away * away / (size * size * 14.0)))
            * (half)(smoothstep(300.0, 640.0, ringRadius) * smoothstep(2100.0, 1500.0, ringRadius)) * laneClear(FAR + satellite);

        float streamTone;
        half streaks = stream(r, turn, 84.0, 0.11, 0.13, 3.0, streamTone);
        c += lerp(brand(streamTone), half3(1.0h, 1.0h, 1.0h), 0.3h) * streaks * 0.5h * open;
        return c;
    }

    // ---------------------------------------------------------------- 4: prism corridor

    half3 prismCorridor(float2 p, half3 baseGlow)
    {
        float2 d = p - FAR;
        float r = length(d);
        half open = laneClear(p);
        half3 c = baseGlow;

        // Frames alternate between a square and a diamond; both metrics change by one a pixel.
        float square = max(abs(d.x), abs(d.y) * 1.22);
        float diamond = (abs(d.x) + abs(d.y) * 1.22) * 0.7071;
        float idSquare, apartSquare, behindSquare, idDiamond, apartDiamond, behindDiamond;
        frames(square, CORRIDOR_REACH, CORRIDOR_SPEED, idSquare, apartSquare, behindSquare);
        float diamondDepth = CORRIDOR_REACH / max(diamond, 1.0) + _StageTime * CORRIDOR_SPEED + 0.5;
        idDiamond = floor(diamondDepth + 0.5);
        behindDiamond = diamondDepth - idDiamond;
        apartDiamond = abs(behindDiamond) * diamond * diamond / CORRIDOR_REACH;

        float turn = atan2(d.y, d.x) * INV_TWO_PI;
        half arriveSquare = (half)(smoothstep(300.0, 640.0, square) * smoothstep(2000.0, 1450.0, square));
        half arriveDiamond = (half)(smoothstep(300.0, 640.0, diamond) * smoothstep(2000.0, 1450.0, diamond));
        half hidden = 0.3h + 0.7h * open;

        // The pane behind each square frame: a faint sheet that the prism crosses as the frame comes by.
        half pane = (half)(smoothstep(0.0, 0.03, behindSquare) * smoothstep(0.36, 0.0, behindSquare));
        half3 sheen = prism(turn * 2.0 + idSquare * 0.21 + _StageTime * 0.11);
        c += sheen * pane * 0.085h * arriveSquare * hidden;

        float width = 1.2 + square * 0.0016;
        half frame = (half)smoothstep(width + 1.2, width - 0.2, apartSquare);
        c += lerp(sheen, half3(1.0h, 1.0h, 1.0h), 0.25h) * frame * 0.7h * arriveSquare * hidden;

        half3 tint = prism(turn * 2.0 + idDiamond * 0.37 - _StageTime * 0.07 + 0.5);
        float lean = 1.0 + diamond * 0.0012;
        c += lerp(tint, half3(1.0h, 1.0h, 1.0h), 0.15h) * (half)smoothstep(lean + 1.2, lean - 0.2, apartDiamond) * 0.42h * arriveDiamond * hidden;

        // A badge's diamond on each corner of the diamond frames, where they cross the level of the far end.
        float cornerRadius = CORRIDOR_REACH / max(idDiamond - _StageTime * CORRIDOR_SPEED - 0.5, 0.2) / 0.7071;
        float2 corner = float2(sign(d.x) * cornerRadius, 0.0);
        float gem = abs(d.x - corner.x) + abs(d.y - corner.y);
        float gemSize = 5.0 + cornerRadius * 0.006;
        c += half3(1.0h, 1.0h, 1.0h) * (half)(smoothstep(gemSize + 1.2, gemSize - 0.4, gem) * smoothstep(320.0, 660.0, cornerRadius) * smoothstep(2000.0, 1500.0, cornerRadius)) * 0.85h;

        float streamTone;
        half streaks = stream(r, turn + 0.5, 70.0, 0.14, 0.16, 4.0, streamTone);
        c += prism(streamTone) * streaks * 0.42h * open;
        return c;
    }

    half3 calm(half3 c, half kept) { return GROUND + (c - GROUND) * kept; }
    ENDCG

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        // Pass 0: full-resolution crisp stage draw on top of the baked low-res glow layer.
        Pass
        {
            CGPROGRAM
            #pragma vertex vertStage
            #pragma fragment fragSprite
            #pragma target 3.0

            fixed4 fragSprite(v2f i) : SV_Target
            {
                float2 p = float2(i.uv.x, 1.0 - i.uv.y) * 2048.0;
                half3 baseGlow = _UseGlowTex > 0.5
                    ? tex2D(_StageGlowTex, i.uv).rgb
                    : evaluateGlow(p, i.stageA);

                half3 c;
                if (_StageMode < 1.5) c = deepSpace(p, baseGlow, i.stageB);
                else if (_StageMode < 2.5) c = auroraPlain(p, baseGlow);
                else if (_StageMode < 3.5) c = calm(orbitTunnel(p, baseGlow), TUNNEL_CALM);
                else c = calm(prismCorridor(p, baseGlow), CORRIDOR_CALM);

                // Long dark gradients band on a phone without this (sin-free interleaved gradient noise).
                half dither = (half)frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));
                c += (dither - 0.5h) / 255.0h;
                return fixed4(saturate(c) * i.color.rgb, 1.0);
            }
            ENDCG
        }

        // Pass 1: low-resolution (256x256) dark glow bake pass used by Graphics.Blit.
        Pass
        {
            Blend Off

            CGPROGRAM
            #pragma vertex vertStage
            #pragma fragment fragGlowBake
            #pragma target 3.0

            fixed4 fragGlowBake(v2f i) : SV_Target
            {
                float2 p = float2(i.uv.x, 1.0 - i.uv.y) * 2048.0;
                return fixed4(evaluateGlow(p, i.stageA), 1.0);
            }
            ENDCG
        }
    }
}
