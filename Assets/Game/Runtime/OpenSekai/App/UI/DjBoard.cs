using System;
using OpenSekai.Shared.Live.Simulation;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace OpenSekai.App.UI
{
    // One scratch channel can be drawn at one or both sides of the highway.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class DjBoard : MaskableGraphic
    {
        internal DjLayout Layout { get; private set; } = new(DjDeck.Mix, 32);
        internal float Travel { get; private set; } = DjLayout.Travel(10);
        internal void SetSpeed(int speed) => Travel = DjLayout.Travel(speed);
        private float Distance(double seconds, float height) => (float)seconds * height * (1 - Layout.Line) / Travel;
        internal static readonly Color32 Mint = new(71, 243, 205, 255);
        internal static readonly Color32 Pink = new(255, 116, 160, 255);
        private DjArrangement _chart;
        private DjRun _run;
        private double _time;
        private int _first;
        private float _turn;
        private double _brakeAt = double.PositiveInfinity;
        internal bool FinaleComplete => _performance?.FinaleComplete ?? true;
        internal void LastJudged() => _performance?.LastJudged();
        internal void Brake() => _brakeAt = _time;
        private float Rotation => _turn + (float)DiscClock(_time, _brakeAt) * 1.5f;

        internal static double DiscClock(double time, double brakeAt)
        {
            if (time <= brakeAt) return time;
            double t = Math.Min(time - brakeAt, .7);
            return brakeAt + t * (1 - t / 1.4);
        }
        private float _progress;
        private DjLabels _labels;
        private DjLabels _platter;
        private DjOverlay _tap;
        private DjOverlay _scratch;
        private DjOverlay _impactArt;
        private bool _customLane;
        private DjOverlay _alternate;
        private DjOverlay[] _frames;
        private DjGear _gear;
        private DjDiscArt _disc;
        private DjDeckMotion _motion;
        private VideoPlayer _video;
        private DjPerformance _performance;
        private DjSoloClock _soloClock;
        private DjStageLight _light;
        private Image[] _backlights;
        private DjStagePanels _panels;
        private DjStageRhythm _rhythm;
        private static readonly Color32 _violet = new(96, 70, 248, 255);
        internal Sekai.Live.MusicScoreInfo[] Tempo { get; set; }
        internal void React(DjGrade grade, int combo) => _performance?.React(grade, combo);
        private RawImage _leftWing;
        private RawImage _rightWing;
        private Texture _restPose;
        private Texture _strokePose;
        private double _poseUntil;
        private DjKeyArt _keyArt;
        private DjMixEffects _effects;
        private int _heldKeys;
        private double _frameTime;
        private readonly float[] _press = new float[4];
        internal void PauseVideo() => _video?.Pause();
        internal void ResumeVideo() => _video?.Play();

        private void VideoFailed(VideoPlayer player, string message)
        {
            Debug.LogWarning($"DJ wings: {message}");
            player.errorReceived -= VideoFailed;
            player.Stop();
            _video = null;
            _leftWing.uvRect = new Rect(.046f, .056f, .30f, .754f);
            _rightWing.uvRect = new Rect(.676f, .056f, .30f, .754f);
            _leftWing.texture = _rightWing.texture = _restPose;
        }

        internal void ReleaseDeck()
        {
            _effects?.Release();
        }
        private DjOverlay[] _soft;
        private readonly bool[] _ordinary = new bool[5];

        internal static DjBoard Create(RectTransform parent, DjArrangement chart, DjRun run, DjTheme theme, Sprite cover)
        {
            var layout = DjLayout.Current;
            if (theme["dj.lane.beam"] != null && theme["dj.lane.score"] != null)
                layout = new DjLayout(layout.Deck, Mathf.RoundToInt(layout.Width * 100), true);
            var root = LibraryUi.CreateRect("Highway", parent);
            LibraryUi.Stretch(root);
            root.gameObject.AddComponent<Canvas>();
            void Picture(string name, Texture texture, float left, float right, float opacity)
            {
                if (texture == null) return;
                var area = LibraryUi.CreateRect(name, root);
                LibraryUi.Stretch(area);
                area.anchorMin = new Vector2(left, 0);
                area.anchorMax = new Vector2(right, 1);
                var image = area.gameObject.AddComponent<RawImage>();
                image.texture = texture;
                image.raycastTarget = false;
                image.color = new Color(1, 1, 1, opacity);
            }
            DjLabels Disc(string name, Texture texture, float scale)
            {
                if (texture == null) return null;
                var rect = LibraryUi.CreateRect(name, root);
                LibraryUi.Stretch(rect);
                var layer = rect.gameObject.AddComponent<DjLabels>();
                layer.Bind(texture, scale, layout);
                return layer;
            }
            Picture("Stage", theme["dj.background"], 0, 1, .66f);
            RawImage leftWing = null, rightWing = null;
            var lamps = new Image[2];
            var sleeves = new RectTransform[2];
            DjStagePanels panels = null;
            if (theme.Left != null)
            {
                // Recess the illuminated sleeves behind the foreground performers.
                for (int i = 0; i < (layout.Mix ? 2 : 1); i++)
                {
                    float span = layout.WingWidth(i == 0);
                    float x = layout.WingStart(i == 0) + span * .5f;
                    float scale = span / .34f;
                    Color32 accent = i == 0 ? _violet : Pink;
                    void Panel(string name, float offset, float bottom, float width, float top, Color32 color)
                    {
                        var panel = LibraryUi.CreateImage(name, root, color);
                        panel.raycastTarget = false;
                        if (name == "Backlight") lamps[i] = panel;
                        var rect = panel.rectTransform;
                        rect.anchorMin = new Vector2(x + offset * scale, bottom);
                        rect.anchorMax = new Vector2(x + (offset + width) * scale, top);
                        rect.offsetMin = rect.offsetMax = Vector2.zero;
                    }
                    Panel("Wall", -.17f, 0, .34f, 1, new Color32(13, 12, 16, 213));
                    Panel("Cabinet", -.134f, .06f, .268f, .993f, new Color32(3, 3, 6, 255));
                    Panel("Backlight", -.119f, .09f, .238f, .976f, accent);
                    Panel("Glass", -.119f, .09f, .238f, .976f, new Color32(4, 4, 12, 198));
                    if (cover != null)
                    {
                        var poster = LibraryUi.CreateImage("Sleeve", root, new Color32(255, 255, 255, 104));
                        poster.sprite = cover;
                        poster.preserveAspect = true;
                        poster.raycastTarget = false;
                        var r = sleeves[i] = poster.rectTransform;
                        r.anchorMin = new Vector2(x - .119f * scale, .49f);
                        r.anchorMax = new Vector2(x + .119f * scale, .974f);
                        r.offsetMin = r.offsetMax = Vector2.zero;
                        r.localRotation = Quaternion.Euler(0, 0, i == 0 ? 7 : -7);
                    }
                }
                var backdrop = LibraryUi.CreateRect("StagePanels", root);
                LibraryUi.Stretch(backdrop);
                panels = backdrop.gameObject.AddComponent<DjStagePanels>();
                panels.Bind(layout, sleeves);
            }
            DjPerformance actors = null;
            if (theme.Left != null && theme.Right != null)
                actors = new DjPerformance(root, theme, layout);
            else if (theme["dj.background.wings"] is Texture wings)
            {
                RawImage Wing(bool left, float crop)
                {
                    var area = LibraryUi.CreateRect("Wing", root);
                    LibraryUi.Stretch(area);
                    area.anchorMin = new Vector2(layout.WingStart(left), layout.WingBottom);
                    area.anchorMax = new Vector2(layout.WingStart(left) + layout.WingWidth(left), .82f);
                    var image = area.gameObject.AddComponent<RawImage>();
                    image.texture = wings;
                    image.uvRect = new Rect(crop, .056f, .30f, .754f);
                    image.raycastTarget = false;
                    return image;
                }
                leftWing = Wing(true, .046f);
                rightWing = Wing(false, .676f);
            }
            var ripple = theme["dj.record.rest"] == null ? null :
                DjOverlay.Create(root, "ripple", theme["dj.record.ripple"]);
            Picture("Lane", theme["dj.lane"], layout.Left, layout.Right, 1);
            var platter = Disc("Vinyl", theme["dj.record"], .99f);
            var labels = Disc("RecordLabels", theme["dj.record.rest"] == null && theme["dj.record.badge"] == null && cover != null ? cover.texture : null, .425f);
            var tracks = LibraryUi.CreateRect("Tracks", root);
            LibraryUi.Stretch(tracks);
            var board = tracks.gameObject.AddComponent<DjBoard>();
            board.Layout = layout;
            board._backlights = lamps;
            board._panels = panels;
            board._performance = actors;
            board._leftWing = leftWing;
            board._rightWing = rightWing;
            board._restPose = theme["dj.background.wings"];
            board._strokePose = theme["dj.background.stroke"];
            if (leftWing != null && theme.WingVideo != null)
            {
                var video = board._video = tracks.gameObject.AddComponent<VideoPlayer>();
                video.playOnAwake = false;
                video.source = VideoSource.Url;
                video.url = theme.WingVideo;
                video.renderMode = VideoRenderMode.APIOnly;
                video.audioOutputMode = VideoAudioOutputMode.None;
                video.isLooping = true;
                video.skipOnDrop = true;
                video.errorReceived += board.VideoFailed;
                video.Play();
            }
            board.SetSpeed(DjLayout.Speed);
            board.Bind(chart, run, labels);
            board._platter = platter;
            board._customLane = theme["dj.lane"] != null;
            if (theme["dj.record.badge"] != null) board._disc = new DjDiscArt(root, theme);
            board._gear = DjGear.Create(root, theme);
            if (board._gear == null)
            {
                platter?.transform.SetAsLastSibling();
                labels?.transform.SetAsLastSibling();
            }
            if (theme["dj.record.rest"] != null) board._motion = new DjDeckMotion(ripple);
            if (theme["dj.lane.beam"] != null || theme["dj.tap.body"] != null)
                board._keyArt = new DjKeyArt(root, theme);
            board._alternate = DjOverlay.Create(root, "Alternate", theme["dj.tap.alt"]);
            board._tap = DjOverlay.Create(root, "Tap", theme["dj.tap"]);
            board._tap?.Sequence(theme, "dj.tap.light.", 30, 24, true);
            board._alternate?.Sequence(theme, "dj.tap.dark.", 30, 24, true);
            board._scratch = DjOverlay.Create(root, "Scratch", theme["dj.scratch"]);
            board._impactArt = DjOverlay.Create(root, "Impact", theme["dj.impact"]);
            if (theme["dj.impact.1"] != null)
            {
                board._frames = new DjOverlay[14];
                board._frames[0] = board._impactArt;
                for (int i = 1; i < board._frames.Length; i++)
                    board._frames[i] = DjOverlay.Create(root, "Impact" + i, theme["dj.impact." + i]);
            }
            if (theme["dj.impact.soft.0"] != null)
            {
                board._soft = new DjOverlay[14];
                for (int i = 0; i < board._soft.Length; i++)
                    board._soft[i] = DjOverlay.Create(root, "Soft" + i, theme["dj.impact.soft." + i]);
            }
            if (ripple != null) ripple.transform.SetAsLastSibling();
            board._effects = DjMixEffects.Create(root, layout, chart.Keys, board._impact, theme);
            return board;
        }
        private readonly double[] _impact = new double[5];
        private static readonly Vector2[] _circle = BuildCircle();

        private static Vector2[] BuildCircle()
        {
            var points = new Vector2[65];
            for (int i = 0; i < 64; i++)
            {
                float angle = i * Mathf.PI / 32;
                points[i] = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            }
            points[64] = points[0];
            return points;
        }
        private readonly double[] _flash = new double[5];


        internal void Bind(DjArrangement chart, DjRun run, DjLabels labels)
        {
            _labels = labels;
            _soloClock = default;
            _rhythm = default;
            _brakeAt = double.PositiveInfinity;
            _performance?.Reset();
            _light = default;
            _chart = chart;
            _run = run;
            _effects?.ResetMotion();
            _first = 0;
            Array.Clear(_press, 0, _press.Length);
            Array.Fill(_flash, double.NegativeInfinity);
            Array.Fill(_impact, double.NegativeInfinity);
            raycastTarget = false;
        }

        internal void Flash(int lane) => _flash[lane] = Time.unscaledTimeAsDouble + .095;

        internal void Impact(int lane, bool ordinary = false)
        {
            _performance?.Strike(lane, _chart.Keys);
            _impact[lane] = Time.unscaledTimeAsDouble;
            _ordinary[lane] = ordinary;
        }

        internal int AdvancePreview(double time, int beat)
        {
            if (time < _time) _run = new DjRun(_chart);
            _run.Advance(time, null, true);
            return _chart.Notes[beat].Lane;
        }

        internal void Draw(double time, float turn, float progress) =>
            DrawFrame(time, turn, progress, Time.unscaledTimeAsDouble, Time.unscaledDeltaTime);

        internal void DrawFrame(double time, float turn, float progress, double now, float delta)
        {
            if (time < _time)
            {
                _first = 0;
                _light = default;
                _effects?.ResetMotion();
            }
            _frameTime = now;
            _time = time;
            DjStroke stroke = default;
            if (_effects != null)
            {
                _heldKeys = 0;
                int holds = 0;
                var notes = _chart.Notes;
                for (int i = _first; i < notes.Count && notes[i].Start <= time + .25; i++)
                {
                    int lane = notes[i].Lane;
                    if (_run.State(i) != DjGrade.Holding) continue;
                    _effects.Hold(lane, i, _run, now, Distance(notes[i].End - time, 1));
                    if (lane >= _chart.Keys) continue;
                    _heldKeys |= 1 << lane;
                    holds |= lane < _chart.Keys / 2 ? 1 : 2;
                }
                for (int i = 0; i < _chart.Keys; i++)
                    _press[i] = DjKeyArt.Press(_press[i], (float)(now - _flash[i] + .095),
                        (_heldKeys & (1 << i)) != 0, delta);
                stroke = _effects.Draw(_run, now, turn);
                _performance?.Holds(holds);
                bool showLeft = _soloClock.ShowLeft(time, Tempo);
                float left = _chart.Keys == 2 ? _press[0] : Mathf.Max(_press[0], _press[1]);
                float right = _chart.Keys == 2 ? _press[1] : Mathf.Max(_press[2], _press[3]);
                _light.Advance(time, delta, showLeft, stroke.Direction, left, right);
                if (_panels != null)
                {
                    _rhythm.Advance(_chart, time, _soloClock, stroke.Direction);
                    _panels.Draw(_rhythm, _light, showLeft);
                }
                _performance?.Draw(time, stroke, _soloClock, showLeft, _light, _rhythm, _run, _chart.Notes.Count);
                if (_backlights != null && _backlights[0] != null)
                {
                    if (Layout.Mix)
                    {
                        _backlights[0].canvasRenderer.SetAlpha(_light.Left);
                        _backlights[1].canvasRenderer.SetAlpha(_light.Right);
                    }
                    else _backlights[0].color = showLeft ? _violet : Pink;
                }
                if (!Layout.Mix && _leftWing != null)
                {
                    _leftWing.enabled = showLeft;
                    _rightWing.enabled = !showLeft;
                }
            }
            if (_video != null && _video.isPrepared && _video.texture != null)
            {
                if (_leftWing.texture != _video.texture)
                {
                    _leftWing.uvRect = new Rect(0, 0, .5f, 1);
                    _rightWing.uvRect = new Rect(.5f, 0, .5f, 1);
                    _leftWing.texture = _rightWing.texture = _video.texture;
                }
            }
            else if (_leftWing != null && _strokePose != null)
            {
                if (turn != 0) _poseUntil = now + .32;
                var pose = now < _poseUntil ? _strokePose : _restPose;
                if (_leftWing.texture != pose) _leftWing.texture = _rightWing.texture = pose;
            }
            if (_motion == null) _turn += turn;
            else _turn = _motion.Draw(rectTransform.rect, Layout, turn, now, delta, stroke.Start);
            _progress = Mathf.Clamp01(progress);
            if (_labels != null) _labels.Rotate(Rotation);
            if (_platter != null) _platter.Rotate(Rotation);
            if (_tap != null || _scratch != null || _impactArt != null) DrawOverlays();
            SetVerticesDirty();
        }

        private void DrawOverlays()
        {
            _tap?.Animate(_time);
            _alternate?.Animate(_time);
            if (_soft != null) foreach (var frame in _soft) frame?.Clear();
            _tap?.Clear();
            _scratch?.Clear();
            _alternate?.Clear();
            if (_frames == null) _impactArt?.Clear();
            else foreach (var frame in _frames) frame?.Clear();
            var r = rectTransform.rect;
            float side = r.width * Layout.Width, step = r.width * Layout.KeyWidth / _chart.Keys;
            float line = r.height * Layout.Line;
            _disc?.Draw(r, Layout, Rotation, Time.unscaledTimeAsDouble - _impact[_chart.Keys]);
            _keyArt?.Begin(r, Layout, _chart.Keys, _flash, _frameTime, _press);
            _gear?.Draw(r, Layout, _chart.Keys, _flash);
            var notes = _chart.Notes;
            for (int i = _first; i < notes.Count && notes[i].Start <= _time + Travel; i++)
            {
                var note = notes[i];
                bool deck = note.Lane == _chart.Keys;
                var layer = deck ? _scratch : note.Lane % 2 == 1 && _alternate != null ? _alternate : _tap;
                var state = _run.State(i);
                if (layer == null || state > DjGrade.Holding) continue;
                float y = state == DjGrade.Holding ? line : line + Distance(note.Start - _time, r.height);
                if (y < 0 || y > r.height) continue;
                float width = _gear == null ? (deck ? side * .43f : step - 4) : deck ? side * .57f : step * .83f;
                for (int j = 0; j < (deck ? Layout.Count : 1); j++)
                {
                    float x = deck ? r.width * Layout.Center(j) : r.width * Layout.KeyLeft + step * (note.Lane + .5f);
                    if (!deck) _keyArt?.Hold(note.Lane, x, width, y, line + Distance(note.End - _time, r.height), r.height);
                    float height = _gear == null ? r.height * .022f : _alternate != null ? Mathf.Clamp(width * .32f, 26, 52) : 30;
                    layer.Add(new Rect(x - width / 2, y - height / 2, width, height), Color.white);
                }
            }
            if (_impactArt == null || _gear == null) return;
            for (int i = 0; i <= _chart.Keys; i++)
            {
                float age = (float)(Time.unscaledTimeAsDouble - _impact[i]) / .24f;
                if (age >= 1) continue;
                bool deck = i == _chart.Keys;
                float size = (deck ? Layout.Radius(r) * 2 : Mathf.Min(step, 192)) * (.7f + .5f * age);
                for (int j = 0; j < (deck ? Layout.Count : 1); j++)
                {
                    float x = deck ? r.width * Layout.Center(j) : r.width * Layout.KeyLeft + step * (i + .5f);
                    var frames = _ordinary[i] && _soft != null ? _soft : _frames;
                    var fx = frames == null ? _impactArt : frames[Mathf.Clamp((int)(age * 14), 0, 13)] ?? _impactArt;
                    fx.Add(new Rect(x - size / 2, line - size / 2, size, size), new Color(1, 1, 1, 1 - age));
                }
            }
        }

        private Color32 LaneColor(int lane) => _alternate == null ? Mint :
            lane % 2 == 0 ? new Color32(75, 194, 255, 255) : new Color32(240, 106, 255, 255);

        internal bool Held(int lane) => (_heldKeys & (1 << lane)) != 0;

        internal int Lane(float x, float y) => Layout.Lane(x, _chart.Keys, y);

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_chart == null) return;
            Rect r = rectTransform.rect;
            float w = r.width, h = r.height, line = h * Layout.Line;
            float side = w * Layout.Width, step = w * Layout.KeyWidth / _chart.Keys;
            double now = Time.unscaledTimeAsDouble;
            for (int i = 0; i < _chart.Keys; i++)
            {
                float x = w * Layout.KeyLeft + i * step;
                if (_gear == null)
                {
                    DjKeyArt.DrawLane(mesh, r, x, step, line, _press[i]);
                    continue;
                }
                Box(mesh, r, x + 2, 0, step - 4, h, new Color32(23, 21, 42, Layout.Framed ? (byte)192 : _customLane ? (byte)55 : (byte)255));
                float intensity = Mathf.Clamp01((float)(_flash[i] - now) / .095f);
                if (intensity > 0)
                    Box(mesh, r, x + 2, line, step - 4, h * .12f * intensity, Color.Lerp(Color.clear, LaneColor(i), intensity * .35f));
                if (_frames == null && !Layout.Framed) Burst(mesh, r, new Vector2(x + step * .5f, line), Mathf.Min(step * .4f, 96), now - _impact[i], Mint);
            }
            for (int i = 0; i < Layout.Count; i++)
            {
                float x = w * Layout.Center(i);
                float radius = Layout.Radius(r);
                var center = new Vector2(x, h * Layout.DiscY);
                if (_gear == null)
                {
                    Ring(mesh, r, center, radius, 3, new Color32(255, 208, 250, 255));
                    if (_platter != null)
                    {
                        DrawDial(mesh, r.min + center, radius, _progress, _light.Balance);
                        continue;
                    }
                }
                if (_gear != null) Box(mesh, r, x - 1, line + radius, 2, h - line - radius, new Color32(255, 116, 160, 55));
                if (_motion != null && _gear != null) continue;
                if (_disc != null)
                {
                    var silver = new Color32(231, 228, 255, 255);
                    var dark = new Color32(20, 16, 42, 244);
                    Ring(mesh, r, center, radius, radius * .055f, dark);
                    Ring(mesh, r, center, radius, 2, silver);
                    Ring(mesh, r, center, radius * .95f, 3, silver);
                    Ring(mesh, r, center, radius * .91f, radius * .31f, new Color32(21, 17, 43, 186));
                    for (int j = 0; j < 11; j++)
                        Ring(mesh, r, center, radius * (.61f + j * .027f), 1, new Color32(197, 191, 237, 82));
                    Ring(mesh, r, center, radius * .59f, 3, silver);
                    Ring(mesh, r, center, radius * .57f, radius * .57f, dark);
                    Ring(mesh, r, center, radius * .51f, 2, _flash[_chart.Keys] > now ? Color.white : silver);
                    continue;
                }
                if (_platter == null) Ring(mesh, r, center, radius, radius * .585f, new Color32(21, 24, 41, 255));
                Ring(mesh, r, center, radius, _flash[_chart.Keys] > now ? 12 : 4, Pink);
                Ring(mesh, r, center, radius * .945f, 5, new Color32(96, 100, 135, 255));
                for (int j = 1; _platter == null && j <= 8; j++)
                    Ring(mesh, r, center, radius * (.42f + j * .059f), 1.6f, new Color32(65, 66, 90, 255));
                Ring(mesh, r, center, radius * .43f, _labels == null ? radius * .43f : 3, Pink);
                Ring(mesh, r, center, radius * .05f, radius * .05f, new Color32(12, 18, 33, 255));
                Box(mesh, r, x - radius * 1.1f, line - 2, radius * .54f, 4, Pink);
                Box(mesh, r, x + radius * .56f, line - 2, radius * .54f, 4, Pink);
                float angle = Rotation;
                for (int j = 0; j < 48; j++)
                {
                    float a = angle + j * Mathf.PI / 24;
                    var radial = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                    var tangent = new Vector2(radial.y, -radial.x) * 1.8f;
                    var inner = r.min + center + radial * radius * (j % 4 == 0 ? .78f : .84f);
                    var outer = r.min + center + radial * radius * .89f;
                    Quad(mesh, inner - tangent, outer - tangent, outer + tangent, inner + tangent,
                        j % 4 == 0 ? Pink : new Color32(140, 146, 176, 255));
                }
                Ring(mesh, r, center + new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * radius * .72f, 7, 7, Color.white);
                if (_frames == null) Burst(mesh, r, center, radius * 1.13f, now - _impact[_chart.Keys], Pink);
            }

            if (_gear != null) Box(mesh, r, 0, h - 5, w, 5, new Color32(51, 68, 92, 255));
            if (_gear != null) Box(mesh, r, 0, h - 5, w * _progress, 5, Layout.Framed ? Pink : _disc == null ? Mint : new Color32(216, 201, 255, 255));
            var notes = _chart.Notes;
            while (_first < notes.Count && notes[_first].End < _time - .4) _first++;
            for (int i = _first; i < notes.Count && notes[i].Start <= _time + Travel; i++)
            {
                var n = notes[i];
                var state = _run.State(i);
                if (state > DjGrade.Holding) continue;
                float y = state == DjGrade.Holding ? line : line + Distance(n.Start - _time, h);
                float top = Mathf.Min(h, line + Distance(n.End - _time, h));
                if (y > h || y < 0) continue;
                bool deck = n.Lane == _chart.Keys;
                float width = _gear == null ? (deck ? side * .43f : step - 4) : deck ? side * .57f : step * .83f;
                for (int j = 0; j < (deck ? Layout.Count : 1); j++)
                {
                    float x = deck ? w * Layout.Center(j) : w * Layout.KeyLeft + step * (n.Lane + .5f);
                    Color32 tint = deck ? Pink : LaneColor(n.Lane);
                    if (top > y && (deck || _keyArt == null || !_keyArt.HasBody(n.Lane)))
                    {
                        var body = tint;
                        body.a = 100;
                        Box(mesh, r, x - width * .36f, y, width * .72f, top - y, body);
                        Box(mesh, r, x - width * .36f, top - 4, width * .72f, 4, tint);
                    }
                    if ((deck ? _scratch : _tap) != null) continue;
                    Box(mesh, r, x - width * .5f, y - 10, width, 20, tint);
                    Box(mesh, r, x - width * .5f, y + 6, width, 4, Color.white);
                }
            }
        }

        internal static void MixHit(VertexHelper mesh, Rect r, Vector2 center, float height, double age)
        {
            if (age < 0 || age >= .19) return;
            float fade = 1 - (float)age / .19f;
            var origin = r.min + center;
            var white = new Color(1, 1, 1, Mathf.Min(1, fade * 2));
            for (int i = 0; i < 4; i++)
            {
                float angle = Mathf.PI * (.25f + .5f * i);
                var d = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                var n = new Vector2(-d.y, d.x);
                float size = height * .13f * fade;
                Quad(mesh, origin, origin + n * size * .36f, origin + d * size,
                    origin - n * size * .36f, new Color(1, .26f, .91f, fade));
                Quad(mesh, origin, origin + n * size * .24f, origin + d * size * .68f,
                    origin - n * size * .24f, white);
            }
            float core = height * .062f * fade;
            Box(mesh, r, center.x - core / 2, center.y - core / 2, core, core, white);
            Box(mesh, r, center.x - core * 3, center.y - 1, core * 6, 2, white);
        }

        private static void Burst(VertexHelper mesh, Rect r, Vector2 center, float radius, double age, Color32 tint)
        {
            if (age < 0 || age >= .24) return;
            float fade = 1 - (float)(age / .24);
            tint.a = (byte)(220 * fade);
            Ring(mesh, r, center, radius * (1 - .63f * fade * fade), 2 + 5 * fade, tint);
            for (int j = 0; j < 12; j++)
            {
                float a = j * Mathf.PI / 6;
                var radial = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                var tangent = new Vector2(radial.y, -radial.x) * 2;
                var end = r.min + center + radial * radius * (1.13f - .46f * fade);
                var start = end - radial * 23 * fade;
                Quad(mesh, start - tangent, end - tangent, end + tangent, start + tangent, tint);
            }
        }

        // The upper arc stays visible even when the record is mostly below the screen.
        private static readonly Vector2[] _dial = BuildDial();

        private static Vector2[] BuildDial()
        {
            var points = new Vector2[121];
            for (int i = 0; i < points.Length; i++)
            {
                float angle = (i - 60) * Mathf.Deg2Rad;
                points[i] = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            }
            return points;
        }

        internal static void DrawDial(VertexHelper mesh, Vector2 center, float radius, float progress, float balance)
        {
            float pos = Mathf.Clamp01(progress) * 120;
            var accent = Color.Lerp(new Color32(136, 176, 255, 255), new Color32(255, 129, 218, 255), (balance + 1) * .5f);
            for (int i = 0; i <= 120; i++)
            {
                var axis = _dial[i];
                var tangent = new Vector2(axis.y, -axis.x) * (radius * .0034f);
                var start = center + axis * (radius * 1.008f);
                var end = start + axis * (radius * (i % 10 == 0 ? .043f : .021f));
                Quad(mesh, start - tangent, end - tangent, end + tangent, start + tangent,
                    i <= pos ? Color.white : new Color32(188, 165, 213, 132));
                if (i >= pos) continue;
                var next = Vector2.Lerp(axis, _dial[i + 1], pos - i);
                Quad(mesh, center + axis * radius, center + axis * (radius * 1.012f),
                    center + next * (radius * 1.012f), center + next * radius, accent);
            }
            int index = Mathf.Min(119, (int)pos);
            var pointer = Vector2.Lerp(_dial[index], _dial[index + 1], pos - index);
            var tip = center + pointer * (radius * 1.023f);
            var tail = center + pointer * (radius * 1.067f);
            var wing = new Vector2(pointer.y, -pointer.x) * (radius * .027f);
            Quad(mesh, tip, tail - wing, tail + wing, tip, Color.white);
        }

        internal static void Box(VertexHelper mesh, Rect r, float x, float y, float width, float height, Color32 tint)
        {
            var p = r.min + new Vector2(x, y);
            Quad(mesh, p, p + new Vector2(0, height), p + new Vector2(width, height), p + new Vector2(width, 0), tint);
        }

        internal static void Ring(VertexHelper mesh, Rect r, Vector2 center, float radius, float thickness, Color32 tint)
        {
            center += r.min;
            var prev = Vector2.up;
            for (int i = 1; i <= 64; i++)
            {
                var next = _circle[i];
                float inner = radius - thickness;
                Quad(mesh, center + prev * inner, center + prev * radius, center + next * radius, center + next * inner, tint);
                prev = next;
            }
        }

        private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 tint)
        {
            int k = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(k, k + 1, k + 2);
            mesh.AddTriangle(k, k + 2, k + 3);
        }
    }
}
