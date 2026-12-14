using System;
using LitMotion;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 多人模式, the big card of the 更多 page, for a part that is not built yet: the copy and the
    /// three parts it is planned to hold (friends' rooms, battles against an AI, tournaments sent to
    /// a stream) on the left, a status chip that says it is coming, and a room drawn
    /// across the right half (<see cref="HomeRoomArt"/>). A tap shakes the card and lets the page
    /// explain.
    /// </summary>
    internal sealed class HomeMultiplayerCard : IHomeCard
    {
        private const float TEXT_WIDTH = 520f;
        private const float STATUS_HEIGHT = 72f;
        private const float FEATURE_PITCH = 58f;
        private const float BREATHE_SECONDS = 2.4f;

        // L10N: 多人模式卡片上的功能列表，每行约 16 个汉字宽
        private static readonly (LibraryIcon Icon, string Text)[] _features =
        {
            (LibraryIcon.User, L.Mark("好友房间 · 局域网或公网联机")),
            (LibraryIcon.Star, L.Mark("AI 对战 · 晋级挑战 Boss")),
            (LibraryIcon.Trophy, L.Mark("大赛模式 · 接入 OBS 直播"))
        };

        private readonly HomeCardFrame _frame;
        private readonly CanvasGroup _copy;
        private readonly Image _statusDot;
        private readonly HomeRoomArt _room;

        internal HomeMultiplayerCard(Transform parent, Action onClick)
        {
            _frame = new HomeCardFrame(parent, "MultiplayerCard", HomeTheme.Layout.HERO_RADIUS, null, 0.985f);
            _frame.Button.onClick.AddListener(() =>
            {
                _frame.Shake();
                _room.Poke();
                onClick?.Invoke();
            });

            RectTransform content = _frame.Content;
            _copy = content.gameObject.AddComponent<CanvasGroup>();
            Color32 tint = HomeTheme.Colors.Periwinkle;

            RectTransform art = LibraryUi.CreateRect("Room", content);
            LibraryUi.Stretch(art);
            // Every frame moves the notes: a canvas of its own keeps the re-batching local.
            art.gameObject.AddComponent<Canvas>();
            _room = new HomeRoomArt(art);

            float pad = HomeTheme.Layout.HERO_PADDING;
            Vector2 topLeft = new Vector2(0f, 1f);
            Vector2 bottomLeft = Vector2.zero;

            TextMeshProUGUI eyebrow = LibraryWidgets.Label("Eyebrow", content, L.Eyebrow("MULTIPLAYER", "一起来打"), 24f, tint);
            LibraryUi.UseEyebrowFont(eyebrow, 30f);
            LibraryWidgets.Place(eyebrow.rectTransform, topLeft, topLeft, new Vector2(pad, -pad + 4f), new Vector2(TEXT_WIDTH - pad, 30f));

            TextMeshProUGUI title = LibraryWidgets.Label("Title", content, L.T("多人模式"), 96f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryUi.FitWidth(title);
            LibraryWidgets.Place(title.rectTransform, topLeft, topLeft, new Vector2(pad - 4f, -pad - 34f), new Vector2(TEXT_WIDTH, 120f));

            TextMeshProUGUI description = LibraryWidgets.Label(
                "Description", content, L.T("和朋友联机，挑战 AI，或办一场直播比赛"), 23f, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.Place(description.rectTransform, topLeft, topLeft, new Vector2(pad, -pad - 160f),
                new Vector2(TEXT_WIDTH - pad, 34f));

            // What the mode will offer, above the status.
            float featureBottom = pad + STATUS_HEIGHT + 44f;
            for (int i = 0; i < _features.Length; i++)
            {
                RectTransform row = LibraryUi.CreateRect("Feature" + i, content);
                float y = featureBottom + (_features.Length - 1 - i) * FEATURE_PITCH;
                LibraryWidgets.Place(row, bottomLeft, bottomLeft, new Vector2(pad, y), new Vector2(TEXT_WIDTH - pad, 44f));
                Image badge = LibraryWidgets.Panel("Badge", row, 22f, HomeTheme.Colors.WithAlpha(tint, 34));
                LibraryWidgets.Place(badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(44f, 44f));
                LibraryWidgets.Icon(badge.transform, _features[i].Icon, Color.Lerp(tint, Color.white, 0.35f), 24f);
                TextMeshProUGUI text = LibraryWidgets.Label("Text", row, L.T(_features[i].Text), 22f, LibraryTheme.Colors.TextSecondary);
                LibraryWidgets.Inset(text.rectTransform, 62f, 0f, 0f, 0f);
            }

            // 即将推出, in the place the library card's call to action takes, with a breathing light.
            Image status = LibraryWidgets.Panel("Status", content, STATUS_HEIGHT * 0.5f, HomeTheme.Colors.Chip);
            LibraryWidgets.Outline(status, STATUS_HEIGHT * 0.5f);
            LibraryWidgets.Place(status.rectTransform, bottomLeft, bottomLeft, new Vector2(pad, pad), new Vector2(214f, STATUS_HEIGHT));
            _statusDot = LibraryWidgets.Panel("Dot", status.transform, 6f, tint);
            LibraryWidgets.Place(_statusDot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(38f, 0f), new Vector2(12f, 12f));
            TextMeshProUGUI statusLabel = LibraryWidgets.Label(
                "Label", status.transform, L.T("即将推出"), 25f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            LibraryUi.FitWidth(statusLabel);
            LibraryWidgets.Inset(statusLabel.rectTransform, 62f, 0f, 20f, 0f);
        }

        public RectTransform Root => _frame.Root;
        public CanvasGroup Group => _frame.Group;
        public GameObject Surface => _frame.Surface.gameObject;

        public bool Interactable
        {
            set => _frame.Button.interactable = value;
        }

        /// <summary>Fades the copy and the room without fading the card itself.</summary>
        public void SetInnerAlpha(float alpha) => _copy.alpha = alpha;

        /// <inheritdoc cref="HomeCardFrame.SetCovering"/>
        public void SetCovering(float amount) => _frame.SetCovering(amount);

        public void Tick(double time)
        {
            float phase = (float)(time % BREATHE_SECONDS / BREATHE_SECONDS) * Mathf.PI * 2f;
            Color dot = _statusDot.color;
            dot.a = 0.45f + 0.55f * (0.5f + 0.5f * Mathf.Sin(phase));
            _statusDot.color = dot;
            _room.Tick(time);
        }

        internal void Dispose()
        {
            _frame.StopShake();
            _room.Dispose();
        }
    }

    /// <summary>
    /// The room on the 多人模式 card: four note lanes side by side, tilted like the library card's
    /// jackets and running off the card's top and bottom, one lane for each seat. Three players
    /// play the same song, each at their own difficulty: notes come down and land on each lane's
    /// line, a judgement rises over it and the player's score under their avatar climbs. The fourth
    /// lane is empty, its seat waiting with a breathing plus. The song is the length of the home
    /// page's idle loop, so the scores start again from zero with it. A tap lights every lane at once.
    /// </summary>
    internal sealed class HomeRoomArt : IHomeCardArt
    {
        private const int LANES = 4;
        private const float LANE_WIDTH = 106f;
        private const float LANE_GAP = 16f;
        private const float BOARD_WIDTH = LANES * LANE_WIDTH + (LANES - 1) * LANE_GAP;
        private const float BOARD_HEIGHT = 1500f;

        /// <summary>From the card's right edge to the board's.</summary>
        private const float RIGHT = 28f;
        private const float TILT = -12f;

        /// <summary>The line notes land on, below the board's middle.</summary>
        private const float JUDGE_Y = -96f;

        /// <summary>Canvas units a note falls each second.</summary>
        private const float SPEED = 300f;

        /// <summary>Notes fade in between these heights above the line.</summary>
        private const float FADE_FROM = 520f;
        private const float FADE_TO = 760f;

        /// <summary>The chart is one bar of sixteen steps, over and over.</summary>
        private const int STEPS = 16;
        private const float STEP_SECONDS = 0.25f;
        private const float LOOP = STEPS * STEP_SECONDS;

        /// <summary>The song: the home page's idle loop, a whole number of bars.</summary>
        private const float SONG = HomeTheme.Motion.IDLE_PERIOD;

        private const int MAX_SCORE = 1000000;
        private const float GREAT_SHARE = 0.8f;
        private const float JUDGEMENT_SECONDS = 0.5f;
        private const float BREATHE_SECONDS = 2.4f;

        private readonly Lane[] _lanes = new Lane[LANES];
        private float _burst;
        private MotionHandle _burstMotion;

        internal HomeRoomArt(RectTransform root)
        {
            Vector2 center = new Vector2(0.5f, 0.5f);
            Vector2 rightMiddle = new Vector2(1f, 0.5f);
            Image glow = LibraryUi.CreateImage("Glow", root, HomeTheme.Colors.WithAlpha(HomeTheme.Colors.Periwinkle, 70));
            glow.sprite = LibraryShapes.Glow();
            glow.raycastTarget = false;
            LibraryWidgets.Place(glow.rectTransform, rightMiddle, center, new Vector2(-RIGHT - BOARD_WIDTH * 0.5f, JUDGE_Y * 0.5f),
                new Vector2(1100f, 1100f));

            RectTransform board = LibraryUi.CreateRect("Board", root);
            LibraryWidgets.Place(board, rightMiddle, center, new Vector2(-RIGHT - BOARD_WIDTH * 0.5f, 0f), new Vector2(BOARD_WIDTH, BOARD_HEIGHT));
            board.localEulerAngles = new Vector3(0f, 0f, TILT);

            // The hardest chart has the most notes; GREAT marks the notes that player is a little off on.
            _lanes[0] = new Lane(board, 0, HomeTheme.Colors.Periwinkle, L.Keep("MASTER"), "master",
                new[] { 0, 2, 3, 4, 6, 8, 9, 10, 12, 13, 14 }, new[] { 9 });
            _lanes[1] = new Lane(board, 1, HomeTheme.Colors.Violet, L.Keep("EXPERT"), "expert",
                new[] { 0, 2, 4, 6, 8, 10, 12, 14 }, new[] { 6 });
            _lanes[2] = new Lane(board, 2, HomeTheme.Colors.Rose, L.Keep("HARD"), "hard",
                new[] { 0, 4, 6, 8, 12, 14 }, Array.Empty<int>());
            _lanes[3] = Lane.Waiting(board, 3);
            Tick(0d);
        }

        public void Tick(double time)
        {
            float breathe = 0.5f + 0.5f * Mathf.Sin((float)(time % BREATHE_SECONDS / BREATHE_SECONDS) * Mathf.PI * 2f);
            for (int i = 0; i < _lanes.Length; i++)
            {
                _lanes[i].Apply(time, _burst, breathe);
            }
        }

        public void Poke()
        {
            _burstMotion.TryCancel();
            _burstMotion = LMotion.Create(1f, 0f, 0.8f)
                .WithEase(Ease.OutCubic)
                .WithScheduler(HomeMotion.Scheduler)
                .Bind(this, static (value, art) => art._burst = value);
        }

        public void Dispose() => _burstMotion.TryCancel();

        /// <summary>A hit's light: up at once, then dying away; nothing before it.</summary>
        private static float Hit(float since) => since < 0f ? 0f : Mathf.Clamp01(since / 0.03f) * Mathf.Exp(-since * 7f);

        /// <summary>One seat's lane: its notes, the line they land on, the judgement, and the player under it.</summary>
        private sealed class Lane
        {
            private readonly bool _taken;
            private readonly Color32 _tint;
            private readonly float _x;
            private readonly int[] _steps;
            private readonly bool[] _great;
            private readonly int _greatsPerLoop;
            private readonly float _pointsPerNote;
            private readonly RectTransform[] _notes;
            private readonly Image[] _noteImages;
            private readonly Image _judge;
            private readonly Image _flash;
            private readonly TextMeshProUGUI _perfect;
            private readonly TextMeshProUGUI _greatLabel;
            private readonly RectTransform _seat;
            private readonly Image _seatRim;
            private readonly Image _mark;
            private readonly TextMeshProUGUI _score;
            private readonly char[] _scoreText = new char[16];
            private int _shownScore = -1;

            private Lane(RectTransform board, int index, bool taken, Color32 tint, string difficulty, string difficultyType,
                int[] steps, int[] greats)
            {
                _taken = taken;
                _tint = tint;
                _x = (index - (LANES - 1) * 0.5f) * (LANE_WIDTH + LANE_GAP);
                _steps = steps;
                _great = new bool[steps.Length];
                for (int i = 0; i < steps.Length; i++)
                {
                    _great[i] = Array.IndexOf(greats, steps[i]) >= 0;
                }

                _greatsPerLoop = greats.Length;
                int notesPerSong = Mathf.RoundToInt(SONG / LOOP) * steps.Length;
                _pointsPerNote = notesPerSong > 0 ? (float)MAX_SCORE / notesPerSong : 0f;

                Vector2 center = new Vector2(0.5f, 0.5f);
                Color32 rimTint = taken ? HomeTheme.Colors.WithAlpha(tint, 80) : HomeTheme.Colors.WithAlpha(Color.white, 28);
                Image back = LibraryWidgets.Panel("Lane" + index, board, 18f,
                    taken ? Color.Lerp(HomeTheme.Colors.Card, tint, 0.1f) : Color.Lerp(HomeTheme.Colors.Card, Color.white, 0.025f));
                LibraryWidgets.Place(back.rectTransform, center, center, new Vector2(_x, 0f), new Vector2(LANE_WIDTH, BOARD_HEIGHT));
                RectTransform lane = back.rectTransform;

                if (taken)
                {
                    // Brighter toward the line.
                    Image wash = LibraryWidgets.Shape("Wash", lane, HomeShapes.FadeDown(), HomeTheme.Colors.WithAlpha(tint, 52));
                    wash.type = Image.Type.Simple;
                    LibraryWidgets.Place(wash.rectTransform, center, new Vector2(0.5f, 0f), new Vector2(0f, JUDGE_Y), new Vector2(LANE_WIDTH, 560f));
                }

                _judge = LibraryWidgets.Panel("Line", lane, 3f, taken ? Color.Lerp(tint, Color.white, 0.5f) : (Color)HomeTheme.Colors.WithAlpha(Color.white, 46));
                LibraryWidgets.Place(_judge.rectTransform, center, center, new Vector2(0f, JUDGE_Y), new Vector2(LANE_WIDTH - 18f, 6f));

                if (taken)
                {
                    _flash = LibraryUi.CreateImage("Flash", lane, tint);
                    _flash.sprite = LibraryShapes.Glow();
                    _flash.raycastTarget = false;
                    LibraryWidgets.Place(_flash.rectTransform, center, center, new Vector2(0f, JUDGE_Y), new Vector2(210f, 120f));

                    _notes = new RectTransform[steps.Length];
                    _noteImages = new Image[steps.Length];
                    for (int i = 0; i < steps.Length; i++)
                    {
                        // Every half bar a critical note, in gold.
                        Color32 color = steps[i] % 8 == 0 ? HomeTheme.Colors.Gold : (Color32)Color.Lerp(tint, Color.white, 0.3f);
                        Image note = LibraryWidgets.Panel("Note" + i, lane, 10f, color);
                        LibraryWidgets.Place(note.rectTransform, center, center, new Vector2(0f, JUDGE_Y), new Vector2(LANE_WIDTH - 24f, 20f));
                        Image shine = LibraryWidgets.Panel("Shine", note.transform, 2f, HomeTheme.Colors.WithAlpha(Color.white, 170));
                        LibraryWidgets.Place(shine.rectTransform, center, center, Vector2.zero, new Vector2(LANE_WIDTH - 52f, 4f));
                        _notes[i] = note.rectTransform;
                        _noteImages[i] = note;
                    }

                    _perfect = Judgement(lane, L.Keep("PERFECT"), DanCopy.JudgeColors[0]);
                    _greatLabel = Judgement(lane, L.Keep("GREAT"), DanCopy.JudgeColors[1]);
                }

                // The player: avatar, score and difficulty under the line.
                _seat = LibraryUi.CreateRect("Seat", lane);
                LibraryWidgets.Place(_seat, center, center, new Vector2(0f, JUDGE_Y - 66f), new Vector2(58f, 58f));
                if (taken) LibraryWidgets.Shadow(_seat, 29f, 18f, 6f, 110);
                Image disc = LibraryWidgets.Panel("Disc", _seat, 29f,
                    taken ? Color.Lerp(HomeTheme.Colors.Card, tint, 0.32f) : Color.Lerp(HomeTheme.Colors.Card, Color.white, 0.05f));
                LibraryUi.Stretch(disc.rectTransform);
                _seatRim = LibraryWidgets.Shape("Rim", _seat, LibraryShapes.Ring(29f, 2.5f), taken ? tint : (Color32)Color.white);
                LibraryUi.Stretch(_seatRim.rectTransform);
                _mark = taken
                    ? LibraryWidgets.Icon(_seat, LibraryIcon.User, Color.Lerp(tint, Color.white, 0.5f), 30f)
                    : LibraryWidgets.Icon(_seat, LibraryIcon.Add, LibraryTheme.Colors.TextMuted, 26f);

                if (taken)
                {
                    _score = LibraryWidgets.Label("Score", lane, "0", 26f, LibraryTheme.Colors.TextPrimary,
                        FontStyles.Normal, TextAlignmentOptions.Center);
                    LibraryUi.UseCondensedFont(_score);
                    _score.overflowMode = TextOverflowModes.Overflow;
                    LibraryWidgets.Place(_score.rectTransform, center, center, new Vector2(0f, JUDGE_Y - 120f), new Vector2(LANE_WIDTH, 32f));

                    Color32 level = LibraryTheme.Colors.Difficulty(difficultyType);
                    Image chip = LibraryWidgets.Panel("Difficulty", lane, 12f, HomeTheme.Colors.WithAlpha(level, 40));
                    LibraryWidgets.Place(chip.rectTransform, center, center, new Vector2(0f, JUDGE_Y - 158f), new Vector2(84f, 24f));
                    TextMeshProUGUI label = LibraryWidgets.Label("Label", chip.transform, difficulty, 15f, level,
                        FontStyles.Normal, TextAlignmentOptions.Center);
                    LibraryUi.UseSpacedCondensedFont(label, 8f);
                    label.overflowMode = TextOverflowModes.Overflow;
                    LibraryUi.Stretch(label.rectTransform);
                }
                else
                {
                    TextMeshProUGUI waiting = LibraryWidgets.Label("Waiting", lane, L.T("等待加入"), 18f, LibraryTheme.Colors.TextMuted,
                        FontStyles.Normal, TextAlignmentOptions.Center);
                    waiting.overflowMode = TextOverflowModes.Overflow;
                    LibraryWidgets.Place(waiting.rectTransform, center, center, new Vector2(0f, JUDGE_Y - 120f), new Vector2(LANE_WIDTH, 28f));
                }

                Image rim = LibraryWidgets.Shape("Rim", lane, LibraryShapes.Ring(18f, 1.5f), rimTint);
                LibraryUi.Stretch(rim.rectTransform);
            }

            internal Lane(RectTransform board, int index, Color32 tint, string difficulty, string difficultyType, int[] steps, int[] greats)
                : this(board, index, true, tint, difficulty, difficultyType, steps, greats)
            {
            }

            internal static Lane Waiting(RectTransform board, int index) =>
                new Lane(board, index, false, Color.white, null, null, Array.Empty<int>(), Array.Empty<int>());

            /// <param name="burst">1 just after a tap, when every lane lights at once.</param>
            /// <param name="breathe">0 to 1 and back: the empty seat's wait.</param>
            internal void Apply(double time, float burst, float breathe)
            {
                if (!_taken)
                {
                    Color mark = LibraryTheme.Colors.TextMuted;
                    mark.a = Mathf.Lerp(0.35f, 0.9f, breathe);
                    _mark.color = mark;
                    _seatRim.color = HomeTheme.Colors.WithAlpha(Color.white, (byte)Mathf.RoundToInt(Mathf.Lerp(40f, 120f, breathe)));
                    float plus = Mathf.Lerp(0.92f, 1.04f, breathe);
                    _mark.rectTransform.localScale = new Vector3(plus, plus, 1f);
                    return;
                }

                float bar = (float)(time % LOOP);
                float since = LOOP;
                int last = 0;
                int landed = 0;
                int greatsLanded = 0;
                for (int i = 0; i < _steps.Length; i++)
                {
                    float at = _steps[i] * STEP_SECONDS;
                    float ahead = at - bar;
                    if (ahead <= 0f)
                    {
                        landed++;
                        if (_great[i]) greatsLanded++;
                    }

                    if (ahead < 0f) ahead += LOOP;
                    float height = ahead * SPEED;
                    _notes[i].anchoredPosition = new Vector2(0f, JUDGE_Y + height);
                    Color color = _noteImages[i].color;
                    color.a = 1f - Mathf.SmoothStep(0f, 1f, (height - FADE_FROM) / (FADE_TO - FADE_FROM));
                    _noteImages[i].color = color;

                    float after = bar - at;
                    if (after < 0f) after += LOOP;
                    if (after < since)
                    {
                        since = after;
                        last = i;
                    }
                }

                float hit = Mathf.Max(Hit(since), burst);
                _flash.color = HomeTheme.Colors.WithAlpha(_tint, (byte)Mathf.RoundToInt(200f * hit));
                _judge.color = Color.Lerp(Color.Lerp(_tint, Color.white, 0.5f), Color.white, hit);
                float pop = 1f + 0.08f * hit;
                _seat.localScale = new Vector3(pop, pop, 1f);
                _seatRim.color = Color.Lerp(_tint, Color.white, 0.6f * hit);

                float rise = Mathf.Clamp01(since / JUDGEMENT_SECONDS);
                bool great = _great[last];
                Judge(great ? _greatLabel : _perfect, rise);
                Judge(great ? _perfect : _greatLabel, 1f);

                // The score: every note landed so far in the song, a GREAT worth a little less.
                double inSong = time % SONG;
                int bars = (int)(inSong / LOOP);
                int notes = bars * _steps.Length + landed;
                int greats = bars * _greatsPerLoop + greatsLanded;
                int score = Mathf.Min(MAX_SCORE, Mathf.RoundToInt((notes - greats + greats * GREAT_SHARE) * _pointsPerNote));
                if (score != _shownScore)
                {
                    _shownScore = score;
                    _score.SetCharArray(_scoreText, 0, Digits(score, _scoreText));
                }
            }

            private static TextMeshProUGUI Judgement(RectTransform lane, string text, Color32 color)
            {
                TextMeshProUGUI label = LibraryWidgets.Label(text, lane, text, 17f, color, FontStyles.Normal, TextAlignmentOptions.Center);
                LibraryUi.UseSpacedCondensedFont(label, 6f);
                label.overflowMode = TextOverflowModes.Overflow;
                LibraryWidgets.Place(label.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, JUDGE_Y + 40f),
                    new Vector2(LANE_WIDTH + 20f, 24f));
                return label;
            }

            /// <param name="rise">0 as the note lands, 1 once the word has risen and gone.</param>
            private static void Judge(TextMeshProUGUI label, float rise)
            {
                Color color = label.color;
                color.a = rise >= 1f ? 0f : 1f - rise * rise;
                label.color = color;
                if (rise >= 1f) return;
                label.rectTransform.anchoredPosition = new Vector2(0f, JUDGE_Y + 40f + 22f * (1f - (1f - rise) * (1f - rise)));
                float scale = 1f + 0.18f * Mathf.Clamp01(1f - rise * 6f);
                label.rectTransform.localScale = new Vector3(scale, scale, 1f);
            }

            /// <summary>Writes <paramref name="value"/> with thousands separators; returns the length.</summary>
            private static int Digits(int value, char[] buffer)
            {
                int length = 0;
                int group = 0;
                Span<char> reversed = stackalloc char[16];
                do
                {
                    if (group == 3)
                    {
                        reversed[length++] = ',';
                        group = 0;
                    }

                    reversed[length++] = (char)('0' + value % 10);
                    value /= 10;
                    group++;
                }
                while (value > 0);

                for (int i = 0; i < length; i++)
                {
                    buffer[i] = reversed[length - 1 - i];
                }

                return length;
            }
        }
    }
}
