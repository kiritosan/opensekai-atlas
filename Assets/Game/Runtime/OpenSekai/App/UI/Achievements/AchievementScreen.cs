using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LitMotion;
using OpenSekai.App.Library;
using OpenSekai.Shared.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The 成就 part: how many levels are unlocked and the latest ones on the left, every achievement
    /// with its medal and progress on the right, filtered by the backend's groups. Progress comes
    /// from an immutable progress snapshot. A tap on a reached one unlocks it and hands over its medal and avatar. Like the
    /// other parts it builds its own camera and canvas in the Library scene.
    /// </summary>
    public sealed class AchievementScreen : HomePageScreen
    {
        private sealed class EntryData
        {
            internal readonly IReadOnlyList<AchievementProgress> Items;
            internal readonly IReadOnlyList<AchievementSeries> Series;
            internal readonly IReadOnlyList<AchievementSeries> Sorted;
            internal readonly IReadOnlyList<AchievementProgress> Recent;

            internal EntryData(IReadOnlyList<AchievementProgress> items)
            {
                Items = items;
                Series = AchievementSeries.Group(items);
                Sorted = AchievementSeries.Sort(Series);
                Recent = items.Where(item => item.UnlockedAtUtc.HasValue)
                    .OrderByDescending(item => item.UnlockedAtUtc.Value).ToArray();
            }
        }

        private static readonly EntryData _empty = new(Array.Empty<AchievementProgress>());
        private EntryData _data = _empty;
        private Task<EntryData> _preparation;
        private IEnumerator<object> _binding;
        private IReadOnlyList<AchievementProgress> _source;
        private Vector2 _preparedSize;
        private bool _prepared;
        private bool _prepareFailed;
        private PlayerProfileStore _store;
        private readonly HashSet<string> _newAvatars = new HashSet<string>(StringComparer.Ordinal);
        private Camera _camera;
        private GameObject _canvasRoot;
        private Canvas _canvas;
        private GraphicRaycaster _raycaster;
        private Image _curtain;
        private MotionHandle _curtainMotion;
        private LibrarySettingsPanel _settings;
        private AchievementUnlockPopup _preview;
        private AchievementRewardPanel _rewards;
        private UiToast _toast;
        private bool _presented;

        /// <summary>The back button (and back with nothing open): leave the part.</summary>
        internal event Action BackRequested;

        internal bool IsPresented => _presented;
        internal bool IsEntryPrepared => _prepared;

        /// <summary>The store the page reads; the local profile unless a tool swapped in another.</summary>
        internal PlayerProfileStore Store
        {
            get => _store ?? PlayerProfileStore.Local;
            set
            {
                if (_store != value) ResetPreparation();
                _store = value;
            }
        }

        internal AchievementView View { get; private set; }

        internal RectTransform ModalLayer { get; private set; }

        /// <summary>Every goal, in the backend's order.</summary>
        internal IReadOnlyList<AchievementProgress> Items => _data.Items;
        internal IReadOnlyList<AchievementProgress> Recent => _data.Recent;

        /// <summary>The goals as achievements with their levels, in the backend's order.</summary>
        internal IReadOnlyList<AchievementSeries> Series => _data.Series;

        /// <summary>Plays on record; null when they could not be read.</summary>
        internal int? PlayCount { get; private set; }

        internal AchievementCategory Filter { get; private set; }

        /// <summary>Why the goals could not be read; null when they were.</summary>
        internal string LoadError { get; private set; }

        internal static AchievementScreen Create(bool deferBuild = false)
        {
            var host = new GameObject("AchievementScreen");
            AchievementScreen screen = host.AddComponent<AchievementScreen>();
            screen.BeginLayout(screen.Build(), deferBuild);
            return screen;
        }

        // ---------------------------------------------------------------- presentation

        internal override void SetPresented(bool presented, bool animate)
        {
            FinishBuild();
            _presented = presented;
            _curtainMotion.TryCancel();
            _curtainMotion = default;
            _curtain.gameObject.SetActive(false);
            _camera.enabled = presented;
            _raycaster.enabled = presented;
            if (!presented)
            {
                _settings?.Hide();
                _preview?.Hide();
                _rewards.Close();
                _toast.Hide();
                View.Stop();
            }

            // The canvas, not the objects: switching the tree off and on rebuilt the whole page each way.
            _canvas.enabled = presented;
            if (!presented) return;
            bool reuse = _prepared && _preparedSize == ((RectTransform)_canvasRoot.transform).rect.size;
            if (reuse)
            {
                try { reuse = ReferenceEquals(_source, Store.ReadAchievements()); }
                catch (Exception) { reuse = false; } // Reload displays the storage error.
            }
            // Unchanged progress keeps the bound page for the next opening too; it used to be dropped
            // here, so every later opening read and bound it all again (X-E2).
            if (!reuse) Reload();
            if (!animate)
            {
                View.SkipEnter();
                return;
            }

            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtainMotion = LMotion.Create(1f, 0f, LibraryTheme.Motion.SLOW)
                .WithEase(LibraryTheme.Motion.FADE_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() => _curtain.gameObject.SetActive(false))
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
            View.PlayEnter();
        }

        internal void PlayExit(Action onCovered)
        {
            if (!_presented)
            {
                onCovered?.Invoke();
                return;
            }

            _curtainMotion.TryCancel();
            _curtain.gameObject.SetActive(true);
            _curtain.transform.SetAsLastSibling();
            _curtain.raycastTarget = true;
            _curtainMotion = LMotion.Create(0f, 1f, LibraryTheme.Motion.STANDARD)
                .WithEase(LibraryTheme.Motion.EXIT_EASE)
                .WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() =>
                {
                    _curtainMotion = default;
                    onCovered?.Invoke();
                })
                .Bind(alpha => _curtain.color = WithAlpha(LibraryTheme.Colors.Ground, alpha));
        }

        /// <summary>The Android back key: closes the reward card or the settings when they are open. False with nothing open.</summary>
        internal bool TryHandleBack()
        {
            if (_curtainMotion.IsActive()) return true;
            if (_rewards.IsOpen)
            {
                _rewards.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            if (_settings != null && _settings.IsOpen)
            {
                _settings.Back();
                return true;
            }

            return false;
        }

        internal void Back() => BackRequested?.Invoke();

        internal void OpenSettings()
        {
            if (_settings == null) _settings = LibrarySettingsPanel.Create(ModalLayer, null);
            _settings.transform.SetAsLastSibling();
            _settings.Show();
        }

        // ---------------------------------------------------------------- data

        internal override LibraryShapes.RoundPreload ShapesForEntry()
        {
            var shapes = new LibraryShapes.RoundPreload();
            AchievementView.PrepareShapes(shapes);
            AchievementRewardPanel.PrepareShapes(shapes);
            return shapes;
        }

        internal override bool PrepareContent(Vector2 canvasSize, double deadline)
        {
            if (_preparedSize != canvasSize && (_prepared || _binding != null)) ResetPreparation();
            if (_prepared) return true;
            if (_preparation == null && !_prepareFailed)
            {
                try
                {
                    var source = Store.ReadAchievements();
                    PlayCount = Store.ReadHistory(0, 1).TotalCount;
                    _source = source;
                    _preparation = Task.Run(() => new EntryData(source));
                }
                catch (Exception) { _prepareFailed = true; } // Normal presentation handles unreadable saves.
            }
            if (!IsBuilt)
            {
                // The tree is active from the start with its canvas off, so TMP and uGUI lay out
                // each new graphic across frames; the canvas, camera and raycaster wait for handoff.
                AdvanceBuild();
                return false;
            }
            if (_prepareFailed) return true;
            if (!_preparation.IsCompleted) return false;
            if (_binding == null)
            {
                _data = _preparation.GetAwaiter().GetResult();
                LoadError = null;
                _preparedSize = canvasSize;
                _binding = View.BindSteps();
            }
            if (_binding.MoveNext()) return false;
            _binding.Dispose();
            _binding = null;
            _prepared = true;
            return true;
        }

        internal void InvalidatePreparedProgress(IReadOnlyList<AchievementProgress> current)
        {
            if (_prepareFailed || !ReferenceEquals(_source, current)) ResetPreparation();
        }

        private void ResetPreparation()
        {
            _binding?.Dispose();
            _binding = null;
            _prepared = false;
            _prepareFailed = false;
            _source = null;
            _preparation = null;
        }

        internal void Reload()
        {
            ResetPreparation();
            _data = _empty;
            PlayCount = null;
            try
            {
                ReadItems();
                PlayCount = Store.ReadHistory(0, 1).TotalCount;
                LoadError = null;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Achievements] Could not read the progress: " + exception);
                LoadError = exception is InvalidDataException ? L.T("游玩记录无法识别，请检查运行日志") : L.T("成就读取失败，请稍后重试");
            }

            View.Bind();
            if (LoadError != null) return;
            _prepared = true;
            _preparedSize = ((RectTransform)_canvasRoot.transform).rect.size;
        }

        private void Update() => View?.ContinueBinding();

        /// <summary>Shows only the goals of <paramref name="category"/>; <see cref="AchievementCategory.All"/> shows every one.</summary>
        internal void SetFilter(AchievementCategory category)
        {
            if (category == Filter) return;
            Filter = category;
            UiSound.Play(UiCue.Select);
            View.BindList(true);
        }

        /// <summary>The achievements the current filter lets through, what can be unlocked first.</summary>
        internal IReadOnlyList<AchievementSeries> Filtered()
        {
            if (Filter == AchievementCategory.All) return _data.Sorted;
            var filtered = new List<AchievementSeries>();
            foreach (AchievementSeries series in _data.Sorted)
            {
                if (Filter == AchievementCategory.All || AchievementCopy.For(series.Steps[0]).Category == Filter) filtered.Add(series);
            }

            return filtered;
        }

        /// <summary>
        /// Unlocks a reached goal and returns its achievement as it stands then. Null when it could
        /// not be saved, which the page says; nothing has changed then.
        /// </summary>
        internal AchievementSeries Unlock(string id)
        {
            try
            {
                // Its avatar only when this unlock handed it over: the toast names nothing not received (X-E6).
                if (Store.ClaimAchievement(id).AvatarId != null) _newAvatars.Add(id);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                exception is InvalidOperationException)
            {
                Debug.LogWarning("[Achievements] Could not unlock " + id + ": " + exception.Message);
                UiSound.Play(UiCue.Error);
                _toast.Show(exception is InvalidOperationException ? L.T("现在还不能解锁，请稍后再试") : L.T("解锁没有保存，请稍后再试"));
                return null;
            }

            // Rows are mid-burst and reorder after it: the next opening binds the page afresh. The whole
            // preparation goes, not just the flag: its finished task still holds the progress from before
            // this unlock, and the home's draw-ahead would bind that again under the new source, so the
            // unlocked level showed as claimable on every later opening.
            ResetPreparation();
            try
            {
                ReadItems();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                exception is InvalidOperationException || exception is InvalidDataException)
            {
                // Saved; only reading the progress back failed. The page says so, not "not saved" (X-E5).
                Debug.LogWarning("[Achievements] Unlocked " + id + " but could not read the progress again: " + exception.Message);
                UiSound.Play(UiCue.Error);
                Reload();
                _toast.Show(L.T("已解锁，进度暂时读不出来，请稍后再试"));
                return null;
            }

            foreach (AchievementSeries series in Series)
            {
                if (series.IndexOf(id) >= 0) return series;
            }

            return null;
        }

        /// <summary>Says what the goal just unlocked has given.</summary>
        internal void Announce(AchievementProgress goal)
        {
            string received = AchievementCopy.Received(goal, _newAvatars.Remove(goal.Id));
            if (received != null) _toast.Show(received, 2.6f);
        }

        /// <summary>What <paramref name="goal"/> gives, large.</summary>
        internal void ShowReward(AchievementProgress goal) => _rewards.Open(goal);

        internal void HideReward() => _rewards.Close();

        private void ReadItems()
        {
            _source = Store.ReadAchievements();
            _data = new EntryData(_source);
        }

        /// <summary>The unlock card for <paramref name="ids"/>, held at <paramref name="seconds"/> in, for screenshots.</summary>
        internal void PreviewUnlock(IReadOnlyList<string> ids, string context, float seconds)
        {
            _preview ??= new AchievementUnlockPopup((RectTransform)_canvasRoot.transform, 18f);
            if (_preview.Bind(ids, context)) _preview.Seek(seconds);
        }

        internal void EndPreview() => _preview?.Hide();

        // ---------------------------------------------------------------- building

        private IEnumerator<object> Build()
        {
            _camera = CreateCamera();
            _camera.enabled = false;
            _camera.transform.SetParent(transform, false);
            _canvasRoot = new GameObject("AchievementCanvas", typeof(RectTransform));
            _canvasRoot.SetActive(false);
            _canvasRoot.transform.SetParent(transform, false);
            Canvas canvas = _canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = _camera;
            canvas.planeDistance = 1f;
            canvas.sortingOrder = 10;
            CanvasScaler scaler = _canvasRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            _raycaster = _canvasRoot.AddComponent<GraphicRaycaster>();
            _raycaster.enabled = false;
            // Set up while inactive, so the scaler's OnEnable sees its settings and sizes the canvas now;
            // then active with the canvas off, so each piece pays for its first layout in the build step
            // that makes it and showing the page only switches the canvas on.
            _canvasRoot.SetActive(true);
            canvas.enabled = false;
            _canvas = canvas;

            var root = (RectTransform)_canvasRoot.transform;
            Image background = LibraryUi.CreateImage("Background", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(background.rectTransform);
            // The 成就 card's gold behind the summary, the home aurora's violet on the far side.
            AddGlow(root, "GlowGold", HomeTheme.Colors.Gold, 0.13f, new Vector2(0f, 1f), new Vector2(360f, -300f), 1700f);
            AddGlow(root, "GlowViolet", HomeTheme.Colors.Violet, 0.1f, new Vector2(1f, 0f), new Vector2(-320f, 160f), 1600f);
            AddGlow(root, "GlowRose", HomeTheme.Colors.Rose, 0.05f, new Vector2(0.65f, 1f), new Vector2(0f, 60f), 1100f);

            yield return null;
            View = new AchievementView(root, this);
            foreach (var step in View.Build()) yield return step;
            ModalLayer = LibraryUi.CreateRect("Modals", root);
            LibraryUi.Stretch(ModalLayer);
            yield return null;
            _rewards = new AchievementRewardPanel(ModalLayer);
            yield return null;
            foreach (var step in _rewards.Build()) yield return step;
            _toast = new UiToast(root, 48f, HomeTheme.Colors.Gold);
            yield return null;
            _curtain = LibraryUi.CreateImage("Curtain", root, LibraryTheme.Colors.Ground);
            LibraryUi.Stretch(_curtain.rectTransform);
            _curtain.raycastTarget = true;
            _curtain.gameObject.SetActive(false);
        }

        private static void AddGlow(RectTransform root, string name, Color32 tint, float alpha, Vector2 anchor, Vector2 position, float size)
        {
            Image glow = LibraryUi.CreateImage(name, root, new Color(tint.r / 255f, tint.g / 255f, tint.b / 255f, alpha));
            glow.sprite = LibraryShapes.Glow();
            glow.raycastTarget = false;
            LibraryWidgets.Place(glow.rectTransform, anchor, new Vector2(0.5f, 0.5f), position, new Vector2(size, size));
        }

        private static Color WithAlpha(Color32 color, float alpha)
        {
            Color value = color;
            value.a = alpha;
            return value;
        }

        private static Camera CreateCamera()
        {
            var cameraObject = new GameObject("AchievementScreenCamera", typeof(Camera));
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = LibraryTheme.Colors.Ground;
            camera.cullingMask = ~0;
            camera.depth = 106f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100f;
            return camera;
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            ResetPreparation();
            _curtainMotion.TryCancel();
            _preview?.Dispose();
            _rewards?.Dispose();
            _toast?.Dispose();
            View?.Dispose();
            // The camera is a child of this object and goes with it.
        }
    }
}
