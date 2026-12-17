using System;
using Cysharp.Threading.Tasks;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using Sekai;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using EnhancedTouch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The lane of the timing preview: a note reaches the judgement line on every beat of a click track,
    /// drawn with the live's own perspective (<see cref="LiveConfig.GetNoteViewProgress"/>), note speed, lane
    /// cover, the lane and judgement line (<see cref="PreviewLaneLook"/>) and the tap note
    /// (<see cref="PreviewNoteLook"/>) of the current resource packs, and timed by the
    /// same three offsets (<see cref="TimingCompensation"/>). A tap on the lane is judged like a live tap: the
    /// note it hit goes, with the live's hit sound for the grade, and an outline stays where the note was drawn
    /// at that moment, in the grade's colour with the error in milliseconds inside.
    ///
    /// The clock runs on a stopwatch kept on the click track's sample position by
    /// <see cref="AudioClockDrift"/>, and taps use the touch's own timestamp, as the live does, so an
    /// offset that centres the taps here means the same in a live.
    /// </summary>
    internal sealed class TimingPreviewLane : MonoBehaviour
    {
        // Sparse clicks let calibration distinguish a late tap from an early tap on the next beat.
        internal const double BEAT = 2d;

        /// <summary>
        /// How far from a note a tap still counts for it. A passed note stays on the line this long, so a tap
        /// that counts always has a note drawn to count against, and its outline lands on the lane.
        /// </summary>
        internal const double CALIBRATION_MATCH_SECONDS = 0.9d;
        private const int BEATS_PER_LOOP = 4;
        private const int BEATS_PER_BAR = 4;

        // The part of the live's space the lane shows: the vanishing point at the top, some lane under the line.
        private const float VIEW_TOP = 6.3f;
        private const float VIEW_BOTTOM = -4.6f;
        private const int LANES = 12;
        private const int NOTE_FIRST_LANE = 4;
        private const int NOTE_LANES = 4;

        /// <summary>Notes in view at once, including those passing the line.</summary>
        private const int NOTE_POOL = 12;
        private const int MARKERS = 4;
        private const float MARKER_SECONDS = 0.6f;
        private const float MARKER_RADIUS = 10f;
        private const float MARKER_LINE = 3f;
        private const int HIT_MEMORY = 16;
        private const float KNOCK_PEAK = 0.98f;

        // The live's hit sounds by grade; a Bad plays none, as in a live.
        private static readonly string[] _hitSlots = { "audio.perfect", "audio.great", "audio.good" };
        private static readonly string[] _hitCues = { LiveSoundDefine.SE_LIVE_PERFECT, LiveSoundDefine.SE_LIVE_GREAT, LiveSoundDefine.SE_LIVE_GOOD };

        private readonly AudioClockDrift _drift = new AudioClockDrift();
        private readonly Image[] _notes = new Image[NOTE_POOL];
        private readonly LaneSlide[] _slides = new LaneSlide[NOTE_POOL];
        private readonly Marker[] _markers = new Marker[MARKERS];
        private readonly long[] _hits = new long[HIT_MEMORY];
        private readonly AudioClip[] _hitClips = new AudioClip[3];
        private int _nextHit;
        private int _nextMarker;
        private int _hitLoad;

        private RectTransform _screen;
        private VectorGraphic _graphic;
        private AudioSource _source;
        private AudioSource _hitSource;
        private AudioClip _clip;
        private Camera _camera;
        private Canvas _canvas;
        private PreviewNoteLook _look;
        private PreviewLaneLook _laneLook;
        private readonly Image[] _laneParts = new Image[3];
        private float _layoutScale = -1f;
        private Vector2 _bodyCenter;
        private Vector2 _bodySize;
        private Color32 _accent = LibraryTheme.Colors.DefaultAccent;

        private float _offsetTime = 4f;
        private float _showRate = 1f;
        private TimingCompensation _compensation;

        private bool _running;
        private bool _synced;
        private bool _covered;
        private int _uncoveredFrame = -1;
        private double _clockBase;
        private double _realBase;
        private double _holdUntil;
        private float _rate = 1f;
        private int _lastSamples = -1;
        private long _loops;

        /// <summary>A tap reached a note; the error in milliseconds, positive late.</summary>
        internal event Action<double> Tapped;

        /// <summary>
        /// A card lies over the lane: touches go to it, not to the notes under it, until the frame after it
        /// goes, so the tap that closes it does not count either.
        /// </summary>
        internal bool Covered
        {
            get => _covered;
            set
            {
                if (_covered && !value) _uncoveredFrame = Time.frameCount;
                _covered = value;
            }
        }

        internal static TimingPreviewLane Create(RectTransform parent)
        {
            RectTransform root = LibraryUi.CreateRect("PreviewLane", parent);
            LibraryUi.Stretch(root);
            TimingPreviewLane lane = root.gameObject.AddComponent<TimingPreviewLane>();
            lane.Build(root);
            return lane;
        }

        /// <summary>What the lane shows and how it is timed; takes effect on the next frame.</summary>
        internal void Configure(float noteSpeed, float noteShowRate, TimingCompensation compensation)
        {
            _offsetTime = LiveConfig.NoteDisplayOffsetTimeFor(noteSpeed);
            float showRate = Mathf.Clamp01(noteShowRate);
            if (showRate != _showRate) _graphic.SetVerticesDirty();
            _showRate = showRate;
            _compensation = compensation;
        }

        internal void SetAccent(Color32 accent)
        {
            _accent = accent;
            _graphic.SetVerticesDirty();
        }

        /// <summary>The note to draw; the lane does not own it. Null draws no notes.</summary>
        /// <summary>The lane and judgement line to draw; the lane does not own it. Null draws its own plain lane.</summary>
        internal void SetLaneLook(PreviewLaneLook look)
        {
            _laneLook = look;
            for (int i = 0; i < _laneParts.Length; i++)
            {
                Image image = _laneParts[i];
                LanePart part = look != null && i < look.Parts.Count ? look.Parts[i] : default;
                image.sprite = part.Sprite;
                image.enabled = part.Sprite != null && part.Alpha > 0f;
                if (part.Sprite == null) continue;
                image.type = part.Sliced ? Image.Type.Sliced : Image.Type.Simple;
                image.color = new Color(1f, 1f, 1f, part.Alpha);
                image.rectTransform.pivot = part.Sprite.pivot / part.Sprite.rect.size;
            }

            _layoutScale = -1f;
            // With a pack lane the plain one is no longer drawn.
            _graphic.SetVerticesDirty();
        }

        internal void SetLook(PreviewNoteLook look)
        {
            _look = look;
            Sprite sprite = look?.Sprite;
            foreach (Image note in _notes) Dress(note, sprite);
            _layoutScale = -1f;
            if (look == null) ClearMarkers();
        }

        /// <summary>Synthesises the click track ahead of <see cref="Play"/>, which otherwise does it in the tap's frame.</summary>
        internal void Prepare()
        {
            if (_clip == null) _clip = BuildClickTrack();
        }

        /// <summary>
        /// Starts the click track from its first beat at <paramref name="musicVolume"/>, and loads the hit sounds
        /// of the current resource packs to play at <paramref name="hitVolume"/> (both settings, up to 200%).
        /// </summary>
        internal void Play(float musicVolume, float hitVolume)
        {
            if (_clip == null) _clip = BuildClickTrack();
            _source.clip = _clip;
            AudioSourceGain.Apply(_source, musicVolume);
            AudioSourceGain.Apply(_hitSource, hitVolume);
            ReleaseHitSounds();
            LoadHitSoundsAsync(_hitLoad).Forget();
            Restart();
            _running = true;
            // Still: drawn again only when the cover, accent, lane or size changes, not every frame.
            _graphic.Show(Draw, 1f);
        }

        internal void Stop()
        {
            _running = false;
            if (_source != null) _source.Stop();
            ReleaseHitSounds();
            ClearMarkers();
            foreach (Image note in _notes) note.enabled = false;
        }

        private void OnDestroy()
        {
            ReleaseHitSounds();
            if (_clip != null) Destroy(_clip);
        }

        private async UniTaskVoid LoadHitSoundsAsync(int load)
        {
            // Not in the opening frame: finding the sounds opens the pack store. A close straight after the open
            // drops the load before it starts.
            await UniTask.Yield(PlayerLoopTiming.Update);
            if (load != _hitLoad) return;
            for (int i = 0; i < _hitClips.Length; i++)
            {
                AudioClip clip = await LiveHitClip.LoadAsync(_hitSlots[i], _hitCues[i], "[TimingPreview]", () => load != _hitLoad);
                if (clip != null) _hitClips[i] = clip;
            }
        }

        /// <summary>Drops the hit sounds, and any still loading.</summary>
        private void ReleaseHitSounds()
        {
            _hitLoad++;
            for (int i = 0; i < _hitClips.Length; i++)
            {
                if (_hitClips[i] != null) Destroy(_hitClips[i]);
                _hitClips[i] = null;
            }
        }

        private void OnApplicationPause(bool paused)
        {
            // The click track stopped with the app; start it over rather than guess how far it got.
            if (!paused && _running) Restart();
        }

        private void Restart()
        {
            _source.Stop();
            _source.timeSamples = 0;
            _source.Play();
            _synced = false;
            _lastSamples = -1;
            _loops = 0;
            _rate = 1f;
            _holdUntil = 0d;
            _drift.Reset();
            Array.Fill(_hits, -1L);
            ClearMarkers();
        }

        private void Build(RectTransform root)
        {
            _screen = root;
            Image mask = LibraryWidgets.Panel("Screen", root, LibraryTheme.Radius.ROW, new Color32(10, 11, 18, 255));
            LibraryUi.Stretch(mask.rectTransform);
            mask.raycastTarget = true;
            mask.gameObject.AddComponent<Mask>().showMaskGraphic = true;

            // The live's lane layers, under the lane cover the vector graphic draws.
            RectTransform art = LibraryUi.CreateRect("LaneArt", mask.transform);
            LibraryUi.Stretch(art);
            for (int i = 0; i < _laneParts.Length; i++)
            {
                _laneParts[i] = LibraryUi.CreateImage("Layer" + i, art, Color.white);
                _laneParts[i].raycastTarget = false;
                _laneParts[i].enabled = false;
                Vector2 middle = new Vector2(0.5f, 0.5f);
                _laneParts[i].rectTransform.anchorMin = middle;
                _laneParts[i].rectTransform.anchorMax = middle;
            }

            _graphic = VectorGraphic.Create("Lane", mask.transform, true);
            LibraryUi.Stretch((RectTransform)_graphic.transform);

            // Everything that moves each frame sits on a canvas of its own, so the card is not batched again.
            RectTransform moving = LibraryUi.CreateRect("Notes", mask.transform);
            LibraryUi.Stretch(moving);
            _canvas = moving.gameObject.AddComponent<Canvas>();
            for (int i = 0; i < NOTE_POOL; i++)
            {
                _notes[i] = NoteImage("Note" + i, moving);
                _slides[i] = _notes[i].GetComponent<LaneSlide>();
            }

            for (int i = 0; i < MARKERS; i++) _markers[i] = Marker.Create(moving, i);

            // At the top, where the notes are still small: under the line they pass at full size.
            TextMeshProUGUI hint = LibraryWidgets.Label("Hint", mask.transform, L.T("跟着节拍点击轨道"), LibraryTheme.FontSize.CAPTION,
                LibraryTheme.Colors.TextMuted, alignment: TextAlignmentOptions.Center);
            LibraryWidgets.TopStrip(hint.rectTransform, 12f, 12f, 8f, 28f);
            hint.raycastTarget = false;

            Image ring = LibraryWidgets.Shape("Ring", root, LibraryShapes.Ring(LibraryTheme.Radius.ROW, 1f), LibraryTheme.Colors.Hairline);
            LibraryUi.Stretch(ring.rectTransform);
            ring.raycastTarget = false;

            _source = root.gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = true;
            _source.spatialBlend = 0f;
            _source.priority = 0;
            // The settings pause every other sound while the preview plays (AudioListener.pause).
            _source.ignoreListenerPause = true;

            // On an object of its own: a volume over 100% boosts every source on its object.
            var hits = new GameObject("HitSounds");
            hits.transform.SetParent(root, false);
            _hitSource = hits.AddComponent<AudioSource>();
            _hitSource.playOnAwake = false;
            _hitSource.spatialBlend = 0f;
            _hitSource.priority = 0;
            _hitSource.ignoreListenerPause = true;
            Array.Fill(_hits, -1L);
        }

        private static Image NoteImage(string name, Transform parent)
        {
            Image image = LibraryUi.CreateImage(name, parent, Color.white);
            image.raycastTarget = false;
            image.type = Image.Type.Sliced;
            image.enabled = false;
            Vector2 center = new Vector2(0.5f, 0.5f);
            image.rectTransform.anchorMin = center;
            image.rectTransform.anchorMax = center;
            image.gameObject.AddComponent<LaneSlide>();
            return image;
        }

        private static void Dress(Image image, Sprite sprite)
        {
            image.sprite = sprite;
            if (sprite == null) image.enabled = false;
            else image.rectTransform.pivot = sprite.pivot / sprite.rect.size;
        }

        private void Update()
        {
            if (!_running) return;
            double now = Time.realtimeSinceStartupAsDouble;
            Reconcile(now);
            float timeline = Timeline(ClockAt(now));
            float view = _compensation.ViewTime(timeline);
            if (!_covered && Time.frameCount > _uncoveredFrame) ReadTaps(now);
            float scale = Scale();
            if (!Mathf.Approximately(scale, _layoutScale)) Layout(scale);
            PlaceNotes(view, _compensation.LogicTime(timeline), scale);
            UpdateMarkers(scale);
        }

        // ------------------------------------------------------------------ clock

        /// <summary>
        /// The click-track position at a stopwatch time. A touch is stamped before the frame that reads it,
        /// possibly before the clock was last corrected, so times before the base run the clock backwards.
        /// </summary>
        private double ClockAt(double real)
        {
            if (!_synced) return 0d;
            if (real < _realBase) return _clockBase + (real - _realBase) * _rate;
            double from = Math.Max(_realBase, _holdUntil);
            return _clockBase + Math.Max(0d, real - from) * _rate;
        }

        /// <summary>The chart's time at a click-track position: the track plays ahead by the audio latency.</summary>
        private float Timeline(double playback) => (float)(playback - _compensation.AudioAdvanceMs / 1000d);

        private void Reconcile(double now)
        {
            if (!_source.isPlaying) return;
            int samples = _source.timeSamples;
            if (samples == _lastSamples) return;
            if (_lastSamples >= 0 && samples < _lastSamples) _loops++;
            _lastSamples = samples;
            double audio = _loops * (BEAT * BEATS_PER_LOOP) + (double)samples / _clip.frequency;
            if (!_synced)
            {
                _clockBase = audio;
                _realBase = now;
                _synced = true;
                return;
            }

            if (!_drift.Add((float)(ClockAt(now) - audio), out AudioClockCorrection correction)) return;
            _clockBase = ClockAt(now);
            _realBase = now;
            _holdUntil = 0d;
            _rate = 1f;
            switch (correction.Kind)
            {
                case AudioClockCorrectionKind.Slew:
                    _rate = correction.RateScale;
                    break;
                case AudioClockCorrectionKind.JumpForward:
                    _clockBase += correction.JumpSeconds;
                    break;
                case AudioClockCorrectionKind.Wait:
                    _holdUntil = now + correction.WaitSeconds;
                    break;
            }
        }

        // ------------------------------------------------------------------ taps

        private void ReadTaps(double now)
        {
            _camera ??= CameraOf(_screen);
            bool touched = false;
            if (Touchscreen.current != null)
            {
                var touches = NativeInput.ActiveTouches;
                for (int i = 0; i < touches.Count; i++)
                {
                    EnhancedTouch touch = touches[i];
                    if (!touch.began) continue;
                    touched = true;
                    if (Contains(touch.startScreenPosition)) Tap(touch.startTime);
                }
            }

            Mouse mouse = Mouse.current;
            if (!touched && mouse != null && mouse.leftButton.wasPressedThisFrame && Contains(mouse.position.ReadValue()))
            {
                Tap(Math.Min(mouse.lastUpdateTime, now));
            }
        }

        private bool Contains(Vector2 screenPoint) => RectTransformUtility.RectangleContainsScreenPoint(_screen, screenPoint, _camera);

        private static Camera CameraOf(Component component)
        {
            Canvas canvas = component.GetComponentInParent<Canvas>()?.rootCanvas;
            return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        }

        private void Tap(double inputTime)
        {
            if (!_synced) return;
            float timeline = Timeline(ClockAt(inputTime));
            float logic = _compensation.LogicTime(timeline);
            if (!TapCalibration.TryMatch(logic, BEAT, out long note, out double error, CALIBRATION_MATCH_SECONDS)
                || note < 1 || WasHit(note)) return;

            // A note not on screen yet (a fast flow brings it in later than the match window opens, and the cover
            // hides its top) is not what the finger was aimed at: such a tap is a tap on an empty lane. Without a
            // note look nothing is drawn and the click track alone is the target.
            float view = _compensation.ViewTime(timeline);
            if (_look != null && !IsShown(note, view, _offsetTime, CoverY)) return;

            _hits[_nextHit] = note;
            _nextHit = (_nextHit + 1) % HIT_MEMORY;
            int grade = TapCalibration.GradeOf(error);
            if (grade < _hitClips.Length && _hitClips[grade] != null) _hitSource.PlayOneShot(_hitClips[grade]);

            // Where the note was drawn when the finger came down: above the line early, on it late.
            if (_look != null && NotePlace(note, view, out float y, out float progress))
            {
                ref Marker marker = ref _markers[_nextMarker];
                _nextMarker = (_nextMarker + 1) % MARKERS;
                marker.Show(y, progress, error, Time.unscaledTime);
            }

            RaiseTapped(error * 1000d);
        }

        private void RaiseTapped(double errorMs) => Tapped?.Invoke(errorMs);

        private bool WasHit(long note)
        {
            for (int i = 0; i < HIT_MEMORY; i++) if (_hits[i] == note) return true;
            return false;
        }

        // ------------------------------------------------------------------ notes

        /// <summary>Canvas units per live unit.</summary>
        private float Scale() => _screen.rect.height / (VIEW_TOP - VIEW_BOTTOM);

        private static float LaneMidY => (VIEW_TOP + VIEW_BOTTOM) * 0.5f;

        private static float JudgeY => LiveConfig.JudgmentPositions[0].y;

        private static float LaneHalfWidth => LANES * LiveConfig.widthX * 0.5f;

        private static float NoteCenterX => -LaneHalfWidth + (NOTE_FIRST_LANE + NOTE_LANES * 0.5f) * LiveConfig.widthX;

        /// <summary>The live's note size at the lane's scale; the perspective is the image's own scale, as in a live.</summary>
        private void Layout(float scale)
        {
            _layoutScale = scale;
            _graphic.SetVerticesDirty();
            if (scale <= 0f) return;
            LayoutLane(scale);
            if (_look == null) return;
            Vector2 size = _look.Size * scale;
            // A sliced edge as wide as in a live: the sprite's pixels per live unit, at this many canvas units per live unit.
            float multiplier = _canvas.referencePixelsPerUnit / scale;
            foreach (Image note in _notes)
            {
                note.rectTransform.sizeDelta = size;
                note.pixelsPerUnitMultiplier = multiplier;
            }

            // Where the drawn note sits in the image, after slicing: the outline of a hit goes round that alone.
            Sprite sprite = _look.Sprite;
            float pixel = _canvas.referencePixelsPerUnit / (sprite.pixelsPerUnit * multiplier);
            Vector4 border = sprite.border;
            Rect body = _look.Body;
            Vector2 pixels = sprite.rect.size;
            float left = Sliced(body.xMin, pixels.x, border.x, border.z, size.x, pixel);
            float right = Sliced(body.xMax, pixels.x, border.x, border.z, size.x, pixel);
            float bottom = Sliced(body.yMin, pixels.y, border.y, border.w, size.y, pixel);
            float top = Sliced(body.yMax, pixels.y, border.y, border.w, size.y, pixel);
            Vector2 pivot = Vector2.Scale(sprite.pivot / pixels, size);
            _bodySize = new Vector2(right - left, top - bottom);
            _bodyCenter = new Vector2((left + right) * 0.5f, (bottom + top) * 0.5f) - pivot;
        }

        /// <summary>
        /// Where pixel <paramref name="at"/> of a sprite <paramref name="pixels"/> long lands in a sliced image
        /// <paramref name="size"/> long: the borders keep <paramref name="pixel"/> units a pixel, the middle stretches.
        /// </summary>
        private static float Sliced(float at, float pixels, float start, float end, float size, float pixel)
        {
            if (at <= start) return at * pixel;
            if (at >= pixels - end) return size - (pixels - at) * pixel;
            float middle = pixels - start - end;
            return start * pixel + (at - start) / middle * (size - (start + end) * pixel);
        }

        private bool NotePlace(long index, float view, out float y, out float progress) =>
            NotePlace(index, view, _offsetTime, out y, out progress);

        /// <summary>
        /// Where note <paramref name="index"/> is drawn at <paramref name="view"/>, as a live draws it on its way
        /// to the line, <paramref name="offsetTime"/> seconds in view. Once past the line it waits on it: a live
        /// would have dropped it after its Bad window, but here a tap still counts for it until
        /// <see cref="CALIBRATION_MATCH_SECONDS"/> (<see cref="IsPending"/>).
        /// </summary>
        internal static bool NotePlace(long index, float view, float offsetTime, out float y, out float progress)
        {
            float linear = (view + offsetTime - (float)(index * BEAT)) / offsetTime;
            progress = Mathf.Min(LiveConfig.GetNoteViewProgress(linear), 1f);
            y = Mathf.LerpUnclamped(LiveConfig.SpawnPosition.y, JudgeY, progress);
            return progress > 0f;
        }

        /// <summary>
        /// Whether note <paramref name="index"/>, not yet hit, is still pending: until a tap can no longer count for
        /// it (it is drawn while pending and on screen, <c>IsPending &amp;&amp; IsShown</c>). Not only while a live would show it: a tap counted against a note no longer drawn would be a tap on
        /// an empty lane, and a note still drawn that no tap can count for would be a target nothing hits. So the
        /// question is asked on the clock taps are matched on (<paramref name="logic"/>, the judge clock
        /// <see cref="Tap"/> passes to <see cref="TapCalibration.TryMatch"/>), not on the view clock, which leads it
        /// by the visual latency and the judge offset.
        /// </summary>
        internal static bool IsPending(long index, float logic) => logic - index * BEAT <= CALIBRATION_MATCH_SECONDS;

        /// <summary>
        /// Whether note <paramref name="index"/> is on screen at <paramref name="view"/>: come in from the top and
        /// below the cover at <paramref name="coverY"/> (live units). Before that a tap does not count for it; after
        /// it reaches the line it waits there (<see cref="NotePlace(long, float, float, out float, out float)"/>) for
        /// as long as <see cref="IsPending"/> says.
        /// </summary>
        internal static bool IsShown(long index, float view, float offsetTime, float coverY) =>
            NotePlace(index, view, offsetTime, out float y, out _) && y <= coverY + 1e-4f;

        /// <summary>The y of the judgement line, in live units.</summary>
        internal static float LineY => JudgeY;

        private float CoverY => LiveUtility.CalcNoteShowRatePosition(_showRate, LiveConfig.SpawnPosition, new Vector2(0f, JudgeY)).y;

        private void PlaceNotes(float view, float logic, float scale)
        {
            int used = 0;
            if (_synced && _look != null)
            {
                float coverY = CoverY;
                long first = Math.Max(1L, (long)Math.Floor((Math.Min(view, logic) - CALIBRATION_MATCH_SECONDS) / BEAT));
                long last = (long)Math.Ceiling((view + _offsetTime) / BEAT);
                for (long note = first; note <= last && used < NOTE_POOL; note++)
                {
                    // A note goes the moment it is hit, and a missed one once a tap can no longer count for it.
                    if (WasHit(note) || !IsPending(note, logic) || !IsShown(note, view, _offsetTime, coverY)) continue;
                    NotePlace(note, view, out float y, out float progress);
                    Pose(used, y, progress, scale);
                    _notes[used++].enabled = true;
                }
            }

            for (int i = used; i < NOTE_POOL; i++) _notes[i].enabled = false;
        }

        /// <summary>A note image at a live height and perspective scale, with the pack's own scale and offset.</summary>
        private void Pose(int index, float y, float progress, float scale)
        {
            Image image = _notes[index];
            Vector2 offset = _look.Offset * progress;
            image.rectTransform.anchoredPosition = new Vector2(NoteCenterX * progress + offset.x, y - LaneMidY + offset.y) * scale;
            image.rectTransform.localScale = new Vector3(progress * _look.Scale.x, progress * _look.Scale.y, 1f);
            _slides[index].Place((y - LaneMidY) * scale, scale * progress);
        }

        // ------------------------------------------------------------------ markers

        /// <summary>Each marker outlines the box the note filled when it was hit.</summary>
        private void UpdateMarkers(float scale)
        {
            if (_look == null) return;
            float now = Time.unscaledTime;
            for (int i = 0; i < MARKERS; i++)
            {
                ref Marker marker = ref _markers[i];
                if (!marker.Fade(now)) continue;
                float progress = marker.Progress;
                Vector2 perspective = _look.Scale * progress;
                Vector2 offset = _look.Offset * progress;
                Vector2 at = new Vector2(NoteCenterX * progress + offset.x, marker.Y - LaneMidY + offset.y) * scale;
                marker.Place(at + Vector2.Scale(_bodyCenter, perspective), Vector2.Scale(_bodySize, perspective),
                    (marker.Y - LaneMidY) * scale, scale * progress);
            }
        }

        private void ClearMarkers()
        {
            for (int i = 0; i < MARKERS; i++) _markers[i].Hide();
        }

        // ------------------------------------------------------------------ lane

        /// <summary>The lane layers at the live's positions and sizes, at this many canvas units per live unit.</summary>
        private void LayoutLane(float scale)
        {
            if (_laneLook == null) return;
            for (int i = 0; i < _laneParts.Length && i < _laneLook.Parts.Count; i++)
            {
                LanePart part = _laneLook.Parts[i];
                if (part.Sprite == null) continue;
                RectTransform rect = _laneParts[i].rectTransform;
                rect.anchoredPosition = new Vector2(part.Position.x, part.Position.y - LaneMidY) * scale;
                rect.sizeDelta = part.Size * scale;
                // A sliced border as wide as in a live, like the notes.
                _laneParts[i].pixelsPerUnitMultiplier = _canvas.referencePixelsPerUnit / scale;
            }
        }

        private bool DrawsPackLane => _laneLook != null;

        private void Draw(VectorMesh mesh, float time)
        {
            float s = Scale();
            float mid = LaneMidY;
            float spawn = LiveConfig.SpawnPosition.y;
            float judge = JudgeY;
            float bottomProgress = (spawn - VIEW_BOTTOM) / (spawn - judge);
            float bottom = (VIEW_BOTTOM - mid) * s;
            float top = (spawn - mid) * s;
            float halfBottom = LaneHalfWidth * bottomProgress * s;

            if (!DrawsPackLane) DrawPlainLane(mesh, s, top, bottom, halfBottom, bottomProgress);

            // Lane cover: notes appear only below this line (NoteShowRateView in a live).
            if (_showRate < 0.999f)
            {
                float coverY = CoverY;
                float coverProgress = (spawn - coverY) / (spawn - judge);
                float cy = (coverY - mid) * s;
                float half = _screen.rect.width * 0.5f;
                float height = _screen.rect.height;
                mesh.Quad(new VectorMesh.Point(-half, cy), new VectorMesh.Point(half, cy),
                    new VectorMesh.Point(half, height), new VectorMesh.Point(-half, height), VectorMesh.Ink.Of(6, 7, 12, 0.72f));
                float coverHalf = LaneHalfWidth * coverProgress * s;
                mesh.Line(-coverHalf, cy, coverHalf, cy, 2f, Fade(_accent, 0.85f));
            }

            if (DrawsPackLane) return;
            float judgeCanvas = (judge - mid) * s;
            float judgeHalf = LaneHalfWidth * s;
            mesh.Box(0f, judgeCanvas, judgeHalf, 7f, 3f, Fade(_accent, 0.35f));
            mesh.Box(0f, judgeCanvas, judgeHalf, 2.5f, 1f, VectorMesh.Ink.Of(255, 255, 255, 0.95f));
        }

        /// <summary>The lane drawn when the live's own cannot be loaded.</summary>
        private static void DrawPlainLane(VectorMesh mesh, float s, float top, float bottom, float halfBottom, float bottomProgress)
        {
            VectorMesh.Path lane = mesh.NewPath();
            lane.Add(0f, top);
            lane.Add(halfBottom, bottom);
            lane.Add(-halfBottom, bottom);
            mesh.Fill(lane, new VectorMesh.Point(0f, (top + bottom * 2f) / 3f),
                new VectorMesh.Rise(VectorMesh.Ink.Of(46, 48, 72, 0.95f), VectorMesh.Ink.Of(46, 48, 72, 0.15f), bottom, top));

            var dividerFar = VectorMesh.Ink.Of(255, 255, 255, 0f);
            for (int i = 0; i <= LANES; i += 2)
            {
                float x = (-LaneHalfWidth + i * LiveConfig.widthX) * bottomProgress * s;
                bool middle = i == LANES / 2;
                float width = i == 0 || i == LANES ? 3f : middle ? 2f : 1.2f;
                mesh.Line(0f, top, x, bottom, width, dividerFar, VectorMesh.Ink.Of(255, 255, 255, middle ? 0.3f : 0.16f));
            }
        }

        private static VectorMesh.Ink Fade(Color32 color, float alpha) =>
            VectorMesh.Ink.Of(color.r, color.g, color.b, color.a / 255f * alpha);

        /// <summary>
        /// Two bars of knocks, like a stick on a wood block, the first of each bar a little higher: synthesised,
        /// so no asset to credit. A note is due on every knock; with the audio latency at the device's own, the
        /// knock is heard as the note reaches the line.
        /// </summary>
        private static AudioClip BuildClickTrack()
        {
            int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            int beat = (int)Math.Round(rate * BEAT);
            var data = new float[beat * BEATS_PER_LOOP];
            int length = rate * 90 / 1000;
            var noise = new System.Random(7);
            for (int b = 0; b < BEATS_PER_LOOP; b++)
            {
                bool accent = b % BEATS_PER_BAR == 0;
                double body = accent ? 560d : 470d;
                double amplitude = accent ? 0.85d : 0.65d;
                double phase = 0d;
                double overtone = 0d;
                double hiss = 0d;
                for (int n = 0; n < length; n++)
                {
                    double t = (double)n / rate;
                    // The pitch drops in the first milliseconds, which is what makes it a knock rather than a tone.
                    double bend = 1d + 0.5d * Math.Exp(-t / 0.004d);
                    phase += 2d * Math.PI * body * bend / rate;
                    overtone += 2d * Math.PI * body * 2.76d * bend / rate;
                    hiss += (noise.NextDouble() * 2d - 1d - hiss) * 0.35d;
                    double attack = Math.Min(1d, n / (rate * 0.0003d));
                    double wave = Math.Sin(phase) * Math.Exp(-t / 0.024d)
                        + 0.45d * Math.Sin(overtone) * Math.Exp(-t / 0.008d)
                        + 0.9d * hiss * Math.Exp(-t / 0.0018d);
                    data[b * beat + n] = (float)(amplitude * attack * wave / 1.6d);
                }
            }

            // As loud as the clip can be: the knocks must carry over the hit sounds and a noisy room.
            float peak = 0f;
            foreach (float sample in data) peak = Math.Max(peak, Math.Abs(sample));
            if (peak > 0f)
            {
                float gain = KNOCK_PEAK / peak;
                for (int i = 0; i < data.Length; i++) data[i] *= gain;
            }

            AudioClip clip = AudioClip.Create("TimingPreviewKnocks", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>The outline of a hit note where it was drawn, in its judgement's colour, with the error inside.</summary>
        private struct Marker
        {
            private RectTransform _frame;
            private CanvasGroup _group;
            private Image _ring;
            private TextMeshProUGUI _text;
            private LaneSlide _slide;
            private float _shownAt;

            internal float Y;
            internal float Progress;

            internal static Marker Create(Transform parent, int index)
            {
                var marker = new Marker();
                marker._ring = LibraryWidgets.Shape("Hit" + index, parent, LibraryShapes.Ring(MARKER_RADIUS, MARKER_LINE), Color.white);
                marker._frame = marker._ring.rectTransform;
                Vector2 center = new Vector2(0.5f, 0.5f);
                marker._frame.anchorMin = center;
                marker._frame.anchorMax = center;
                marker._frame.pivot = center;
                marker._slide = marker._ring.gameObject.AddComponent<LaneSlide>();
                marker._text = LibraryWidgets.Label("Error", marker._frame, string.Empty, 26f, LibraryTheme.Colors.TextPrimary,
                    FontStyles.Bold, TextAlignmentOptions.Center);
                LibraryUi.UseCondensedFont(marker._text);
                LibraryUi.Stretch(marker._text.rectTransform);
                marker._text.enableAutoSizing = true;
                marker._text.fontSizeMin = 14f;
                marker._text.fontSizeMax = 28f;
                marker._text.textWrappingMode = TextWrappingModes.NoWrap;
                marker._text.raycastTarget = false;
                marker._group = marker._ring.gameObject.AddComponent<CanvasGroup>();
                marker._ring.gameObject.SetActive(false);
                return marker;
            }

            internal void Show(float y, float progress, double errorSeconds, float now)
            {
                Y = y;
                Progress = progress;
                Color32 color = LibraryTheme.Colors.Judgements[TapCalibration.GradeOf(errorSeconds)];
                _shownAt = now;
                _text.text = (errorSeconds * 1000d).ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture);
                _text.color = color;
                _ring.color = color;
                _frame.gameObject.SetActive(true);
                _frame.SetAsLastSibling();
            }

            /// <summary>Holds, then fades out; false once gone.</summary>
            internal bool Fade(float now)
            {
                if (_frame == null || !_frame.gameObject.activeSelf) return false;
                float age = now - _shownAt;
                float hold = MARKER_SECONDS * 0.6f;
                float alpha = age < hold ? 1f : Mathf.Clamp01(1f - (age - hold) / (MARKER_SECONDS - hold));
                if (alpha <= 0f)
                {
                    Hide();
                    return false;
                }

                _group.alpha = alpha;
                return true;
            }

            /// <summary>The outline's box, laid on the lane like the note (<see cref="LaneSlide"/>).</summary>
            internal void Place(Vector2 center, Vector2 size, float anchorY, float unit)
            {
                if (_frame.anchoredPosition != center || _frame.sizeDelta != size) _ring.SetVerticesDirty();
                _frame.anchoredPosition = center;
                _frame.sizeDelta = size;
                _slide.Place(anchorY, unit);
            }

            internal void Hide()
            {
                if (_frame != null) _frame.gameObject.SetActive(false);
            }
        }
    }
}
