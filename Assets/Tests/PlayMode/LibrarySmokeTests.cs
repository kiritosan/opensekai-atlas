using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.App;
using OpenSekai.App.Playback;
using OpenSekai.App.Library;
using OpenSekai.App.UI;
using OpenSekai.Charts;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Live.Simulation;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;
using UnityEngine.EventSystems;
using SceneLoader = UnityEngine.SceneManagement.SceneManager;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.Networking;
using TMPro;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>Exercises Library scene assembly and baseline package playback.</summary>
    public class LibrarySmokeTests
    {
        private const string LIBRARY_SCENE_PATH = "Assets/Game/Scenes/Library.unity";
        private const float BOOT_TIMEOUT_SECONDS = 15f;
        private RankingHistory _previousHistory;
        private string _historyRoot;

        [OneTimeSetUp]
        public void UseScratchHistory()
        {
            // The checks below read the source text; a runner whose system language is offered would boot in it.
            LocalizationStartup.Pin(Languages.SOURCE);
            _previousHistory = CustomMusicScorePlayHistoryStorage.RankingOverride;
            _historyRoot = Path.Combine(Path.GetTempPath(), "OpenSekai-SmokeHistory-" + System.Guid.NewGuid().ToString("N"));
            CustomMusicScorePlayHistoryStorage.Ranking = new RankingHistory(
                Path.Combine(_historyRoot, "PlayHistory.jsonl"), new PlayHistorySummaryCache());
        }

        [OneTimeTearDown]
        public void RestorePlayerHistory()
        {
            LocalizationStartup.Unpin();
            CustomMusicScorePlayHistoryStorage.RankingOverride = _previousHistory;
            if (Directory.Exists(_historyRoot)) Directory.Delete(_historyRoot, true);
        }

        [UnityOneTimeTearDown]
        public IEnumerator LeaveLibraryScene() => LibraryTestScene.Leave();

        [Test]
        public void LiveBackgroundCoverFillsTheMasksAtAnySourceResolution()
        {
            var prefab = Resources.Load<GameObject>("live/view/Background2DView");
            Assert.That(prefab, Is.Not.Null);
            var view = Object.Instantiate(prefab).GetComponent<Background2DView>();
            var small = new Texture2D(160, 160);
            var wide = new Texture2D(760, 600);
            try
            {
                const BindingFlags FIELDS = BindingFlags.Instance | BindingFlags.NonPublic;
                var jackets = (SpriteRenderer[])typeof(Background2DView).GetField("jackets", FIELDS).GetValue(view);
                var originalSizes = jackets.Select(jacket => jacket.size).ToArray();
                var camera = (Camera)typeof(Background2DView).GetField("jacketCamera", FIELDS).GetValue(view);
                Vector2[] firstSizes = null;
                var apply = typeof(Background2DView).GetMethod("ApplyJacketTexture", FIELDS);
                foreach (Texture2D texture in new[] { small, wide })
                {
                    apply.Invoke(view, new object[] { texture });
                    for (int i = 0; i < jackets.Length; i++)
                    {
                        var jacket = jackets[i];
                        Assert.That(jacket.size.x, Is.GreaterThanOrEqualTo(originalSizes[i].x));
                        Assert.That(jacket.size.y, Is.GreaterThanOrEqualTo(originalSizes[i].y));
                        if (firstSizes != null)
                            Assert.That(Vector2.Distance(jacket.size, firstSizes[i]), Is.LessThan(0.001f));

                        var mask = jacket.transform.parent.GetComponentInChildren<SpriteMask>(true);
                        var plane = new Plane(jacket.transform.forward, jacket.transform.position);
                        foreach (Vector2 vertex in mask.sprite.vertices)
                        {
                            Vector3 world = mask.transform.TransformPoint(vertex);
                            Ray ray = camera.ViewportPointToRay(camera.WorldToViewportPoint(world));
                            Assert.That(plane.Raycast(ray, out float distance), Is.True);
                            Vector3 local = jacket.transform.InverseTransformPoint(ray.GetPoint(distance));
                            Assert.That(Mathf.Abs(local.x), Is.LessThanOrEqualTo(jacket.size.x * 0.5f + 0.001f));
                            Assert.That(Mathf.Abs(local.y), Is.LessThanOrEqualTo(jacket.size.y * 0.5f + 0.001f));
                        }
                        int side = Mathf.Min(texture.width, texture.height);
                        Assert.That(jacket.sprite.rect,
                            Is.EqualTo(new Rect((texture.width - side) * 0.5f, (texture.height - side) * 0.5f, side, side)));
                    }

                    firstSizes ??= jackets.Select(jacket => jacket.size).ToArray();
                }

                Assert.That(jackets[0].size.x, Is.GreaterThan(originalSizes[0].x), "the central frame needs a larger sprite");
            }
            finally
            {
                Object.Destroy(view.gameObject);
                Object.Destroy(small);
                Object.Destroy(wide);
            }
        }

        [UnityTest]
        public IEnumerator SharedKeysMatchParticlesInBothEffectPacks()
        {
            var cases = new[]
            {
                (NoteCategory.Normal, NoteType.Default, NoteResult.Perfect, NoteDirection.Default, LivePrefabDefine.FX_NORMAL_PERFECT_AURA),
                (NoteCategory.Normal, NoteType.Default, NoteResult.Great, NoteDirection.Default, LivePrefabDefine.FX_NORMAL_GREAT_AURA),
                (NoteCategory.Normal, NoteType.Default, NoteResult.Good, NoteDirection.Default, LivePrefabDefine.FX_NORMAL_GOOD_AURA),
                (NoteCategory.Normal, NoteType.Default, NoteResult.Bad, NoteDirection.Default, null),
                (NoteCategory.Long, NoteType.Critical, NoteResult.Perfect, NoteDirection.Default, LivePrefabDefine.FX_CRITICAL_LONG_AURA),
                (NoteCategory.Flick, NoteType.Default, NoteResult.Perfect, NoteDirection.Left, LivePrefabDefine.FX_FLICK_AURA),
                (NoteCategory.Flick, NoteType.Critical, NoteResult.Perfect, NoteDirection.DownRight, LivePrefabDefine.FX_CRITICAL_FLICK_FLASH),
                (NoteCategory.FrictionFlick, NoteType.Default, NoteResult.Perfect, NoteDirection.Right, LivePrefabDefine.FX_FLICK_FLASH),
                (NoteCategory.Friction, NoteType.Default, NoteResult.Perfect, NoteDirection.Default, LivePrefabDefine.FX_FRICITION_AURA),
                (NoteCategory.Connection, NoteType.Critical, NoteResult.Perfect, NoteDirection.Default, LivePrefabDefine.FX_CRITICAL_CONNECT_AURA)
            };
            for (int pack = 0; pack < 2; pack++)
            {
                var host = new GameObject("Shared hit particles");
                var view = host.AddComponent<TapEffectView>();
                string previous = LiveConfig.EffectBundleName;
                try
                {
                    LiveConfig.SetNoteEffectName(pack);
                    view.Setup(null);
                    var particles = host.GetComponentsInChildren<ParticleSystemController>(true);
                    foreach (var (category, type, result, direction, expectedParticle) in cases)
                    {
                        var note = new NoteBase(default, 1, 5, 6, category, 1, 0, type) { Direction = direction };
                        note.SetJudgeInfoForDecoration(result);
                        view.Excute(note, () => true);
                        var standard = Snapshot();
                        if (expectedParticle != null)
                            Assert.That(standard.Any(particle => particle.name == expectedParticle + "(Clone)"), Is.True, category.ToString());
                        else
                            Assert.That(standard, Is.Empty, result.ToString());
                        StopParticles();

                        note.NativeEffectKind = NextRushEffectKind.None;
                        view.Excute(note, () => true);
                        Assert.That(Snapshot(), Is.EqualTo(standard), $"{category} {type} {result}");
                        Assert.That(host.GetComponentsInChildren<SpriteRenderer>(), Is.Empty);
                        StopParticles();
                    }

                    (string name, Vector3 position, Vector3 scale, Quaternion rotation)[] Snapshot() =>
                        particles.Where(p => p.IsPlaying).OrderBy(p => p.name).ThenBy(p => p.transform.localPosition.x)
                            .Select(p => (p.name, p.transform.localPosition, p.transform.localScale, p.transform.localRotation)).ToArray();

                    void StopParticles()
                    {
                        foreach (var particle in particles.Where(p => p.IsPlaying)) particle.Stop();
                    }
                }
                finally
                {
                    LiveConfig.SetNoteEffectName(previous == LiveConfig.GetEffectBundleName(1) ? 1 : 0);
                    view.Dispose();
                    Object.Destroy(host);
                }
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator NextRushHoldParticlesFollowTheActiveSegmentAndOnlyFakeHoldsWait()
        {
            var host = new GameObject("NextRUSH hold effects");
            var view = host.AddComponent<LongTapEffectView>();
            string previous = LiveConfig.EffectBundleName;
            float previousLead = LiveConfig.ViewLeadSeconds;
            try
            {
                LiveConfig.SetNoteEffectName(0);
                LiveConfig.ViewLeadSeconds = 0;
                view.Setup();
                var timeline = new NextRushScrollTimeline(System.Array.Empty<NextRushScrollTimeline.Change>(), 0);
                MusicScoreInfo At(float time) => new MusicScoreInfo(0, time / 2, time, 120, 4, 1, 1);
                var config = Resources.Load<LiveBundleBuildData>("live/config/LiveBundleBuildData");
                var hold = new GuideNote(At(1f), 1, 3, 4, NoteCategory.Guide, NoteType.Default, config, 1);
                var joint = new HiddenConnectionNote(At(1.5f), 2, 5, 6, NoteCategory.Hidden, NoteType.Default, 1, 0);
                var tail = new HiddenConnectionNote(At(2f), 3, 7, 8, NoteCategory.Hidden, NoteType.Default, 1, 0);
                hold.SetNextRushScroll(timeline, 1d);
                joint.SetNextRushScroll(timeline, 1.5d);
                tail.SetNextRushScroll(timeline, 2d);
                hold.NativeConnector = new NextRushConnectorSegment(51, 1, 1, 1, hasActiveInterval: true);
                joint.NativeConnector = new NextRushConnectorSegment(52, 1, 1, 1, hasActiveInterval: true);
                hold.AddConnectionNote(joint);
                hold.AddNoteListAndSetupChildNote(tail);
                view.Add(hold);
                var particles = host.GetComponentsInChildren<ParticleSystemController>(true);
                bool Normal() => particles.Any(p => p.name == "fx_note_long_hold_gen(Clone)" && p.IsPlaying);
                bool Critical() => particles.Any(p => p.name == "fx_note_critical_long_hold_gen(Clone)" && p.IsPlaying);
                view.Excute(1f);
                view.Excute(1.04f);
                Assert.That(Normal() || Critical(), Is.False);
                view.Excute(1.06f);
                Assert.That(Normal() && !Critical(), Is.True);
                var first = particles.Single(p => p.name == "fx_note_long_hold_gen(Clone)" && p.IsPlaying).transform.localPosition;
                view.Excute(1.6f);
                Assert.That(!Normal() && Critical(), Is.True);
                var later = particles.Single(p => p.name == "fx_note_critical_long_hold_gen(Clone)" && p.IsPlaying).transform.localPosition;
                Assert.That(later.x, Is.GreaterThan(first.x));
                view.Excute(2f);
                Assert.That(Normal() || Critical(), Is.False);
                Assert.That(host.GetComponentsInChildren<SpriteRenderer>(), Is.Empty);

                view.Remove(hold);
                hold.NativeConnector = null;
                hold.RecordHoldingInput(1f);
                view.Add(hold);
                view.Excute(1f);
                Assert.That(Normal(), Is.True, "the original hold lights as soon as it is held");

                view.Remove(hold);
                hold.NativeConnector = new NextRushConnectorSegment(1, 1, 1, 1, hasActiveInterval: true);
                view.Add(hold);
                view.Excute(1f);
                Assert.That(Normal(), Is.True, "a regular NextRUSH hold lights at the same time");
            }
            finally
            {
                LiveConfig.ViewLeadSeconds = previousLead;
                LiveConfig.SetNoteEffectName(previous == LiveConfig.GetEffectBundleName(1) ? 1 : 0);
                view.Clear();
                Object.Destroy(host);
            }
            yield return null;
        }

        private static IEnumerator LoadColdHome()
        {
            // Live round-trip tests leave the persistent scene manager remembering TransitionBlank.
            // Start the scene with the same fresh manager that an app launch gets.
            if (ScreenManager.ExistsInstance) ScreenManager.Instance.ExitScene();
            var manager = Object.FindFirstObjectByType<Sekai.SceneManager>();
            if (manager != null) Object.Destroy(manager.gameObject);
            yield return null;
            yield return SceneLoader.LoadSceneAsync(LIBRARY_SCENE_PATH, LoadSceneMode.Single);
            yield return WaitFor(() => HomeScreen.Current != null, BOOT_TIMEOUT_SECONDS, "building the home page");
        }

        [UnityTest]
        public IEnumerator HomeOpensShopWithRecordedBalanceAndDanBelowClips()
        {
            yield return LoadColdHome();
            var home = HomeScreen.Current;
            var store = new PlayerProfileStore(Path.Combine(_historyRoot, System.Guid.NewGuid().ToString("N")));
            store.History.Submit(new CustomMusicScorePlayHistoryRecord
            {
                SchemaVersion = 3, RecordId = "shop-run", ScoreKey = "shop-song", Ranked = true,
                PlayedAtUtc = "2026-11-22T00:00:00Z", FormulaVersion = RankingRules.FORMULA_VERSION,
                EndReason = PlayResultKind.Completed, MaximumScore = 1000000, Life = 100, PlayLevel = 28,
                TotalComboCount = 10, TotalScore = 1000000, IsFullCombo = true
            }, null, out _);
            store.SpendCoins("receipt", "节拍头像", 40);
            var original = home.ProfileStore;
            try
            {
                home.ProfileStore = store;
                home.ShowHomeImmediately();
                home.SeekHomePage(1f);
                yield return null;
                var shopCard = Card("ShopCard");
                Assert.That(shopCard.parent.name, Is.EqualTo("TopSlot"));
                var button = shopCard.GetComponentInChildren<Button>();
                Assert.That(button.IsInteractable(), Is.True);
                button.onClick.Invoke();
                yield return WaitFor(() => home.IsShopShown, BOOT_TIMEOUT_SECONDS, "opening the shop");
                // The hidden home keeps its objects and its canvas, so coming back neither rebuilds nor
                // rebatches it; only its camera and raycaster are off.
                var homeCanvas = home.transform.Find("HomeCanvas").GetComponent<Canvas>();
                Assert.That(homeCanvas.gameObject.activeSelf, Is.True);
                Assert.That(homeCanvas.enabled, Is.True);
                Assert.That(homeCanvas.worldCamera.enabled || homeCanvas.GetComponent<GraphicRaycaster>().enabled, Is.False);
                var shop = home.GetComponentInChildren<ShopScreen>();
                var labels = shop.GetComponentsInChildren<TextMeshProUGUI>();
                var balance = labels.Single(label => label.name == "Balance");
                // The balance counts up as the page rises.
                yield return WaitFor(() => balance.text == "100", BOOT_TIMEOUT_SECONDS, "the balance settling");
                Assert.That(labels.Single(label => label.name == "Item").text, Is.EqualTo("节拍头像"));
                Assert.That(labels.Single(label => label.name == "Amount").text, Is.EqualTo("−40 金币"));
                Assert.That(shop.View.FindTile("avatar-phoenix_feather"), Is.Not.Null, "the avatars are on sale");
                shop.Back();
                yield return WaitFor(() => !home.IsShopShown && home.IsHomeShown && home.HomePage == 1, BOOT_TIMEOUT_SECONDS, "back from the shop");
                Assert.That(LibraryUi.IsShown(homeCanvas) && homeCanvas.GetComponent<GraphicRaycaster>().enabled, Is.True);
                // The shop goes away with its tiles built and its canvas on and batched: only its camera and
                // raycaster are switched off, so it neither draws nor takes touches.
                var shopCanvas = shop.transform.Find("ShopCanvas").GetComponent<Canvas>();
                Assert.That(shopCanvas.gameObject.activeSelf, Is.True);
                Assert.That(shopCanvas.enabled, Is.True);
                Assert.That(shopCanvas.worldCamera.enabled || shopCanvas.GetComponent<GraphicRaycaster>().enabled, Is.False);
                // Switched off, it keeps the screen's size, so what it laid out while hidden still fits.
                Assert.That(Vector2.Distance(((RectTransform)shopCanvas.transform).rect.size,
                    ((RectTransform)homeCanvas.transform).rect.size), Is.LessThan(0.5f));
                // The 商店 card is still shrinking back into its page; settle it.
                home.ShowHomeImmediately();

                home.SeekHomePage(-1f);
                yield return null;
                var clips = Card("ClipsCard");
                var dan = Card("DanCard");
                Assert.That(dan.parent.parent, Is.EqualTo(clips.parent.parent));
                Assert.That(dan.parent.name, Is.EqualTo("BottomSlot"));
                Assert.That(clips.parent.name, Is.EqualTo("TopSlot"));
                Assert.That(dan.GetComponentInChildren<Button>().IsInteractable(), Is.True);
                dan.GetComponentInChildren<Button>().onClick.Invoke();
                yield return WaitFor(() => home.IsDanShown, BOOT_TIMEOUT_SECONDS, "opening dan below clips");
            }
            finally
            {
                home.ProfileStore = original;
                home.ShowHomeImmediately();
            }

            RectTransform Card(string name) => home.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == name);
        }

        [UnityTest]
        public IEnumerator TheClipsPageBackFromPracticeShowsAtOnceAndPutsTheDraftOnOnceRead()
        {
            string root = Path.Combine(Path.GetTempPath(), "OpenSekai-ClipsRead-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            ClipsScreen clips = null;
            try
            {
                var store = new PracticeClipStore(Path.Combine(root, "clips.json"));
                var template = new PracticeTemplate("热身", new[] { PracticeStep.Play(1f) });
                store.Save(new PracticeClip { Id = "a", Song = "练习曲", ChartKey = "chart", From = 0, To = 3, Template = template });
                store.Save(new PracticeClip { Id = "b", Song = "练习曲", ChartKey = "chart", From = 4, To = 8, Template = template });
                clips = ClipsScreen.Create(null, () => System.Array.Empty<SongPackageItem>(), deferBuild: true);
                clips.ClipStore = store;
                clips.TemplateStore = new PracticeTemplateStore(Path.Combine(root, "templates.json"));

                clips.Restore(new ClipDraft { ClipId = "b", ChartKey = "chart", From = "0:04", To = "0:08", Sequence = "1x" });
                Assert.That(clips.IsPresented, Is.True, "the page shows in the frame it is asked for");
                yield return WaitFor(() => !clips.IsReading, BOOT_TIMEOUT_SECONDS, "reading the clips");
                Assert.That(clips.Records.Select(clip => clip.Id), Is.EqualTo(new[] { "a", "b" }));
                Assert.That(clips.Selected?.Id, Is.EqualTo("b"), "the draft goes on once the clips are in");
                Assert.That(clips.LoadError, Is.Null);

                // A practice started from an edited clip saves the edit on the way back, after the read.
                clips.SetPresented(false, false);
                clips.Restore(new ClipDraft
                {
                    ClipId = "b", ChartKey = "chart", From = "0:05", To = "0:09", Sequence = "1x", SaveOnReturn = true
                });
                yield return WaitFor(() => !clips.IsReading, BOOT_TIMEOUT_SECONDS, "reading the clips again");
                var saved = store.Load().ToDictionary(clip => clip.Id);
                Assert.That(saved.Keys, Is.EquivalentTo(new[] { "a", "b" }), "the edit replaced its clip");
                Assert.That((saved["b"].From, saved["b"].To), Is.EqualTo((5d, (double?)9d)));
                Assert.That(saved["a"].From, Is.Zero);
            }
            finally
            {
                if (clips != null) Object.DestroyImmediate(clips.gameObject);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator SwipingRightOnHomeOpensTheClipsPageAndItsLibraryPicker()
        {
            yield return LoadColdHome();
            var home = HomeScreen.Current;
            home.ShowHomeImmediately();
            yield return null;
            Assert.That(home.HomePage, Is.Zero);
            Assert.That(home.IsClipsShown, Is.False);

            var canvas = home.transform.Find("HomeCanvas").GetComponent<Canvas>();
            var events = EventSystem.current;
            Assert.That(events, Is.Not.Null);
            ClipsScreen clips = null;
            try
            {
                // Start inside the library card even when the test player uses a 4:3 viewport.
                var libraryCard = home.GetComponentsInChildren<RectTransform>().Single(rect => rect.name == "LibraryCard");
                var libraryButton = libraryCard.GetComponentInChildren<Button>();
                Vector2 from = RectTransformUtility.WorldToScreenPoint(canvas.worldCamera,
                    libraryCard.TransformPoint(libraryCard.rect.center));
                Vector2 to = from + Vector2.right * Screen.width * 0.4f;
                yield return WaitFor(() => ExecuteEvents.GetEventHandler<IPointerClickHandler>(Hit(from).gameObject) == libraryButton.gameObject,
                    BOOT_TIMEOUT_SECONDS, "waiting for the library card to receive input");
                var drag = Press(from);
                drag.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(drag.pointerPressRaycast.gameObject);
                Assert.That(drag.pointerDrag, Is.EqualTo(libraryButton.gameObject));
                ExecuteEvents.Execute(drag.pointerDrag, drag, ExecuteEvents.initializePotentialDrag);
                for (int i = 1; i <= 4; i++)
                {
                    Vector2 position = Vector2.Lerp(from, to, i / 4f);
                    drag.delta = position - drag.position;
                    drag.position = position;
                    drag.pointerCurrentRaycast = Hit(position);
                    if (!drag.dragging)
                    {
                        ExecuteEvents.Execute(drag.pointerDrag, drag, ExecuteEvents.beginDragHandler);
                        drag.dragging = true;
                    }
                    ExecuteEvents.Execute(drag.pointerDrag, drag, ExecuteEvents.dragHandler);
                    yield return null;
                }
                ExecuteEvents.Execute(drag.pointerDrag, drag, ExecuteEvents.endDragHandler);
                Assert.That(drag.eligibleForClick, Is.False, "a swipe cancels the library card press");
                Assert.That(home.HomePage, Is.EqualTo(-1), "a rightward drag selects the 更多 page");

                var card = home.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "ClipsCard");
                var button = card.GetComponentInChildren<Button>(true);
                yield return WaitFor(() => button.IsInteractable(),
                    BOOT_TIMEOUT_SECONDS, "settling on the 更多 page after a right swipe");
                Vector2 center = Center(card);
                Assert.That(center.x, Is.GreaterThan(Screen.width * 0.5f), "剪辑 occupies the right column");
                Assert.That(center.y, Is.GreaterThan(Screen.height * 0.5f), "剪辑 occupies the upper card");
                Click(button);
                yield return WaitFor(() => home.IsClipsShown, BOOT_TIMEOUT_SECONDS, "the 剪辑 card growing into its page");
                clips = home.GetComponentInChildren<ClipsScreen>();
                yield return WaitFor(() => clips.GetComponentInChildren<GraphicRaycaster>().enabled, BOOT_TIMEOUT_SECONDS, "the 剪辑 page taking input");
                yield return new WaitForSecondsRealtime(0.5f);

                var page = clips.transform.Find("ClipsCanvas");
                Assert.That(LibraryUi.IsShown(canvas), Is.False, "the home page is hidden under the part");
                Assert.That(page.Find("ClipsPage/TopBar/Title").GetComponent<TextMeshProUGUI>().text, Is.EqualTo("剪辑"));
                var picker = page.Find("Modals/DanLibraryPicker");
                Assert.That(clips.Picker.IsOpen, Is.False);
                var song = page.Find("ClipsPage/Body/Right/Editor/Surface/Body/Song").GetComponent<Button>();
                Click(song);
                yield return WaitFor(() => clips.Picker.IsOpen, BOOT_TIMEOUT_SECONDS, "opening the chart picker");
                // The library's browsing half: the search box on top beside the close button, no back button.
                var pickerCard = (RectTransform)picker.Find("Frame/Card");
                var search = (RectTransform)pickerCard.Find("Search");
                var close = (RectTransform)pickerCard.Find("Close");
                Assert.That(search.GetComponent<TMP_InputField>().IsInteractable(), Is.True);
                Vector2 OnCard(RectTransform rect) => pickerCard.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
                Assert.That(OnCard(search).x, Is.LessThan(OnCard(close).x), "the close button is right of the search box");
                Assert.That(Mathf.Abs(OnCard(search).y - OnCard(close).y), Is.LessThan(1f), "and on its line");
                var bar = pickerCard.Find("Body/TopBar");
                Assert.That(OnCard((RectTransform)bar).y, Is.LessThan(OnCard(search).y), "the browse controls sit under the search box");
                Assert.That(bar.Find("Title"), Is.Null);
                Assert.That(bar.Find("Back"), Is.Null);
                Assert.That(bar.Find("Controls/ViewMode/Grid"), Is.Not.Null);
                Assert.That(pickerCard.Find("Body/ListColumn/ListArea/Rows"), Is.Not.Null);
                Assert.That(pickerCard.Find("Body/ListColumn/ListArea/Tiles"), Is.Not.Null);
            }
            finally
            {
                if (clips != null) clips.SetPresented(false, false);
                home.ShowHomeImmediately();
                home.SeekHomePage(0);
            }

            Vector2 Center(RectTransform rect) =>
                RectTransformUtility.WorldToScreenPoint(rect.GetComponentInParent<Canvas>().worldCamera, rect.TransformPoint(rect.rect.center));

            RaycastResult Hit(Vector2 position)
            {
                var hits = new System.Collections.Generic.List<RaycastResult>();
                events.RaycastAll(new PointerEventData(events) { position = position }, hits);
                return hits.Count > 0 ? hits[0] : default;
            }

            PointerEventData Press(Vector2 position)
            {
                var hit = Hit(position);
                Assert.That(hit.gameObject, Is.Not.Null, "no UI at " + position);
                var pointer = new PointerEventData(events)
                {
                    position = position, pressPosition = position, pointerId = 1, eligibleForClick = true,
                    button = PointerEventData.InputButton.Left, pointerPressRaycast = hit, pointerCurrentRaycast = hit
                };
                pointer.rawPointerPress = hit.gameObject;
                pointer.pointerPress = ExecuteEvents.ExecuteHierarchy(hit.gameObject, pointer, ExecuteEvents.pointerDownHandler)
                    ?? ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit.gameObject);
                return pointer;
            }

            void Click(Button expected)
            {
                Vector2 position = Center((RectTransform)expected.transform);
                var pointer = Press(position);
                var target = ExecuteEvents.GetEventHandler<IPointerClickHandler>(Hit(position).gameObject);
                Assert.That(pointer.pointerPress, Is.EqualTo(expected.gameObject), "pressed at " + position);
                ExecuteEvents.Execute(pointer.pointerPress, pointer, ExecuteEvents.pointerUpHandler);
                Assert.That(pointer.eligibleForClick && pointer.pointerPress == target, Is.True, "release on the pressed control");
                ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerClickHandler);
            }
        }

        [UnityTest]
        public IEnumerator HomePreloadsOneHiddenLibraryAfterTheIntro()
        {
            yield return LoadColdHome();
            var home = HomeScreen.Current;
            home.SeekIntro(0.5f);
            yield return null;
            Assert.That(Object.FindFirstObjectByType<LibraryScreen>(), Is.Null);

            const BindingFlags PRIVATE = BindingFlags.Instance | BindingFlags.NonPublic;
            var splash = (HomeSplash)typeof(HomeScreen).GetField("_splash", PRIVATE).GetValue(home);
            var time = typeof(HomeSplash).GetField("_time", PRIVATE);
            splash.Play(null);
            for (int i = 0; i < 120; i++) splash.Tick(0.05f, jacketsReady: false);
            Assert.That((float)time.GetValue(splash), Is.EqualTo(HomeSplash.HANDOFF));
            splash.Skip();
            splash.Tick(0.05f, jacketsReady: false);
            Assert.That((float)time.GetValue(splash), Is.EqualTo(HomeSplash.HANDOFF));
            splash.Tick(0.05f, jacketsReady: true);
            Assert.That((float)time.GetValue(splash), Is.GreaterThan(HomeSplash.HANDOFF));
            Assert.That(Object.FindFirstObjectByType<LibraryScreen>(), Is.Null);

            home.ShowHomeImmediately();
            yield return WaitFor(() => Object.FindFirstObjectByType<LibraryScreen>()?.IsReady == true,
                BOOT_TIMEOUT_SECONDS, "preloading the hidden library");
            var library = Object.FindFirstObjectByType<LibraryScreen>();
            Assert.That(library.IsPresented, Is.False);
            Assert.That(library.transform.Find("LibraryChartInfo").gameObject.activeSelf, Is.False);
            Assert.That(library.transform.Find("Overlay/ModeSelection").gameObject.activeSelf, Is.False);
            home.EnterLibrary();
            yield return WaitFor(() => library.IsPresented, BOOT_TIMEOUT_SECONDS, "revealing the preloaded library");
            Assert.That(Object.FindObjectsByType<LibraryScreen>(FindObjectsSortMode.None), Has.Length.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator HomeWarmsOnlyItsSettledPageAndPrioritizesATappedCard()
        {
            yield return LoadColdHome();
            var home = HomeScreen.Current;
            home.ShowHomeImmediately();
            home.SeekHomePage(1f);
            yield return WaitFor(() => home.GetComponentInChildren<ProfileScreen>() != null,
                BOOT_TIMEOUT_SECONDS, "starting the personal page");
            var profile = home.GetComponentInChildren<ProfileScreen>();
            Assert.That(profile.IsBuilt, Is.False);
            home.SeekHomePage(-1f);
            yield return WaitFor(() => home.GetComponentInChildren<DanScreen>()?.IsBuilt == true,
                BOOT_TIMEOUT_SECONDS, "warming the practice page");
            Assert.That(profile.IsBuilt, Is.False, "the other page's build is paused");
            Assert.That(home.GetComponentInChildren<ShopScreen>(), Is.Null);
            Assert.That(home.GetComponentInChildren<ServerScreen>(), Is.Null);
            Assert.That(home.GetComponentInChildren<DanScreen>().IsPresented, Is.False);
            // Built hidden, its canvas switched off: it still has the scaled screen size to lay out to.
            var danCanvas = home.GetComponentInChildren<DanScreen>().transform.Find("DanCanvas").GetComponent<Canvas>();
            Assert.That(danCanvas.enabled, Is.False);
            Assert.That(Vector2.Distance(((RectTransform)danCanvas.transform).rect.size,
                ((RectTransform)home.transform.Find("HomeCanvas")).rect.size), Is.LessThan(0.5f));

            home.SeekHomePage(1f);
            home.EnterShop();
            Assert.That(home.GetComponentInChildren<ShopScreen>(), Is.Null, "the tap only starts the handover");
            yield return WaitFor(() => home.IsShopShown, BOOT_TIMEOUT_SECONDS, "revealing the cold shop");
            var shop = home.GetComponentInChildren<ShopScreen>();
            Assert.That(profile.IsBuilt, Is.False, "the selected shop was built first");
            home.ShowHomeImmediately();
            yield return WaitFor(() => profile.IsBuilt, BOOT_TIMEOUT_SECONDS, "resuming the same profile");
            home.EnterShop();
            yield return WaitFor(() => home.IsShopShown, BOOT_TIMEOUT_SECONDS, "reopening the warm shop");
            Assert.That(home.GetComponentInChildren<ShopScreen>(), Is.SameAs(shop));
        }

        [UnityTest]
        public IEnumerator PersonalPagePreparesAchievementRowsAndReusesThemOnEntry()
        {
            yield return LoadColdHome();
            var home = HomeScreen.Current;
            home.ShowHomeImmediately();
            yield return MeasureEntryFrames(() => home.TurnHomePage(1),
                () => home.GetComponentInChildren<AchievementScreen>()?.IsEntryPrepared == true,
                "Personal page preparation");
            var screen = home.GetComponentInChildren<AchievementScreen>();
            var series = screen.Series;
            Assert.That(screen.IsPresented, Is.False);
            Assert.That(screen.GetComponentInChildren<Camera>(true).enabled, Is.False);
            int rows = screen.GetComponentsInChildren<AchievementSwipe>(true).Length;
            Assert.That(rows, Is.GreaterThan(1), "the hidden canvas must have the real viewport size");
            yield return MeasureEntryFrames(home.EnterAchievements, () => home.IsAchievementsShown, "Prepared achievement entry");
            Assert.That(screen.Series, Is.SameAs(series), "presentation must consume the prepared snapshot");
            Assert.That(screen.GetComponentsInChildren<AchievementSwipe>(true).Length, Is.EqualTo(rows));
        }

        [UnityTest]
        public IEnumerator ImmediateAchievementTapFinishesPreparationDuringTheHandover()
        {
            yield return LoadColdHome();
            var home = HomeScreen.Current;
            home.ShowHomeImmediately();
            home.SeekHomePage(1f);
            yield return MeasureEntryFrames(home.EnterAchievements, () => home.IsAchievementsShown, "Immediate achievement entry");
            var screen = home.GetComponentInChildren<AchievementScreen>();
            Assert.That(screen.Items.Count, Is.EqualTo(AchievementGoals.All.Count));
            Assert.That(screen.View.FindRow("HIT-01"), Is.Not.Null);
        }

        private static IEnumerator MeasureEntryFrames(System.Action start, System.Func<bool> ready, string phase)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            double previous = 0d;
            double longest = 0d;
            int frames = 0;
            start();
            do
            {
                yield return null;
                double elapsed = watch.Elapsed.TotalMilliseconds;
                longest = System.Math.Max(longest, elapsed - previous);
                previous = elapsed;
                frames++;
                Assert.That(elapsed, Is.LessThan(BOOT_TIMEOUT_SECONDS * 1000d), phase);
            } while (!ready());
            // Include the first render after the presenter enables the canvas.
            yield return null;
            longest = System.Math.Max(longest, watch.Elapsed.TotalMilliseconds - previous);
            TestContext.WriteLine($"{phase}: {frames} frames to ready, {previous:F1} ms elapsed, longest frame interval {longest:F1} ms");
        }

        [UnityTest]
        public IEnumerator LibrarySceneBootsAndShowsThePage()
        {
            if (SceneLoader.GetActiveScene().path != LIBRARY_SCENE_PATH)
            {
                AsyncOperation load = SceneLoader.LoadSceneAsync(LIBRARY_SCENE_PATH, LoadSceneMode.Single);
                Assert.That(load, Is.Not.Null, "the library scene must exist at " + LIBRARY_SCENE_PATH);
                yield return load;
            }

            yield return WaitFor(() => HomeScreen.Current != null, BOOT_TIMEOUT_SECONDS, "building the home page");
            var home = HomeScreen.Current;
            var screen = Object.FindFirstObjectByType<LibraryScreen>();
            if (screen == null)
            {
                home.ShowHomeImmediately();
                Assert.That(Object.FindFirstObjectByType<LibraryScreen>(), Is.Null);
                home.EnterLibrary();
                yield return WaitFor(() => Object.FindFirstObjectByType<LibraryScreen>()?.IsPresented == true,
                    BOOT_TIMEOUT_SECONDS, "opening the library for the first time");
                screen = Object.FindFirstObjectByType<LibraryScreen>();
            }
            else if (!screen.IsPresented)
            {
                home.ShowHomeImmediately();
                home.EnterLibrary();
                yield return WaitFor(() => screen.IsPresented, BOOT_TIMEOUT_SECONDS, "presenting the preloaded library");
            }
            Assert.That(screen.IsReady, Is.True);
            var back = screen.transform.Find("TopBar/Back")?.GetComponent<Button>();
            Assert.That(back, Is.Not.Null, "the library should reserve a back button in its top bar");
            Assert.That(back.interactable, Is.True, "the back button can return to the home page");
            Assert.That(ScreenManager.ExistsInstance, Is.True, "ScreenManager should be alive after boot");
            // Without an EventSystem the page renders but nothing is clickable: uGUI pointer events
            // never fire. The only EventSystem in the project is the one this boot path instantiates.
            Assert.That(UnityEngine.EventSystems.EventSystem.current, Is.Not.Null,
                "the library boot must register an EventSystem for pointer input");
        }

        [UnityTest]
        public IEnumerator PlayingPreviewSurvivesViewSwitchAndStopsWhenTheSelectionBecomesUnplayable()
        {
            string root = Path.Combine(Path.GetTempPath(), "OpenSekai-LibraryPreview-" + System.Guid.NewGuid().ToString("N"));
            var originalPage = LibraryPageRegistry.Current;
            var originalScreen = originalPage as LibraryScreen;
            bool restoreScreen = originalScreen != null && originalScreen.gameObject.activeSelf;
            LibraryScreen screen = null;
            try
            {
                var packages = new SongPackageManager(root);
                string fixture = Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/fixtures/baseline_tap"));
                packages.ImportFolder(fixture);
                var missing = packages.CreateNewEntry();
                missing.Manifest.title = "ZZZ 缺少音乐文件";
                packages.SaveManifest(missing, missing.Manifest);

                // The fixture replaces the current page, including its camera and audio listener.
                if (restoreScreen) originalScreen.gameObject.SetActive(false);
                screen = LibraryScreen.Create(new AppContext(packages, OpenSekai.Shared.Settings.LiveSettingsStore.Shared));
                AudioSource audio = null;
                var preview = screen.transform.Find("Main/DetailColumn/Detail/Info/Preview");
                yield return WaitFor(() =>
                        (audio = screen.GetComponents<AudioSource>().FirstOrDefault(source => source.isPlaying)) != null &&
                        preview.gameObject.activeInHierarchy,
                    BOOT_TIMEOUT_SECONDS, "playing the selected song preview");
                AudioClip initialClip = audio.clip;
                var player = screen.GetComponentInChildren<LibraryPreview>(true);
                Assert.That(MenuMusic.IsHeldBy(player), Is.True, "a playing preview holds the menu music down");
                var length = screen.transform.Find("Main/DetailColumn/Detail/Info/Length").GetComponent<TMP_Text>();
                Assert.That(length.text, Is.Not.Empty);

                var gridButton = screen.transform.Find("TopBar/Controls/ViewMode/Grid").GetComponent<Button>();
                gridButton.onClick.Invoke();
                Assert.That(screen.transform.Find("Main/ListColumn/ListArea/Tiles").gameObject.activeInHierarchy, Is.True);
                Assert.That(audio.clip, Is.SameAs(initialClip), "changing the view keeps the selected preview");

                screen.transform.Find("TopBar/Search").GetComponent<TMP_InputField>().text = "ZZZ";
                yield return WaitFor(() => audio.clip == null, BOOT_TIMEOUT_SECONDS, "ending the preview fade");
                Assert.That(preview.gameObject.activeInHierarchy, Is.False);
                Assert.That(MenuMusic.IsHeldBy(player), Is.False, "an unplayable selection lets the menu music back");
                Assert.That(screen.transform.Find("Main/DetailColumn/Detail/Actions/Start").GetComponent<Button>().interactable, Is.False);
            }
            finally
            {
                if (screen != null)
                {
                    Object.DestroyImmediate(screen.gameObject);
                    if (originalPage != null) LibraryPageRegistry.Register(originalPage);
                }
                if (restoreScreen && originalScreen != null) originalScreen.gameObject.SetActive(true);
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
        }

        [UnityTest]
        public IEnumerator PreviewLoopsItsSegmentUntilTheSelectionChanges()
        {
            string root = Path.Combine(Path.GetTempPath(), "OpenSekai-LibraryLoop-" + System.Guid.NewGuid().ToString("N"));
            string song = Path.Combine(root, "source");
            var originalPage = LibraryPageRegistry.Current;
            var originalScreen = originalPage as LibraryScreen;
            bool restoreScreen = originalScreen != null && originalScreen.gameObject.activeSelf;
            LibraryScreen screen = null;
            try
            {
                Directory.CreateDirectory(song);
                // 4 s of audio: shorter than the preview length, so the segment is the whole clip.
                WriteShortLegacyPackage(song, "preview-loop-" + System.Guid.NewGuid().ToString("N"));
                var packages = new SongPackageManager(Path.Combine(root, "library"));
                packages.ImportFolder(song);
                var missing = packages.CreateNewEntry();
                missing.Manifest.title = "ZZZ 缺少音乐文件";
                packages.SaveManifest(missing, missing.Manifest);

                if (restoreScreen) originalScreen.gameObject.SetActive(false);
                screen = LibraryScreen.Create(new AppContext(packages, OpenSekai.Shared.Settings.LiveSettingsStore.Shared));
                AudioSource audio = null;
                var preview = screen.transform.Find("Main/DetailColumn/Detail/Info/Preview");
                yield return WaitFor(() =>
                        (audio = screen.GetComponents<AudioSource>().FirstOrDefault(source => source.isPlaying)) != null &&
                        preview.gameObject.activeInHierarchy,
                    BOOT_TIMEOUT_SECONDS, "playing the selected song preview");
                AudioClip clip = audio.clip;

                yield return WaitFor(() => audio.time >= 2f, 6f, "playing into the segment");
                yield return WaitFor(() => audio.clip == clip && audio.isPlaying && audio.time < 1f, 6f, "looping back to the start");
                Assert.That(preview.gameObject.activeInHierarchy, Is.True, "the preview row stays while looping");

                screen.transform.Find("TopBar/Search").GetComponent<TMP_InputField>().text = "ZZZ";
                yield return WaitFor(() => audio.clip == null, BOOT_TIMEOUT_SECONDS, "fading the looping preview out");
                Assert.That(preview.gameObject.activeInHierarchy, Is.False);
            }
            finally
            {
                if (screen != null)
                {
                    Object.DestroyImmediate(screen.gameObject);
                    if (originalPage != null) LibraryPageRegistry.Register(originalPage);
                }
                if (restoreScreen && originalScreen != null) originalScreen.gameObject.SetActive(true);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator AHiddenLibraryFinishedAtOnceLeavesTheOtherLayoutForLater()
        {
            string root = Path.Combine(Path.GetTempPath(), "OpenSekai-LibraryAtOnce-" + System.Guid.NewGuid().ToString("N"));
            var originalPage = LibraryPageRegistry.Current;
            var originalScreen = originalPage as LibraryScreen;
            bool restoreScreen = originalScreen != null && originalScreen.gameObject.activeSelf;
            LibraryScreen screen = null;
            try
            {
                var packages = new SongPackageManager(root);
                packages.ImportFolder(Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/fixtures/baseline_tap")));
                if (restoreScreen) originalScreen.gameObject.SetActive(false);
                // As back from a play: built off screen, a few steps while home showed, then the rest in one frame.
                screen = LibraryScreen.BeginBuild(new AppContext(packages, OpenSekai.Shared.Settings.LiveSettingsStore.Shared));
                for (int step = 0; step < 4 && !screen.IsBuilt; step++)
                {
                    screen.AdvanceBuild();
                    yield return null;
                }

                screen.FinishBuild();
                Assert.That(screen.IsBuilt, Is.True);
                VirtualListView[] lists = screen.GetComponentsInChildren<VirtualListView>(true);
                VirtualListView shown = lists.Single(list => list.gameObject.activeSelf);
                VirtualListView other = lists.Single(list => !list.gameObject.activeSelf);
                Assert.That(shown.ActiveCellCount, Is.GreaterThan(0), "the screen on show is bound");
                Assert.That(other.ActiveCellCount + other.PooledCellCount, Is.Zero, "the other layout's cells are not made in that frame");
            }
            finally
            {
                if (screen != null)
                {
                    Object.DestroyImmediate(screen.gameObject);
                    if (originalPage != null) LibraryPageRegistry.Register(originalPage);
                }

                if (restoreScreen && originalScreen != null) originalScreen.gameObject.SetActive(true);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator DeathModeStopsOnFirstBrokenComboWithLifeRemaining()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            string directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenSekai-Death-" + System.Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                WriteShortLegacyPackage(directory, "death-smoke");
                var request = new PlayRequest(directory, false, Sekai.SceneManager.Scene.Library) { Death = true };
                var start = PlayService.Instance.StartAsync(request, CancellationToken.None).AsTask();
                yield return WaitFor(() => start.IsCompleted, BOOT_TIMEOUT_SECONDS, "starting death mode");
                Assert.That(start.Result.Started, Is.True, start.Result.Message);
                yield return WaitFor(() => Object.FindFirstObjectByType<ResultPage>()?.Current != null, 25f, "settling the first miss");
                var result = Object.FindFirstObjectByType<ResultPage>().Current;
                Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Failed));
                Assert.That(result.Miss, Is.EqualTo(1));
                Assert.That(result.Life, Is.GreaterThan(0));
            }
            finally { Directory.Delete(directory, recursive: true); }
        }

        [UnityTest]
        public IEnumerator MistakePracticeReturnsToTheOriginalResultWithAComparison()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            string id = "mistake-practice-" + System.Guid.NewGuid().ToString("N");
            string directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), id)).FullName;
            try
            {
                WriteShortNextRushMistakePackage(directory, id);
                var request = new PlayRequest(directory, false, Sekai.SceneManager.Scene.Library);
                var start = PlayService.Instance.StartAsync(request, CancellationToken.None).AsTask();
                yield return WaitFor(() => start.IsCompleted, BOOT_TIMEOUT_SECONDS, "starting a manual run");
                Assert.That(start.Result.Started, Is.True, start.Result.Message);
                yield return WaitFor(() => Object.FindFirstObjectByType<ResultPage>()?.Current is { HasScore: true } result
                    && result.PackageDirectory == directory,
                    25f, "returning to the result after both taps time out");

                var page = Object.FindFirstObjectByType<ResultPage>();
                PlayResult original = page.Current;
                Assert.That(original.Kind, Is.EqualTo(PlayResultKind.Completed));
                Assert.That(original.Miss, Is.EqualTo(2));
                Assert.That(original.Mistakes?.Sections.Single().Stats.Misses, Is.EqualTo(2));
                int mistakesPage = page.HasTimingPage ? 2 : 1;
                page.ShowPage(mistakesPage, false);
                page.GetComponentsInChildren<Button>().Single(button => button.name == "Practice").onClick.Invoke();
                yield return WaitFor(() => Object.FindFirstObjectByType<ClipPassOverlay>() != null,
                    BOOT_TIMEOUT_SECONDS, "starting practice from the heatmap");
                yield return WaitFor(() => Object.FindFirstObjectByType<ResultPage>()?.Current?.LastMistakePractice != null,
                    50f, "returning to the original result after three passes");

                page = Object.FindFirstObjectByType<ResultPage>();
                Assert.That(page.Current, Is.SameAs(original));
                Assert.That(page.Page, Is.EqualTo(mistakesPage));
                Assert.That(page.Current.LastMistakePractice.Practice?.Misses, Is.EqualTo(2));
                Assert.That(page.GetComponentsInChildren<TextMeshProUGUI>()
                    .Single(label => label.name == "Comparison").text, Does.Contain("MISS 2 → 2"));
            }
            finally { Directory.Delete(directory, recursive: true); }
        }

        [UnityTest]
        public IEnumerator AtlasModesOpenFromTheLibraryAndGhostCanChallengeARecordedRun()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            var library = Object.FindFirstObjectByType<LibraryScreen>();
            library.GetComponentsInChildren<Button>(true).Single(button => button.name == "OpenAtlasModes").onClick.Invoke();
            var modes = library.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "AtlasModes");
            Assert.That(modes.gameObject.activeInHierarchy, Is.True);
            Assert.That(library.TryHandleBack(), Is.True);

            string id = "ghost-play-" + System.Guid.NewGuid().ToString("N");
            string directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), id)).FullName;
            string previous = GhostReplayStore.DirectoryOverride;
            GhostReplayStore.DirectoryOverride = Path.Combine(directory, "ghosts");
            try
            {
                WriteShortNextRushMistakePackage(directory, id);
                var start = PlayService.Instance.StartAsync(new PlayRequest(directory, false, Sekai.SceneManager.Scene.Library),
                    CancellationToken.None).AsTask();
                yield return WaitFor(() => start.IsCompleted, BOOT_TIMEOUT_SECONDS, "starting a ghost recording");
                Assert.That(start.Result.Started, Is.True, start.Result.Message);
                yield return WaitFor(() => Object.FindFirstObjectByType<ResultPage>()?.Current is { GhostReplay: not null } recordedRun
                    && recordedRun.PackageDirectory == directory,
                    25f, "recording a normal manual run");
                var replay = Object.FindFirstObjectByType<ResultPage>().Current.GhostReplay;
                string saved = Path.Combine(GhostReplayStore.DirectoryOverride, replay.ChartKey + ".txt");
                yield return WaitFor(() => File.Exists(saved), BOOT_TIMEOUT_SECONDS, "saving the personal best ghost");
                var read = GhostReplayStore.ReadBest(replay.ChartKey);
                yield return WaitFor(() => read.IsCompleted, BOOT_TIMEOUT_SECONDS, "reading the saved ghost");
                Assert.That(read.Result?.Scores, Is.EqualTo(replay.Scores));

                // Import the same portable representation that the library pastes for friend challenges.
                var opponent = GhostReplayStore.Import(GhostReplayStore.Export(read.Result));
                var challenge = new PlayRequest(directory, false, Sekai.SceneManager.Scene.Library) { Ghost = opponent };
                start = PlayService.Instance.StartAsync(challenge, CancellationToken.None).AsTask();
                yield return WaitFor(() => start.IsCompleted, BOOT_TIMEOUT_SECONDS, "starting a ghost challenge");
                Assert.That(start.Result.Started, Is.True, start.Result.Message);
                yield return WaitFor(() => Object.FindFirstObjectByType<GhostHud>() != null, BOOT_TIMEOUT_SECONDS, "displaying the ghost HUD");
                var ghostScore = (RectTransform)Object.FindFirstObjectByType<GhostHud>().transform.Find("GhostScore");
                Assert.That(ghostScore.anchorMin.x, Is.EqualTo(0.5f));
                Assert.That(ghostScore.anchorMax.x, Is.EqualTo(0.5f));
                Assert.That(ghostScore.anchorMin.y, Is.GreaterThan(0.5f));
                var delta = ghostScore.GetComponentInChildren<TextMeshProUGUI>();
                yield return WaitFor(() => delta.text == "0", 2f, "showing a tied score on the chart");
                yield return WaitFor(() => Object.FindFirstObjectByType<ResultPage>()?.Current?.GhostOpponent != null,
                    25f, "displaying the ghost differential");
                var result = Object.FindFirstObjectByType<ResultPage>().Current;
                Assert.That(result.GhostReplay.Compare(opponent).FinalDelta, Is.Zero);
            }
            finally
            {
                GhostReplayStore.DirectoryOverride = previous;
                Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator AtlasGhostListPagesOnlyPlayableSavedReplays()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "atlas-ghost-list-" + System.Guid.NewGuid().ToString("N"))).FullName;
            string previous = GhostReplayStore.DirectoryOverride;
            string clipboard = GUIUtility.systemCopyBuffer;
            var host = new GameObject("AtlasGhostListTest", typeof(RectTransform));
            try
            {
                string packages = Directory.CreateDirectory(Path.Combine(root, "packages")).FullName;
                for (int index = 0; index < 9; index++)
                {
                    string id = "ghost-list-" + index;
                    string directory = Directory.CreateDirectory(Path.Combine(packages, id)).FullName;
                    WriteShortLegacyPackage(directory, id, tickOffset: index);
                }
                var items = new SongPackageManager(packages).LoadItems().OrderBy(item => item.Entry.Manifest.id).ToArray();
                Assert.That(items.Length, Is.EqualTo(9));
                string ghosts = Directory.CreateDirectory(Path.Combine(root, "ghosts")).FullName;
                GhostReplayStore.DirectoryOverride = ghosts;
                using var panel = new AtlasModesPanel(host.transform, null, null, null);
                panel.Open(items, false);
                var modes = host.transform.Find("AtlasModes");
                modes.GetComponentsInChildren<Button>().Single(button => button.name == "Tab1").onClick.Invoke();
                var info = modes.GetComponentsInChildren<TextMeshProUGUI>().Single(label => label.name == "Info");
                bool CanGoNext() => modes.GetComponentsInChildren<Button>().Any(button => button.name == "Next");
                yield return WaitFor(() => info.text.StartsWith("还没有可用幽灵"), BOOT_TIMEOUT_SECONDS, "showing an empty ghost list");
                Assert.That(AtlasButtons(modes, "复制最佳"), Is.Empty);
                Assert.That(AtlasButtons(modes, "粘贴好友幽灵").Count(), Is.EqualTo(1));
                Assert.That(CanGoNext(), Is.False);
                panel.Close();

                const int RULES = PlaySessionContext.RULES_VERSION;
                void WriteReplay(int fileIndex, int replayIndex, int version)
                {
                    var replay = new GhostReplay(items[replayIndex].ScoreKey, version, new[] { 0, 200 }, new[] { 0, 1 });
                    File.WriteAllText(Path.Combine(ghosts, items[fileIndex].ScoreKey + ".txt"), GhostReplayStore.Export(replay));
                }
                for (int index = 0; index < 5; index++) WriteReplay(index, index, RULES);
                WriteReplay(5, 5, RULES + 1);
                WriteReplay(6, 0, RULES);
                File.WriteAllText(Path.Combine(ghosts, items[7].ScoreKey + ".txt"), "invalid replay");
                panel.Open(items, false);
                yield return WaitFor(CanGoNext, BOOT_TIMEOUT_SECONDS, "loading only the compatible replays");
                Assert.That(AtlasButtons(modes, "复制最佳").Count(), Is.EqualTo(4));
                modes.GetComponentsInChildren<Button>().Single(button => button.name == "Next").onClick.Invoke();
                AtlasButtons(modes, "复制最佳").Single().onClick.Invoke();
                Assert.That(GhostReplayStore.Import(GUIUtility.systemCopyBuffer).ChartKey, Is.EqualTo(items[4].ScoreKey));
                Assert.That(CanGoNext(), Is.False);
                modes.GetComponentInChildren<TMP_InputField>().text = "no matching chart title";
                Assert.That(AtlasButtons(modes, "挑战自己"), Is.Empty);
                Assert.That(info.text, Is.EqualTo("没有符合搜索条件的幽灵。"));
            }
            finally
            {
                GUIUtility.systemCopyBuffer = clipboard;
                GhostReplayStore.DirectoryOverride = previous;
                Object.Destroy(host);
                Directory.Delete(root, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator AtlasExpeditionCarriesLifeThroughThreeBranchesAndRestoresTheRoutePage()
        {
            string id = "expedition-" + System.Guid.NewGuid().ToString("N");
            var packages = SongPackageManager.Shared;
            string[] directories = Enumerable.Range(0, 5).Select(index => Path.Combine(packages.RootDirectory, id + "-" + index)).ToArray();
            string clipboard = GUIUtility.systemCopyBuffer;
            try
            {
                for (int index = 0; index < directories.Length; index++)
                {
                    Directory.CreateDirectory(directories[index]);
                    WriteShortLegacyPackage(directories[index], id + "-" + index, index);
                }
                var items = packages.RescanItems().Where(item => directories.Contains(item.Entry.RootDirectory)).ToArray();
                var route = ExpeditionRoute.Generate(items, new System.DateTime(2026, 12, 5));
                Assert.That(route.Week, Is.EqualTo("2026-11-30"));
                Assert.That(ExpeditionRoute.Generate(items.Reverse(), new System.DateTime(2026, 12, 6)).Share(), Is.EqualTo(route.Share()));

                yield return LibrarySceneBootsAndShowsThePage();
                var library = Object.FindFirstObjectByType<LibraryScreen>();
                library.Refresh();
                library.GetComponentsInChildren<Button>(true).Single(button => button.name == "OpenAtlasModes").onClick.Invoke();
                var modes = ActiveAtlasModes();
                GUIUtility.systemCopyBuffer = route.Share();
                AtlasButtons(modes, "粘贴路线").Single().onClick.Invoke();
                var run = ExpeditionRun.Current;
                var expectedLife = new[] { 932, 1000, 932 };
                for (int stage = 0; stage < ExpeditionRoute.STAGES; stage++)
                {
                    int nextStage = stage + 1;
                    AtlasButtons(modes, "开打").ElementAt(stage == 1 ? 1 : 0).onClick.Invoke();
                    yield return WaitFor(() => Object.FindFirstObjectByType<SoloLiveController>() != null,
                        BOOT_TIMEOUT_SECONDS, "starting an expedition stage");
                    yield return WaitFor(() => run.Stage == nextStage && ActiveAtlasModes() != null,
                        30f, "returning to the expedition route after a completed stage");
                    Assert.That(run.Life, Is.EqualTo(expectedLife[stage]));
                    modes = ActiveAtlasModes();
                }
                Assert.That(run.Cleared, Is.True);
                AtlasButtons(modes, "复制战报").Single().onClick.Invoke();
                Assert.That(ExpeditionRoute.Parse(GUIUtility.systemCopyBuffer).Share(), Is.EqualTo(route.Share()));
            }
            finally
            {
                GUIUtility.systemCopyBuffer = clipboard;
                foreach (string directory in directories)
                    if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                packages.RescanItems();
            }
        }

        [UnityTest]
        public IEnumerator AtlasPatternsFilterCompiledChartsAndPreviewTheSelectedPhrase()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            string id = "atlas-patterns-" + System.Guid.NewGuid().ToString("N");
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), id)).FullName;
            var host = new GameObject("AtlasPatternTest", typeof(RectTransform));
            try
            {
                string directory = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
                WriteShortLegacyPackage(directory, id, chord: true);
                var items = new SongPackageManager(root).LoadItems();
                (SongPackageItem Item, double Start, double End)? preview = null;
                using var panel = new AtlasModesPanel(host.transform, (item, start, end) => preview = (item, start, end), null, null);
                panel.Open(items, false);
                host.GetComponentsInChildren<Button>().Single(button => button.name == "Tab2").onClick.Invoke();
                var modes = host.GetComponentInChildren<RectTransform>().Find("AtlasModes");
                AtlasButtons(modes, "三键以上同押").Single().onClick.Invoke();
                yield return WaitFor(() => AtlasButtons(modes, "试听").Any(), BOOT_TIMEOUT_SECONDS,
                    "showing a chart with a three-key chord");
                AtlasButtons(modes, "试听").Single().onClick.Invoke();
                Assert.That(preview?.Item, Is.SameAs(items.Single()));
                Assert.That(preview.Value.End - preview.Value.Start, Is.EqualTo(8d).Within(0.001));
                AtlasButtons(modes, "长条接划").Single().onClick.Invoke();
                Assert.That(AtlasButtons(modes, "试听"), Is.Empty);
            }
            finally
            {
                Object.Destroy(host);
                Directory.Delete(root, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator AtlasFootprintsDrawHalfAYearAndOfferAnUnplayedChart()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            string id = "atlas-footprints-" + System.Guid.NewGuid().ToString("N");
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), id)).FullName;
            var host = new GameObject("AtlasFootprintTest", typeof(RectTransform));
            string clipboard = GUIUtility.systemCopyBuffer;
            try
            {
                WriteShortLegacyPackage(Directory.CreateDirectory(Path.Combine(root, id)).FullName, id);
                var items = new SongPackageManager(root).LoadItems();
                using var panel = new AtlasModesPanel(host.transform, (_, _, _) => { }, null, null);
                panel.Open(items, false);
                host.GetComponentsInChildren<Button>().Single(button => button.name == "Tab3").onClick.Invoke();
                var modes = host.GetComponentInChildren<RectTransform>().Find("AtlasModes");
                var footprints = modes.GetComponentsInChildren<RectTransform>().Single(rect => rect.name == "Footprints");
                Assert.That(footprints.GetComponentsInChildren<Image>().Count(cell => cell.name.StartsWith("Day")),
                    Is.EqualTo(PlayCalendar.DAYS));
                Assert.That(footprints.GetComponentsInChildren<TextMeshProUGUI>().Single(label => label.name == "Day").text,
                    Does.StartWith("今天"));
                Assert.That(modes.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text.StartsWith("每日一谱 · ")), Is.True);
                Assert.That(AtlasButtons(modes, "打今日谱").Single().interactable, Is.True);
                Assert.That(footprints.GetComponentsInChildren<Image>(true).Single(cell => cell.name == "DailyChartComplete").gameObject.activeSelf,
                    Is.False);
                Assert.That(modes.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text.EndsWith("还没打过")), Is.True);
                Assert.That(AtlasButtons(modes, "开打").Count(), Is.EqualTo(1));
                AtlasButtons(modes, "复制足迹").Single().onClick.Invoke();
                Assert.That(GUIUtility.systemCopyBuffer, Does.StartWith("Open Sekai Atlas 打歌足迹"));

                host.GetComponentsInChildren<Button>().Single(button => button.name == "Tab0").onClick.Invoke();
                Assert.That(footprints.gameObject.activeSelf, Is.False);
                Assert.That(AtlasButtons(modes, "打今日谱"), Is.Empty);
                yield return null;
            }
            finally
            {
                GUIUtility.systemCopyBuffer = clipboard;
                Object.Destroy(host);
                Directory.Delete(root, recursive: true);
            }
        }

        private static RectTransform ActiveAtlasModes() => Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None)
            .FirstOrDefault(rect => rect.name == "AtlasModes");

        private static System.Collections.Generic.IEnumerable<Button> AtlasButtons(Transform modes, string label) =>
            modes.GetComponentsInChildren<Button>().Where(button => button.GetComponentInChildren<TextMeshProUGUI>()?.text == label);

        [UnityTest]
        public IEnumerator FullSongPracticeShowsAnUnsavedResultAfterPausingAndSeeking()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            IPracticeControls controls = null;
            var plan = new PracticePlan(0d, null, PracticeForm.ReadSequence("全曲", "1x"), (parent, player) =>
            {
                controls = player;
                PracticeLiveControls.CreateForSong(parent, player);
            }, speedFollows: false, judgmentFollows: false, recordResult: true);
            var request = new PlayRequest(Path.GetFullPath("Tools/fixtures/baseline_tap"), false, Sekai.SceneManager.Scene.Library)
            { Practice = plan, ConstantScroll = true };
            var start = PlayService.Instance.StartAsync(request, CancellationToken.None).AsTask();
            yield return WaitFor(() => start.IsCompleted, BOOT_TIMEOUT_SECONDS, "starting full song practice");
            Assert.That(start.Result.Started, Is.True, start.Result.Message);
            yield return WaitFor(() => controls != null, BOOT_TIMEOUT_SECONDS, "creating practice controls");
            var live = Object.FindFirstObjectByType<SoloLiveController>();
            var menu = live.GetComponentInChildren<PracticeLiveControls>().transform.Find("PauseMenu");
            Assert.That(menu.gameObject.activeSelf, Is.False);
            live.Pause();
            yield return WaitFor(() => menu.gameObject.activeSelf, 5f, "opening the practice pause menu");
            controls.SetRate(2d);
            Assert.That(LiveConfig.PracticeWindowScale, Is.EqualTo(2f));
            var badge = live.GetComponentInChildren<LiveRateBadge>();
            badge.Refresh();
            Assert.That(badge.Text, Is.EqualTo("2x"));
            Assert.That(badge.Color, Is.EqualTo(RateCopy.WindowsKept), "the windows do not follow this practice's rate");
            Assert.That(((FreeLiveBootData)live.BootData).CustomMusicScoreRanked, Is.False);
            Assert.That(live.BootData.MusicData.PlayStartEffectEnabled, Is.True, "practice opens with the song info page");
            controls.Seek(controls.MaximumSeconds - 0.25d);
            controls.TogglePause();
            yield return WaitFor(() => !menu.gameObject.activeSelf, 5f, "clearing the lane on resume");
            float resumed = Time.realtimeSinceStartup;
            yield return WaitFor(() => Object.FindFirstObjectByType<ResultPage>()?.Current != null, BOOT_TIMEOUT_SECONDS, "settling full song practice");
            Assert.That(Time.realtimeSinceStartup - resumed, Is.GreaterThan(4f), "the result effect is held before the fade");
            var result = Object.FindFirstObjectByType<ResultPage>().Current;
            Assert.That(result.IsPractice, Is.True);
            Assert.That(result.Settlement, Is.Not.Null);
            Assert.That(result.Settlement.Eligibility, Is.EqualTo(RankingEligibility.Practice));
            Assert.That(result.Settlement.SaveState, Is.EqualTo(HistorySaveState.NotRecorded), "a practice never reaches the play history");
            Assert.That((result.RateLow, result.RateHigh, result.JudgmentFollowsRate), Is.EqualTo((1d, 2d, false)));
            Assert.That(LiveConfig.PracticeWindowScale, Is.EqualTo(1f));
        }

        [UnityTest]
        public IEnumerator PracticeCanScrubChangeSpeedRestReplayAndExitWithoutResults()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            string directory = Path.GetFullPath("Tools/fixtures/baseline_tap");
            IPracticeControls controls = null;
            var template = new PracticeTemplate("smoke", new[]
            {
                PracticeStep.Play(0.5f), PracticeStep.Rest(0.75), PracticeStep.Play(0.7f)
            });
            var request = new PlayRequest(directory, false, Sekai.SceneManager.Scene.Library)
            {
                Practice = new PracticePlan(1, 2, template, (_, player) => controls = player)
            };
            var start = PlayService.Instance.StartAsync(request, CancellationToken.None).AsTask();
            yield return WaitFor(() => start.IsCompleted, BOOT_TIMEOUT_SECONDS, "preparing practice from the library");
            Assert.That(start.Result.Started, Is.True, start.Result.Message);
            yield return WaitFor(() => controls != null, BOOT_TIMEOUT_SECONDS, "opening practice controls in Core");
            Assert.That(controls.Rate, Is.EqualTo(0.5));
            controls.TogglePause();
            controls.Seek(1.3);
            double paused = controls.PositionSeconds;
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(controls.PositionSeconds, Is.EqualTo(paused).Within(0.002));
            Assert.That(paused, Is.EqualTo(1.3).Within(0.002));
            controls.TogglePause();
            controls.SetRate(2);
            yield return WaitFor(() => controls.Resting, 6, "finishing the first take");
            yield return WaitFor(() => !controls.Resting, 6, "finishing the unscaled rest");
            Assert.That(controls.Rate, Is.EqualTo(0.7).Within(0.001));
            yield return WaitFor(() => controls.Completed, 6, "finishing the second take");
            controls.Restart();
            Assert.That(controls.Rate, Is.EqualTo(0.5));
            controls.Quit();
            yield return WaitFor(() => SceneLoader.GetActiveScene().name == "Library", BOOT_TIMEOUT_SECONDS, "returning from practice");
            Assert.That(PlayResultHandoff.Pending, Is.Null);
            Assert.That(Object.FindFirstObjectByType<ResultPage>(), Is.Null);
        }

        [UnityTest]
        public IEnumerator PresetAudioMatchesNewLive()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            string original = System.Environment.GetEnvironmentVariable("OPENSEKAI_COLLECTION_TEST_ZIP");
            string zip = original ?? Path.GetFullPath("Tools/fixtures/material-audio-preset.zip");
            string root = Path.Combine(Path.GetTempPath(), "preset-preview-" + System.Guid.NewGuid().ToString("N"));
            var store = new MaterialPackStore(root);
            var packs = PackScreen.Create(store);
            try
            {
                packs.SetPresented(true, false);
                yield return packs.RunImport(zip).ToCoroutine();
                var pack = store.List().Installed.Single();
                if (original != null) Assert.That(pack.Groups.Count, Is.EqualTo(13));
                yield return null;
                var detail = packs.Top.Root;
                void SelectMain(string id) => detail.GetComponentsInChildren<Button>().Single(b =>
                    b.name == "Use" && b.transform.parent.name == "Group-" + id).onClick.Invoke();
                SelectMain("sounds-1");
                var firstSet = store.Describe("audio", store.ResolvePreset(pack.PackId, pack.Digest).Audio);
                Assert.That(firstSet.Single(b => b.Slot == "audio.tap").Reason, Is.EqualTo("override"));
                Assert.That(firstSet.Single(b => b.Slot == "audio.tap").Source, Is.Null);
                Assert.That(firstSet.Single(b => b.Slot == "audio.perfect").Source, Is.EqualTo(pack.GroupReference("sounds-1")));
                Assert.That(firstSet.Single(b => b.Slot == "audio.countdown").Source, Is.EqualTo(pack.GroupReference("sounds-common")));
                yield return null; // Rebuilding the group list destroys the old rows at the end of the frame.
                SelectMain("sounds-2");
                yield return null;
                Assert.That(detail.GetComponentsInChildren<Button>(true).Any(b => b.name == "Review"), Is.False,
                    "the detail page has no preset review page any more");

                // The shipped WAV may have no Unity object name. Identify the built-in clip by
                // playing its cue directly, independently of the preset and its display labels.
                var sound = SoundManager.Instance;
                yield return WaitFor(() => sound.ExistsCueName(MaterialPackAudio.Cue("audio.tap")),
                    BOOT_TIMEOUT_SECONDS, "loading the shipped hit sounds");
                var occupied = Resources.FindObjectsOfTypeAll<AudioSource>().Where(a => a.clip != null).ToHashSet();
                uint probe = sound.PlaySE(MaterialPackAudio.Cue("audio.tap"));
                Assert.That(probe, Is.Not.Zero);
                var builtin = Resources.FindObjectsOfTypeAll<AudioSource>().Single(a => !occupied.Contains(a) && a.clip != null).clip;
                sound.StopSE(probe);
                var expected = new System.Collections.Generic.Dictionary<string, string>();
                foreach (var (slot, group) in new[] { ("audio.tap", (string)null), ("audio.perfect", "sounds-2"), ("audio.countdown", "sounds-common") })
                    expected.Add(slot, group == null ? null : pack.Groups.Single(g => g.Id == group).Slots[slot].File);

                detail.GetComponentsInChildren<Button>().Single(b => b.name == "UseBundle").onClick.Invoke();
                Assert.That(store.List().Preset.IsFrom(pack.PackId, pack.Digest), Is.True);
                yield return null;
                var inUse = detail.GetComponentsInChildren<Button>().Single(b => b.name == "UseBundle");
                Assert.That((inUse.interactable, inUse.GetComponentInChildren<TMP_Text>().text), Is.EqualTo((false, "正在使用")),
                    "the preset in use stays on its button, greyed");

                // The built-in bundle's page has the same button, and handing the preset back works both ways.
                packs.OpenPack(null);
                yield return null;
                var builtinPage = packs.Top.Root;
                Button UseOn(Transform page) => page.GetComponentsInChildren<Button>().Single(b => b.name == "UseBundle");
                Assert.That((UseOn(builtinPage).interactable, UseOn(builtinPage).GetComponentInChildren<TMP_Text>().text),
                    Is.EqualTo((true, "使用整合包")));
                UseOn(builtinPage).onClick.Invoke();
                yield return null;
                Assert.That(store.List().Preset.IsBuiltin, Is.True);
                Assert.That((UseOn(builtinPage).interactable, UseOn(builtinPage).GetComponentInChildren<TMP_Text>().text),
                    Is.EqualTo((false, "正在使用")));
                packs.Pop();
                yield return null;
                Assert.That(packs.Top.Root, Is.EqualTo(detail));
                UseOn(detail).onClick.Invoke();
                Assert.That(store.List().Preset.IsFrom(pack.PackId, pack.Digest), Is.True);
                packs.SetPresented(false, false);

                var packages = SongPackageManager.Shared;
                var service = new PlayService(packages, OpenSekai.Shared.Settings.LiveSettingsStore.Shared,
                    new LegacyPlayBootPublisher(), new LegacyPlaySurface(), new LegacyPackageAudioRegistrar(packages),
                    new LegacyLiveDeckSelection(), new CustomScorePlayHistoryRecorder(), () => store);
                string song = Directory.CreateDirectory(Path.Combine(root, "song")).FullName;
                WriteShortLegacyPackage(song, "preset-preview");
                var request = new PlayRequest(song, true, Sekai.SceneManager.Scene.Library);
                var start = service.StartAsync(request, CancellationToken.None).AsTask();
                yield return WaitFor(() => start.IsCompleted, 60f, "preparing the live with the preset");
                Assert.That(start.Result.Started, Is.True, start.Result.Message);
                Assert.That(start.Result.MaterialPackDiagnostics, Is.Empty);
                yield return WaitFor(() => SceneLoader.GetActiveScene().name == "Core" && Object.FindFirstObjectByType<SoloLiveController>() != null,
                    BOOT_TIMEOUT_SECONDS, "opening the live with the preset");
                foreach (var slot in expected)
                {
                    uint playback = sound.PlayIngameSE(MaterialPackAudio.Cue(slot.Key));
                    Assert.That(playback, Is.Not.Zero, slot.Key);
                    bool matches = CriWare.CriAtomAudioRuntime.NoteBus != null && CriWare.CriAtomAudioRuntime.NoteBus.TryGetClip(playback, out var mixedClip)
                        ? (slot.Value == null ? mixedClip == builtin : mixedClip.name == slot.Value)
                        : Resources.FindObjectsOfTypeAll<AudioSource>().Any(a => slot.Value == null ? a.clip == builtin : a.clip != null && a.clip.name == slot.Value);
                    Assert.That(matches,
                        Is.True, slot.Key);
                    SoundManager.Instance.StopSE(playback);
                }
                yield return WaitFor(() => SceneLoader.GetActiveScene().name == "Library" && !store.IsInSession,
                    25f, "finishing the live");
            }
            finally
            {
                if (packs != null) Object.Destroy(packs.gameObject);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [UnityTest]
        [Explicit("Long-chart autoplay regression for the judgment cursor and settlement.")]
        public IEnumerator BaselineTapAutoplaysAndReturnsToTheLibrary()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            var originalLibrary = Object.FindFirstObjectByType<LibraryScreen>();
            string fixture = Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/fixtures/baseline_tap"));
            string songCue = OpenSekai.Shared.Packages.SongPackageStorage.LoadEntry(fixture).AudioCueName;
            StartThroughLibraryRetry(fixture);

            yield return WaitFor(
                () => SceneLoader.GetActiveScene().name == "Core" && Object.FindFirstObjectByType<SoloLiveController>() != null,
                BOOT_TIMEOUT_SECONDS, "loading Core and creating the live controller");
            Assert.That(SoundManager.Instance.IsLoadedSoundBundle(songCue), Is.True);

            yield return WaitFor(() => Object.FindFirstObjectByType<LongTapEffectView>() != null,
                BOOT_TIMEOUT_SECONDS, "creating the hold effect view");
            var holdEffects = Object.FindFirstObjectByType<LongTapEffectView>().GetComponentsInChildren<ParticleSystemController>(true);
            yield return WaitFor(() => holdEffects.Any(effect => effect != null && effect.IsPlaying),
                90f, "showing a hold body effect during chart autoplay");

            var heads = Object.FindFirstObjectByType<TapEffectView>().GetComponentsInChildren<ParticleSystemController>(true)
                .Where(effect => effect.name == LivePrefabDefine.FX_LONG_GEN + "(Clone)"
                    || effect.name == LivePrefabDefine.FX_CRITICAL_LONG_GEN + "(Clone)").ToArray();
            ParticleSystemController head = null;
            yield return WaitFor(() => (head = heads.FirstOrDefault(effect => effect.IsPlaying)) != null,
                30f, "showing a long head hit during autoplay");
            // The batch runner can leave the game view culled. The paused burst still needs to age.
            foreach (ParticleSystem particles in head.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = particles.main;
                main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            }
            var controller = Object.FindFirstObjectByType<SoloLiveController>();
            controller.Pause();
            controller.Resume();
            yield return WaitFor(() => controller.JustPlayingState, 10f, "resuming after the countdown");
            Assert.That(head.GetComponentsInChildren<ParticleSystem>(true).Any(p => p.isPaused), Is.False,
                "resuming the chart must also resume the particle systems of the long head");
            // Without rendering (batch mode, as `unity test` runs) no renderer is visible, and the layers culled
            // with PauseAndCatchup never advance, so the hit cannot finish there. The editor and the device draw it.
            if (!Application.isBatchMode)
            {
                yield return WaitFor(() => !head.IsPlaying, 5f, "finishing the resumed long head hit");
            }

            yield return WaitFor(
                () => SceneLoader.GetActiveScene().name == "Library" && Object.FindFirstObjectByType<ResultPage>() != null,
                90f, "returning to Library and showing the result");
            var returnedLibrary = Object.FindFirstObjectByType<LibraryScreen>();
            Assert.That(returnedLibrary, Is.Not.Null);
            Assert.That(originalLibrary == null, Is.True, "the original Library scene should have unloaded");
            Assert.That(SoundManager.Instance.IsLoadedSoundBundle(songCue), Is.False,
                "returning to Library releases the completed song from the process-wide audio catalog");

            var panel = Object.FindFirstObjectByType<ResultPage>();
            var result = panel.Current;
            Assert.That(result, Is.Not.Null);
            Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Completed));
            Assert.That(result.IsAuto, Is.True);
            Assert.That(result.Score, Is.EqualTo(1_000_000),
                $"Rank={result.Rank}, auto={result.AutoCount}/{result.TotalCombo}, misses={result.Miss}");
            Assert.That(result.Rank, Is.EqualTo(ScoreRank.S));
        }

        [UnityTest]
        public IEnumerator LibraryUiRendererCapturesTheBlurLayer()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("The blur pass needs a graphics device.");
            yield return LibrarySceneBootsAndShowsThePage();

            var source = GameObject.Find("UICamera").GetComponent<Camera>();
            var camera = Object.Instantiate(source);
            var output = new RenderTexture(128, 128, 24);
            var marker = new GameObject("Blur layer sample", typeof(SpriteRenderer));
            var sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), Vector2.one * 0.5f, 1);
            var pixels = new Texture2D(1, 1);
            var blur = Sekai.Rendering.SekaiUIEffectSettings.Blur;
            bool previous = blur.IsActive;
            var active = RenderTexture.active;
            try
            {
                camera.transform.SetPositionAndRotation(new Vector3(10000, 0, -5), Quaternion.identity);
                camera.orthographic = true;
                camera.orthographicSize = 1;
                camera.cullingMask = 1 << 6;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.targetTexture = output;
                camera.enabled = true;
                new ScreenCameraStack().SetBaseCamera(camera);
                marker.layer = 6;
                marker.transform.position = new Vector3(10000, 0, 0);
                var renderer = marker.GetComponent<SpriteRenderer>();
                renderer.sprite = sprite;
                renderer.color = Color.magenta;
                blur.IsActive = true;
                camera.Render();
                var captured = Sekai.Rendering.SekaiUIBuffer.CaptureColorTexHandle?.rt;
                Assert.That(captured, Is.Not.Null);
                RenderTexture.active = captured;
                pixels.ReadPixels(new Rect(captured.width / 2, captured.height / 2, 1, 1), 0, 0);
                var inputCenter = pixels.GetPixel(0, 0);
                Assert.That(inputCenter.r, Is.GreaterThan(0.7f));
                Assert.That(inputCenter.g, Is.LessThan(0.2f));
                Assert.That(inputCenter.b, Is.GreaterThan(0.7f));
                var texture = Sekai.Rendering.SekaiUIBuffer.UIBlurTexHandle?.rt;
                Assert.That(texture, Is.Not.Null);
                RenderTexture.active = texture;
                pixels.ReadPixels(new Rect(texture.width / 2, texture.height / 2, 1, 1), 0, 0);
                var blurredCenter = pixels.GetPixel(0, 0);
                Assert.That(blurredCenter.r, Is.GreaterThan(0.7f));
                Assert.That(blurredCenter.g, Is.LessThan(0.2f));
                Assert.That(blurredCenter.b, Is.GreaterThan(0.7f));
                pixels.ReadPixels(new Rect(texture.width * 3 / 4, texture.height / 2, 1, 1), 0, 0);
                Assert.That(pixels.GetPixel(0, 0).r, Is.InRange(0.02f, 0.98f));
                pixels.ReadPixels(new Rect(1, 1, 1, 1), 0, 0);
                Assert.That(pixels.GetPixel(0, 0).r, Is.LessThan(0.2f));
                RenderTexture.active = output;
                pixels.ReadPixels(new Rect(output.width / 2, output.height / 2, 1, 1), 0, 0);
                var finalCenter = pixels.GetPixel(0, 0);
                Assert.That(finalCenter.r, Is.GreaterThan(0.7f));
                Assert.That(finalCenter.g, Is.LessThan(0.2f));
                Assert.That(finalCenter.b, Is.GreaterThan(0.7f));
            }
            finally
            {
                blur.IsActive = previous;
                RenderTexture.active = active;
                camera.targetTexture = null;
                Object.DestroyImmediate(camera.gameObject);
                Object.DestroyImmediate(marker);
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(output);
            }
        }

        [UnityTest]
        public IEnumerator InterruptedSonolusUpdateLeavesTheOldPackagePlayableFromTheLibrary()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            var originalLibrary = Object.FindFirstObjectByType<LibraryScreen>();
            LibraryScreen recoveredLibrary = null;
            string root = Path.Combine(Path.GetTempPath(), "OpenSekai-SonolusRecovery-" + System.Guid.NewGuid().ToString("N"));
            string libraryRoot = Path.Combine(root, "library");
            string indexRoot = Path.Combine(root, "index");
            string stagingRoot = Path.Combine(root, "staging");
            try
            {
                var server = SonolusServerAddress.Parse("example.com");
                var oldLevel = BaselineSonolusLevel(1);
                var newLevel = BaselineSonolusLevel(2);
                var installer = new SonolusLevelInstaller(new SongPackageManager(libraryRoot), indexRoot, stagingRoot);
                var oldPackage = installer.PublishPackage(Stage("old"), server, oldLevel);
                var unpublished = installer.PreparePublish(Stage("update"), server, newLevel);
                Assert.That(unpublished.RootDirectory, Is.Not.EqualTo(oldPackage.RootDirectory));
                Assert.That(Directory.Exists(unpublished.RootDirectory), Is.True);
                Assert.That(Directory.Exists(oldPackage.RootDirectory), Is.True);

                var recoveredPackages = new SongPackageManager(libraryRoot);
                var recoveredInstaller = new SonolusLevelInstaller(recoveredPackages, indexRoot, stagingRoot);
                string recoveredDirectory = recoveredInstaller.FindInstalled(server, oldLevel.Name);
                Assert.That(recoveredDirectory, Is.EqualTo(oldPackage.RootDirectory));
                Assert.That(recoveredInstaller.StateOf(server, oldLevel), Is.EqualTo(SonolusInstallState.Installed));
                Assert.That(recoveredInstaller.StateOf(server, newLevel), Is.EqualTo(SonolusInstallState.Outdated));
                Assert.That(Directory.Exists(unpublished.RootDirectory), Is.False);
                Assert.That(recoveredPackages.LoadItems().Select(item => item.Entry.RootDirectory),
                    Is.EqualTo(new[] { recoveredDirectory }));

                originalLibrary.gameObject.SetActive(false);
                recoveredLibrary = LibraryScreen.Create(new AppContext(recoveredPackages, OpenSekai.Shared.Settings.LiveSettingsStore.Shared));
                Transform actions = recoveredLibrary.transform.Find("Main/DetailColumn/Detail/Actions");
                Assert.That(actions, Is.Not.Null);
                var modes = actions.Find("Modes").GetComponent<Button>();
                var start = actions.Find("Start").GetComponent<Button>();
                Assert.That(start.interactable, Is.True, "the recovered package should be selected and playable");
                modes.onClick.Invoke();
                var modePanel = recoveredLibrary.GetComponentsInChildren<RectTransform>().Single(rect => rect.name == "ModeSelection");
                if (!LibraryModes.Enabled(LibraryMode.Auto)) modePanel.Find("Frame/Card/Body/Auto").GetComponent<Button>().onClick.Invoke();
                modePanel.Find("Frame/Card/Close").GetComponent<Button>().onClick.Invoke();
                start.onClick.Invoke();

                yield return WaitFor(() => SceneLoader.GetActiveScene().name == "Core"
                    && Object.FindFirstObjectByType<SoloLiveController>() != null,
                    BOOT_TIMEOUT_SECONDS, "starting the recovered package through the library");
                Assert.That(SoundManager.Instance.IsLoadedSoundBundle(oldPackage.AudioCueName), Is.True);
                Assert.That(SoundManager.Instance.IsLoadedSoundBundle(unpublished.AudioCueName), Is.False);

                yield return WaitFor(() => SceneLoader.GetActiveScene().name == "Library"
                    && Object.FindFirstObjectByType<ResultPage>() != null,
                    25f, "showing the recovered package's autoplay result");
                var panel = Object.FindFirstObjectByType<ResultPage>();
                var result = panel.Current;
                Assert.That(result, Is.Not.Null);
                Assert.That(result.PackageDirectory, Is.EqualTo(recoveredDirectory));
                Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Completed));
                Assert.That(result.IsAuto, Is.True);
                Assert.That(result.Score, Is.EqualTo(1_000_000));
                Assert.That(result.Rank, Is.EqualTo(ScoreRank.S));
                Assert.That(originalLibrary == null, Is.True, "the original Library scene should have unloaded");
                Assert.That(SoundManager.Instance.IsLoadedSoundBundle(oldPackage.AudioCueName), Is.False,
                    "returning to Library releases the completed song from the audio catalog");
            }
            finally
            {
                if (LibraryModes.Enabled(LibraryMode.Auto)) LibraryModes.Toggle(LibraryMode.Auto);
                if (recoveredLibrary != null)
                {
                    Object.DestroyImmediate(recoveredLibrary.gameObject);
                    if (originalLibrary != null) LibraryPageRegistry.Register(originalLibrary);
                }
                if (originalLibrary != null) originalLibrary.gameObject.SetActive(true);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }

            string Stage(string revision)
            {
                string destination = Directory.CreateDirectory(Path.Combine(root, "sources", revision)).FullName;
                WriteShortLegacyPackage(destination, "sonolus-recovery-" + revision);
                File.Copy(Path.Combine(Application.dataPath, "../Tools/fixtures/baseline_tap/jacket.png"), Path.Combine(destination, "jacket.png"));
                return destination;
            }
        }

        // P2-2: playing a server chart without installing asks for its music once, not once for the header and again
        // for the whole file, and decodes it from the downloaded file.
        [UnityTest]
        public IEnumerator TemporaryPlayRequestsTheMusicOnce() => UniTask.ToCoroutine(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "OpenSekai-TemporaryMusic-" + System.Guid.NewGuid().ToString("N"));
            string source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
            var previous = SonolusClient.CaptureResponder;
            AudioClip clip = null;
            try
            {
                WriteNextRushTimingPackage(source);
                string chartPath = Path.Combine(source, "level-data.json");
                string musicPath = Path.Combine(source, "audio-resource-hash");
                File.Move(Path.Combine(source, "audio.wav"), musicPath);
                int musicRequests = 0;
                SonolusClient.CaptureResponder = url =>
                {
                    if (url.EndsWith("/music", System.StringComparison.Ordinal))
                    {
                        musicRequests++;
                        return new System.Uri(musicPath).AbsoluteUri;
                    }

                    return url.EndsWith("/chart", System.StringComparison.Ordinal) ? new System.Uri(chartPath).AbsoluteUri
                        : throw new AssertionException("unexpected request " + url);
                };
                var address = SonolusServerAddress.Parse("https://example.invalid");
                var details = SonolusLevelDetails.From(new JObject
                {
                    ["item"] = new JObject
                    {
                        ["name"] = "music-once-" + System.Guid.NewGuid().ToString("N"),
                        ["engine"] = new JObject { ["name"] = SonolusLevelInstaller.SUPPORTED_ENGINE },
                        ["data"] = new JObject { ["url"] = "/chart" },
                        ["bgm"] = new JObject { ["url"] = "/music" }
                    }
                });
                string staging = Path.Combine(root, "staging");
                var installer = new SonolusLevelInstaller(new SongPackageManager(Path.Combine(root, "library")),
                    Path.Combine(root, "index"), staging);

                TemporarySongPackage package = await installer.LoadTemporaryAsync(new SonolusClient(address), details, null,
                    CancellationToken.None);
                clip = package.Audio;
                Assert.That(musicRequests, Is.EqualTo(1));
                Assert.That(clip, Is.Not.Null);
                Assert.That(package.AudioData, Is.EqualTo(File.ReadAllBytes(musicPath)));
                Assert.That(Directory.GetFiles(staging, "*", SearchOption.AllDirectories), Is.Empty, "the downloaded file is removed");
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                if (clip != null) Object.Destroy(clip);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        });

        [UnityTest]
        public IEnumerator TemporaryServerChartPlaysThenInstallsFromMemoryAndReleasesCache()
        {
            yield return LoadColdHome();
            Assert.That(Object.FindFirstObjectByType<LibraryScreen>(), Is.Null);
            var originalHome = HomeScreen.Current;
            string root = Path.Combine(Path.GetTempPath(), "OpenSekai-TemporarySonolus-" + System.Guid.NewGuid().ToString("N"));
            string source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
            try
            {
                WriteNextRushTimingPackage(source);
                string chartPath = Path.Combine(source, "level-data.json");
                string audioPath = Path.Combine(source, "audio.wav");
                byte[] chartData = File.ReadAllBytes(chartPath);
                byte[] audioData = File.ReadAllBytes(audioPath);
                string extensionlessPath = Path.Combine(source, "audio-resource-hash");
                File.Move(audioPath, extensionlessPath);
                AudioType audioType = SonolusClient.AudioTypeOf(audioData);
                Assert.That(audioType, Is.EqualTo(AudioType.WAV));
                AudioClip clip;
                using (var request = UnityWebRequestMultimedia.GetAudioClip(new System.Uri(extensionlessPath).AbsoluteUri, audioType))
                {
                    yield return request.SendWebRequest();
                    Assert.That(request.result, Is.EqualTo(UnityWebRequest.Result.Success), request.error);
                    Assert.That(request.downloadHandler.data, Is.EqualTo(audioData));
                    clip = DownloadHandlerAudioClip.GetContent(request);
                    Assert.That(clip, Is.Not.Null);
                }

                var address = SonolusServerAddress.Parse("https://example.invalid");
                var details = SonolusLevelDetails.From(new JObject
                {
                    ["item"] = new JObject
                    {
                        ["name"] = "cached-" + System.Guid.NewGuid().ToString("N"),
                        ["engine"] = new JObject { ["name"] = SonolusLevelInstaller.SUPPORTED_ENGINE },
                        ["data"] = new JObject { ["url"] = "/chart" },
                        ["bgm"] = new JObject { ["url"] = "/music" }
                    }
                });
                var installer = new SonolusLevelInstaller(new SongPackageManager(Path.Combine(root, "library")),
                    Path.Combine(root, "index"), Path.Combine(root, "staging"));
                var metadata = Newtonsoft.Json.JsonConvert.DeserializeObject<OpenSekai.Shared.Packages.SongPackageManifest>(
                    SonolusLevelInstaller.BuildManifest(details, ".wav", null));
                var entry = new OpenSekai.Shared.Packages.SongPackage(null, metadata);
                var chart = OpenSekai.Infrastructure.Charts.NextRushChartLoader.ReadFile(chartPath);
                var cached = new TemporarySongPackage(entry, chart, SongPackageHash.Compute(chartPath), clip, chartData, audioData, null);
                SonolusLevelInstaller.RememberTemporary(address, details.Level, cached);
                Directory.Delete(source, recursive: true);
                Assert.That(installer.FindInstalled(address, details.Level.Name), Is.Null);

                originalHome.ShowServerImmediately();
                var screen = Object.FindFirstObjectByType<ServerScreen>();
                var page = screen.Top;
                var covers = screen.Covers;
                var serverInstaller = screen.Installer;
                screen.RequestPlay(null, "Temporary server test", cached);
                yield return WaitFor(
                    () =>
                    {
                        if (originalHome != null) Assert.That(Object.FindFirstObjectByType<LibraryScreen>(), Is.Null);
                        return SceneLoader.GetActiveScene().name == "Core" && Object.FindFirstObjectByType<SoloLiveController>() != null;
                    },
                    BOOT_TIMEOUT_SECONDS, "playing the temporary chart without a package folder");
                Assert.That(screen.IsPresented, Is.False);
                Assert.That(originalHome == null, Is.True);
                var boot = (FreeLiveBootData)Object.FindFirstObjectByType<SoloLiveController>().BootData;
                Assert.That(boot.CustomMusicScoreKey, Is.EqualTo(cached.ChartHash));
                ResultPage panel = null;
                yield return WaitFor(
                    () => SceneLoader.GetActiveScene().name == "Library" && screen.IsPresented
                        && (panel = Object.FindFirstObjectByType<ResultPage>()) != null && panel.IsOpen,
                    25f, "returning to the server after temporary play");
                Assert.That(Object.FindFirstObjectByType<ServerScreen>(), Is.SameAs(screen));
                Assert.That(screen.gameObject.scene, Is.EqualTo(SceneLoader.GetActiveScene()));
                Assert.That(screen.Top, Is.SameAs(page));
                Assert.That(screen.Covers, Is.SameAs(covers));
                Assert.That(screen.Installer, Is.SameAs(serverInstaller));
                Assert.That(Object.FindFirstObjectByType<LibraryScreen>(), Is.Null);
                Assert.That(panel.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text == "返回服务器"), Is.True);
                var played = panel.Current;
                Assert.That(played.Settlement.ScoreKey, Is.EqualTo(cached.ChartHash));
                Assert.That(played.Settlement.PlayId, Is.Not.Empty);
                Assert.That(played.Settlement.SaveState, Is.EqualTo(HistorySaveState.Saved));
                Assert.That(clip != null, Is.True, "releasing live audio must leave the cache usable");
                Assert.That(installer.FindInstalled(address, details.Level.Name), Is.Null);

                Assert.That(screen.TryHandleBack(), Is.True);
                Assert.That(panel.IsOpen, Is.False);
                Assert.That(screen.IsPresented, Is.True);
                var install = installer.InstallAsync(new SonolusClient(address), details, null, CancellationToken.None).ToCoroutine(
                    installed =>
                    {
                        Assert.That(File.ReadAllBytes(installed.ScorePath), Is.EqualTo(chartData));
                        Assert.That(SongPackageHash.Compute(installed.ScorePath), Is.EqualTo(boot.CustomMusicScoreKey));
                        Assert.That(File.ReadAllBytes(installed.AudioPath), Is.EqualTo(audioData));
                    });
                yield return install;
                Assert.That(installer.FindInstalled(address, details.Level.Name), Is.Not.Null);
                Assert.That(SonolusLevelInstaller.FindTemporary(address, details.Level), Is.Null);
                yield return null;
                Assert.That(clip == null, Is.True, "the promoted clip should be released");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [UnityTest]
        [Explicit("Longer Dan variant for last-note failure and skipping the first song's outro.")]
        public IEnumerator DanCoursePreflightsAllSongsCarriesLifeAndFailsOnTheLastMiss()
        {
            yield return PlayTwoSongDan(2, DanOutcome.Failed);
        }

        [UnityTest]
        public IEnumerator WebChartShowsBothSourceLinksAndCanPrepareALegacyChartForDan()
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "DanWeb-" + System.Guid.NewGuid().ToString("N"))).FullName;
            var canvas = new GameObject("Source canvas", typeof(RectTransform), typeof(Canvas));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            try
            {
                var library = new SongPackageManager(Path.Combine(root, "library"));
                var draft = library.CreateNewEntry();
                string audioFixture = Directory.CreateDirectory(Path.Combine(root, "audio")).FullName;
                WriteNextRushTimingPackage(audioFixture);
                draft = library.ReplaceAudioFile(draft, Path.Combine(audioFixture, "audio.wav"));
                var chart = OpenSekai.Infrastructure.Charts.ChartFileReader.Read(draft);
                chart.NoteList.Add(new ChartNote(1, 480, 4, 6, NoteCategory.Normal));
                OpenSekai.Infrastructure.Charts.ChartFileReader.Write(draft, chart);
                string zip = library.ExportZip(draft, Path.Combine(root, "download.zip"));
                const string PAGE = "https://charts.test/song/1";
                const string DOWNLOAD = "https://cdn.test/chart.zip?token=a%2Fb";
                var import = library.ImportDownloadedZipAsync(zip, "51", source: SongPackageSource.FromWeb(PAGE, DOWNLOAD));
                while (!import.IsCompleted) yield return null;
                var installed = import.GetAwaiter().GetResult();
                var item = library.LoadItems().Single(item => item.Entry.RootDirectory == installed.RootDirectory);

                using var panel = new LibraryChartInfoPanel(canvas.transform, _ => UniTask.FromResult(RankCheck.Known));
                using var detail = new LibraryDetailPanel((RectTransform)canvas.transform, 0f, null, null, () => panel.Show(item));
                detail.Show(item, null, animate: false);
                // Failed runs count as plays but leave no best: the panel says so instead of "never played" (X-D1).
                bool Says(string text) => canvas.GetComponentsInChildren<TextMeshProUGUI>(true).Any(label => label.text == text);
                Assert.That(Says("还没有游玩记录"), Is.True);
                detail.ShowScore(item, new CustomMusicScorePlayHistorySummary(null, "2026-12-01T00:00:00Z", 3));
                Assert.That(Says(LibraryDetailPanel.NoClearTitle(3)), Is.True);
                Assert.That(Says("还没有游玩记录"), Is.False);
                detail.ShowScore(item, null);
                var info = canvas.transform.Find("Detail/Info");
                var details = (RectTransform)info.Find("Details");
                var difficulty = (RectTransform)info.Find("Difficulty");
                var level = (RectTransform)info.Find("Level");
                var length = (RectTransform)info.Find("Length");
                var detailsLabel = details.GetComponentInChildren<TextMeshProUGUI>();
                Assert.That(details.gameObject.activeInHierarchy, Is.True);
                Assert.That(details.anchorMin.x, Is.EqualTo(1f));
                Assert.That(details.anchorMax.x, Is.EqualTo(1f));
                Assert.That(details.offsetMax.x, Is.Zero);
                Assert.That(details.anchoredPosition.y, Is.EqualTo(difficulty.anchoredPosition.y - difficulty.rect.height / 2f + LibraryDetailPanel.DETAILS_LIFT));
                Assert.That(difficulty.anchoredPosition.x, Is.Zero);
                Assert.That(level.anchoredPosition.x, Is.GreaterThan(difficulty.anchoredPosition.x + difficulty.rect.width));
                Assert.That(length.offsetMin.x, Is.GreaterThan(level.anchoredPosition.x + level.rect.width));
                Assert.That(length.offsetMax.x, Is.LessThan(details.offsetMin.x));
                Assert.That(detailsLabel.text, Is.EqualTo("详情"));
                detail.SetAccess(ChartInfoAccess.Check);
                Assert.That(detailsLabel.text, Is.EqualTo("检查"));
                detail.SetAccess(ChartInfoAccess.Blocked);
                Assert.That(detailsLabel.text, Is.EqualTo("详情"));
                Assert.That(details.GetComponent<Button>().interactable, Is.True, "a blocked tap still explains itself");
                detail.ShowHint("未记录下载地址，没有可查看的详情");
                Assert.That(info.Find("Hint").gameObject.activeSelf, Is.True);
                detail.Show(item, null, animate: false);
                Assert.That(info.Find("Hint").gameObject.activeSelf, Is.False);

                detail.SetAccess(ChartInfoAccess.Open);
                details.GetComponent<Button>().onClick.Invoke();
                yield return null;
                Canvas.ForceUpdateCanvases();
                var urls = canvas.GetComponentsInChildren<TextMeshProUGUI>().Where(label => label.name == "Url").ToArray();
                Assert.That(urls.Select(label => label.text), Is.EqualTo(new[] { PAGE, DOWNLOAD }));
                Assert.That(urls.All(label => label.rectTransform.rect.width > 0 && label.rectTransform.rect.height > 0), Is.True);
                Assert.That(canvas.GetComponentsInChildren<Button>().Count(button => button.name == "Copy"), Is.EqualTo(2));
                Assert.That(canvas.GetComponentsInChildren<Button>().Any(button => button.name == "RefreshRank"), Is.False);
                var labels = canvas.GetComponentsInChildren<TextMeshProUGUI>();
                Assert.That(labels.Single(label => label.name == "Verdict").text, Is.EqualTo(LibraryChartInfoPanel.UNRANKED_BANNER));
                Assert.That(labels.Single(label => label.name == "Note").text, Is.EqualTo("此来源不提供 Ranked 谱面"));
                canvas.GetComponentsInChildren<Button>().Single(button => button.name == "Rules").onClick.Invoke();
                yield return null;
                var rules = canvas.transform.Find("LibraryRankRules");
                Assert.That(rules.gameObject.activeSelf, Is.True);
                var rulesText = rules.GetComponentsInChildren<TextMeshProUGUI>().Single(label => label.name == "Text");
                Assert.That(rulesText.text, Is.EqualTo(LibraryRankRulesPanel.Rules()));
                Assert.That(rulesText.rectTransform.rect.height, Is.GreaterThan(400f));
                panel.Back();
                Assert.That(rules.gameObject.activeSelf, Is.False);
                Assert.That(panel.IsOpen, Is.True);
                panel.Back();
                Assert.That(panel.IsOpen, Is.False);

                var installer = new SonolusLevelInstaller(library, Path.Combine(root, "index"), Path.Combine(root, "staging"));
                using var preparation = new DanSongPreparation(installer, Path.Combine(root, "pinned"));
                yield return preparation.PrepareAsync(DanLibrarySong.ReferenceFor(item), CancellationToken.None).ToCoroutine(prepared =>
                {
                    Assert.That(prepared.ScoreKey, Is.EqualTo(item.ScoreKey));
                    Assert.That(File.Exists(Path.Combine(prepared.Directory, "score.json")), Is.True);
                });
            }
            finally
            {
                Object.Destroy(canvas);
                Directory.Delete(root, true);
            }
        }

        [UnityTest]
        public IEnumerator ChartDetailsFitsTheLinksUntilTheyExceedTheAvailableHeight()
        {
            var canvas = new GameObject("Chart details canvas", typeof(RectTransform), typeof(Canvas));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var page = new GameObject("Page", typeof(RectTransform)).GetComponent<RectTransform>();
            page.SetParent(canvas.transform, false);
            page.sizeDelta = new Vector2(1200f, 900f);
            try
            {
                const string PAGE = "https://charts.test/song/1";
                const string DOWNLOAD = "https://charts.test/download?token=";
                var package = new SongPackage("chart-links", new SongPackageManifest { title = "Chart links" });
                SongPackageItem WithLinks(string sourcePage, string download) =>
                    new SongPackageItem(package, default, true, true, true, false, default, "original",
                        SongPackageSource.FromWeb(sourcePage, download));

                using var panel = new LibraryChartInfoPanel(page, _ => UniTask.FromResult(RankCheck.Known));
                panel.Show(WithLinks(null, DOWNLOAD + "short"));
                yield return null;
                Canvas.ForceUpdateCanvases();

                var card = (RectTransform)page.Find("LibraryChartInfo/Frame/Card");
                var scroll = card.GetComponentInChildren<ScrollRect>();
                var lastRow = (RectTransform)scroll.content.Find("SecondLink");
                float shortCardHeight = card.rect.height;
                Assert.That(scroll.vertical, Is.False);
                Assert.That(scroll.viewport.rect.height, Is.EqualTo(scroll.content.rect.height));
                Assert.That(scroll.content.rect.height, Is.EqualTo(lastRow.rect.height));
                Assert.That(lastRow.offsetMax.y, Is.Zero);

                panel.Show(WithLinks(PAGE, DOWNLOAD + new string('W', 180)));
                yield return null;
                Canvas.ForceUpdateCanvases();
                Assert.That(card.rect.height, Is.GreaterThan(shortCardHeight));
                Assert.That(scroll.vertical, Is.False);
                Assert.That(scroll.viewport.rect.height, Is.EqualTo(scroll.content.rect.height));
                Assert.That(scroll.content.rect.height, Is.EqualTo(-lastRow.offsetMin.y));
                Assert.That(lastRow.Find("Url").GetComponent<TextMeshProUGUI>().textInfo.lineCount, Is.GreaterThan(1));

                panel.Show(WithLinks(PAGE, DOWNLOAD + new string('W', 2400)));
                yield return null;
                Canvas.ForceUpdateCanvases();
                float fullWidthContentHeight = scroll.content.rect.height;
                Assert.That(card.rect.height, Is.EqualTo(((RectTransform)card.parent).rect.height));
                Assert.That(scroll.vertical, Is.True);
                Assert.That(scroll.viewport.rect.height, Is.LessThan(fullWidthContentHeight));
                scroll.verticalNormalizedPosition = 0f;
                Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(0f));

                page.sizeDelta = new Vector2(800f, 720f);
                yield return null;
                Canvas.ForceUpdateCanvases();
                Assert.That(card.rect.height, Is.EqualTo(((RectTransform)card.parent).rect.height));
                Assert.That(scroll.content.rect.height, Is.GreaterThan(fullWidthContentHeight));
                Assert.That(scroll.vertical, Is.True);

                panel.Show(WithLinks(null, DOWNLOAD + "short"));
                yield return null;
                Canvas.ForceUpdateCanvases();
                Assert.That(card.rect.height, Is.EqualTo(shortCardHeight));
                Assert.That(scroll.vertical, Is.False);
                Assert.That(scroll.viewport.rect.height, Is.EqualTo(scroll.content.rect.height));
                Assert.That(scroll.content.anchoredPosition, Is.EqualTo(Vector2.zero));
            }
            finally
            {
                Object.Destroy(canvas);
            }
        }

        [UnityTest]
        public IEnumerator ChartDetailsRefreshesOnlyOnRequestAndKeepsTheLocalVerdictOnFailure()
        {
            var canvas = new GameObject("Ranked details canvas", typeof(RectTransform), typeof(Canvas));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            // A fixed page: the Game view may be too short for the whole card.
            var page = new GameObject("Page", typeof(RectTransform)).GetComponent<RectTransform>();
            page.SetParent(canvas.transform, false);
            page.sizeDelta = new Vector2(1200f, 900f);
            string id = (1L + (uint)System.Guid.NewGuid().GetHashCode()).ToString();
            var source = SongPackageSource.FromWeb("https://opensekai.com/chart?id=" + id, "https://opensekai.com/download?id=" + id);
            var package = new SongPackage("ranked-details", new SongPackageManifest { title = "Ranked details", playLevel = 30 });
            var item = new SongPackageItem(package, default, true, true, true, false, default, "original", source);
            string key = item.RankKey;
            string rankFile = Path.Combine(Application.persistentDataPath, "ChartRanks", key + ".json");
            try
            {
                ChartRankCache.Save(key, ChartRankCache.FromWeb("quality", 30, item.ScoreKey));
                var request = new UniTaskCompletionSource<RankCheck>();
                int checks = 0;
                using var panel = new LibraryChartInfoPanel(page, actual =>
                {
                    Assert.That(actual, Is.SameAs(item));
                    checks++;
                    return request.Task;
                });
                panel.Show(item);
                yield return null;
                Canvas.ForceUpdateCanvases();

                var labels = canvas.GetComponentsInChildren<TextMeshProUGUI>();
                var verdict = labels.Single(label => label.name == "Verdict");
                var note = labels.Single(label => label.name == "Note");
                var banner = (RectTransform)verdict.transform.parent;
                var links = (RectTransform)banner.parent.Find("Links");
                var refresh = canvas.GetComponentsInChildren<Button>().Single(button => button.name == "RefreshRank");
                var refreshRect = (RectTransform)refresh.transform;
                var rulesRect = (RectTransform)banner.parent.Find("Rules");
                Assert.That(links.offsetMin.y, Is.GreaterThan(banner.offsetMax.y));
                Assert.That(note.rectTransform.offsetMax.y, Is.EqualTo(banner.offsetMin.y));
                Assert.That(refreshRect.offsetMax.y, Is.LessThan(note.rectTransform.offsetMin.y));
                Assert.That(refreshRect.offsetMax.x, Is.LessThan(rulesRect.offsetMin.x));
                Assert.That(refreshRect.offsetMin.y, Is.EqualTo(rulesRect.offsetMin.y));
                Assert.That(refreshRect.rect.size, Is.EqualTo(new Vector2(196f, 56f)));
                var refreshLabel = refresh.GetComponentInChildren<TextMeshProUGUI>();
                Assert.That(refreshLabel.text, Is.EqualTo("刷新 Ranked 状态"));
                Assert.That(checks, Is.Zero, "opening details must only read the local verdict");
                Assert.That(verdict.text, Is.EqualTo(LibraryChartInfoPanel.RANKED_BANNER));

                refresh.onClick.Invoke();
                Assert.That(refresh.interactable, Is.False);
                refresh.onClick.Invoke();
                Assert.That(checks, Is.EqualTo(1));
                request.TrySetResult(new RankCheck(RankCheckOutcome.RetryLater, "连接失败"));
                yield return null;
                Assert.That(refresh.interactable, Is.True);
                Assert.That(verdict.text, Is.EqualTo(LibraryChartInfoPanel.RANKED_BANNER));
                Assert.That(note.text, Is.EqualTo("连接失败"));
                Assert.That(refreshLabel.text, Is.EqualTo("刷新 Ranked 状态"));

                request = new UniTaskCompletionSource<RankCheck>();
                refresh.onClick.Invoke();
                Assert.That(checks, Is.EqualTo(2));
                ChartRankCache.Save(key, ChartRankCache.FromWeb("quality", 31, item.ScoreKey));
                request.TrySetResult(RankCheck.Known);
                yield return null;
                Assert.That(refresh.interactable, Is.True);
                Assert.That(verdict.text, Is.EqualTo(LibraryChartInfoPanel.UNRANKED_BANNER));
            }
            finally
            {
                File.Delete(rankFile);
                Object.Destroy(canvas);
            }
        }

        [UnityTest]
        public IEnumerator DanCourseAwardsTheBadgeWhenOneLifeRemains()
        {
            yield return PlayTwoSongDan(3, DanOutcome.Passed);
        }

        [UnityTest]
        [Explicit("Runs into the second song and restarts the course to check retry and abandonment.")]
        public IEnumerator DanPauseRetryStartsANewCourseAndQuitLeavesBothAttemptsUnawarded()
        {
            yield return PlayTwoSongDan(3, DanOutcome.Interrupted);
        }

        [UnityTest]
        public IEnumerator ClipboardOpensTheDanOrLevelAndBackReturnsWhereThePlayerWas()
        {
            yield return LoadColdHome();
            var home = HomeScreen.Current;
            var store = new PlayerProfileStore(Path.Combine(_historyRoot, System.Guid.NewGuid().ToString("N")));
            var original = home.ProfileStore;
            var read = ClipboardImport.Read;
            string clipboard = null;
            ClipboardImport.Read = () => clipboard;
            ClipboardImport.ResetForTests();
            DanDefinition Course(string label) => new DanDefinition(20, new DanDamage(0, 0, 1, 2, 3),
                new[] { "https://charts.test/levels/one", "https://charts.test/levels/two" }, label, "diamond", "#112233");
            IEnumerator Offer(string text)
            {
                clipboard = text;
                home.Clipboard.LookSoon();
                yield return null;
            }

            bool Asking() => home.Clipboard.Prompt != null && home.Clipboard.Prompt.IsOpen;
            IEnumerator Take(string text)
            {
                yield return Offer(text);
                yield return WaitFor(Asking, BOOT_TIMEOUT_SECONDS, "the clipboard prompt");
                home.Clipboard.Prompt.Go();
                yield return null;
            }

            try
            {
                home.ProfileStore = store;
                home.ShowHomeImmediately();
                yield return null;

                // With 识别剪贴板 off the clipboard is not read.
                var local = ApplicationLocalSettings.LoadFromStorage();
                local.DetectClipboard = false;
                bool readIt = false;
                ClipboardImport.Read = () => { readIt = true; return clipboard; };
                yield return Offer("https://charts.test/levels/switched-off");
                for (int i = 0; i < 5; i++) yield return null;
                Assert.That(readIt || Asking(), Is.False, "识别剪贴板 off");
                local.DetectClipboard = true;
                ClipboardImport.Read = () => clipboard;

                // Found on the clipboard, it is asked about first; 忽略 leaves the player where they are.
                yield return Offer("https://charts.test/levels/ignored");
                yield return WaitFor(Asking, BOOT_TIMEOUT_SECONDS, "the clipboard prompt");
                Assert.That(home.Clipboard.Prompt.Title, Is.EqualTo("检测到谱面链接"));
                Assert.That(home.Clipboard.Prompt.Subtitle, Does.Contain("charts.test").And.Contain("ignored"));
                Assert.That(home.Clipboard.Prompt.GoLabel, Is.EqualTo("打开谱面"));
                home.Clipboard.Prompt.Close();
                for (int i = 0; i < 5; i++) yield return null;
                Assert.That(home.IsHomeShown && !home.IsServerShown, Is.True, "ignored");

                // A 段位 seen on the home page: 段位 opens on its 粘贴段位 card, and closing it goes home.
                yield return Offer(Course("剪贴板一").ShareText);
                yield return WaitFor(Asking, BOOT_TIMEOUT_SECONDS, "the 段位 prompt");
                Assert.That(home.Clipboard.Prompt.Title, Is.EqualTo("检测到段位"));
                Assert.That(home.Clipboard.Prompt.Subtitle, Does.Contain("剪贴板一"));
                home.Clipboard.Prompt.Go();
                yield return WaitFor(() => home.IsDanShown && home.GetComponentInChildren<DanScreen>().Share.IsOpen, BOOT_TIMEOUT_SECONDS, "the pasted 段位");
                var dan = home.GetComponentInChildren<DanScreen>();
                dan.Share.Close();
                yield return WaitFor(() => home.IsHomeShown && !home.IsDanShown, BOOT_TIMEOUT_SECONDS, "back home from 段位");
                // The same text is offered once.
                home.Clipboard.LookSoon();
                for (int i = 0; i < 5; i++) yield return null;
                Assert.That(Asking() || home.IsDanShown, Is.False, "a text already offered");

                // A level seen on the home page: the server's level page, and back goes home.
                yield return Take("https://charts.test/levels/from-home");
                yield return WaitFor(() => home.IsServerShown, BOOT_TIMEOUT_SECONDS, "the level page from home");
                var server = home.GetComponentInChildren<ServerScreen>();
                Assert.That(server.Top, Is.InstanceOf<SonolusLevelPage>());
                yield return new WaitForSecondsRealtime(1f); // the page has risen out of its curtain
                Assert.That(server.TryHandleBack(), Is.False, "back leaves the server part from the level");
                server.Back();
                yield return WaitFor(() => home.IsHomeShown && !home.IsServerShown, BOOT_TIMEOUT_SECONDS, "back home from the level");
                Assert.That(server.HasExitPage, Is.False);
                Assert.That(server.Top, Is.Not.InstanceOf<SonolusLevelPage>(), "the server part is as it was");

                // A level seen in 段位: back goes to 段位.
                home.ShowDanImmediately();
                yield return null;
                yield return Take("看看这张谱 https://charts.test/levels/from-dan");
                yield return WaitFor(() => home.IsServerShown && server.Top is SonolusLevelPage, BOOT_TIMEOUT_SECONDS, "the level page from 段位");
                server.Back();
                yield return WaitFor(() => home.IsDanShown && !home.IsServerShown, BOOT_TIMEOUT_SECONDS, "back to 段位 from the level");
                Assert.That(server.HasExitPage, Is.False);

                // A 段位 seen in the server part: closing its card goes back there.
                home.ShowServerImmediately();
                yield return null;
                yield return Take(Course("剪贴板二").ShareText);
                yield return WaitFor(() => home.IsDanShown && dan.Share.IsOpen, BOOT_TIMEOUT_SECONDS, "the pasted 段位 from the server");
                dan.Share.Close();
                yield return WaitFor(() => home.IsServerShown && !home.IsDanShown, BOOT_TIMEOUT_SECONDS, "back to the server from 段位");

                // A level seen in the server part opens on top, and back goes to the page under it.
                ServerPage under = server.Top;
                yield return Take("https://charts.test/levels/from-server");
                Assert.That(server.Top, Is.InstanceOf<SonolusLevelPage>());
                Assert.That(server.HasExitPage, Is.False);
                yield return new WaitForSecondsRealtime(1f); // the page has slid in
                Assert.That(server.TryHandleBack(), Is.True);
                yield return WaitFor(() => server.Top == under, BOOT_TIMEOUT_SECONDS, "back to the page under the level");
                Assert.That(home.IsServerShown, Is.True);

                // Seen over a page that does not offer it, the clipboard waits for one that does.
                home.ShowLibraryImmediately();
                yield return null;
                clipboard = Course("剪贴板五").ShareText;
                home.Clipboard.LookSoon();
                for (int i = 0; i < 5; i++) yield return null;
                Assert.That(Asking(), Is.False, "not offered over the library");
                home.ShowHomeImmediately();
                yield return WaitFor(Asking, BOOT_TIMEOUT_SECONDS, "the prompt once back home");
                Assert.That(home.Clipboard.Prompt.Subtitle, Does.Contain("剪贴板五"));
                home.Clipboard.Prompt.Close();

                // A 段位 already saved is not offered; the game's own copy is not offered either.
                store.SaveDanDefinition(Course("剪贴板三"));
                home.ShowHomeImmediately();
                yield return null;
                yield return Offer(Course("剪贴板三").ShareText);
                ClipboardImport.Copy(Course("剪贴板四").ShareText);
                yield return Offer(Course("剪贴板四").ShareText);
                for (int i = 0; i < 5; i++) yield return null;
                Assert.That(Asking() || home.IsDanShown, Is.False, "nothing new to offer");
            }
            finally
            {
                ClipboardImport.Read = read;
                ClipboardImport.ResetForTests();
                ApplicationLocalSettings.LoadFromStorage().DetectClipboard = true;
                home.ProfileStore = original;
            }
        }

        [UnityTest]
        public IEnumerator DanEditorKeepsEachRateWithItsSongAndRestoresSavedRules()
        {
            yield return LoadColdHome();
            var home = HomeScreen.Current;
            home.ShowDanImmediately();
            var parent = (RectTransform)home.transform.Find("HomeCanvas");
            var layer = LibraryUi.CreateRect("CourseEditorTest", parent);
            LibraryUi.Stretch(layer);
            DanDefinition saved = null;
            using var editor = new DanEditorPanel(layer, (_, updated) => { saved = updated; return true; }, null);
            try
            {
                var legacy = new DanDefinition(20, new DanDamage(0, 0, 1, 2, 3),
                    new[] { "https://charts.test/levels/one", "https://charts.test/levels/two" }, "双曲", "diamond", "#112233");
                editor.Open(null);
                yield return null;
                var root = layer.Find("DanEditor");
                T Control<T>(Transform owner, string name) where T : Component =>
                    owner.GetComponentsInChildren<T>(true).Single(control => control.name == name);
                // A plate being made is never grey, named or not; it greys once saved and not yet passed.
                Assert.That(editor.Preview.Locked, Is.False, "a fresh 段位's plate");
                Control<TMP_InputField>(root, "Label").text = "新段位";
                Control<TMP_InputField>(root, "Label").text = string.Empty;
                Assert.That(editor.Preview.Locked, Is.False, "a cleared name");
                // Only the X closes it: a tap beside the card is caught and does nothing.
                var scrim = root.Find("Scrim");
                Assert.That(scrim.GetComponent<Image>().raycastTarget, Is.True);
                Assert.That(scrim.GetComponent<Button>(), Is.Null);
                Assert.That(root.Find("Frame/Card/Close").gameObject.activeSelf, Is.True);
                editor.Open(legacy);
                yield return null;
                var first = root.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "Song0");
                var second = root.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "Song1");
                Control<TMP_InputField>(first, "PlaybackRate").text = "0.5";
                Control<TMP_InputField>(second, "PlaybackRate").text = "1.25";
                Control<Button>(first, "Down").onClick.Invoke();
                Assert.That(Control<TMP_InputField>(first, "PlaybackRate").text, Is.EqualTo("1.25"));
                Control<Button>(root, "AllowPause").onClick.Invoke();
                Control<Button>(root, "FailOnZero").onClick.Invoke();
                var duration = Control<TMP_InputField>(root, "RestSeconds");
                duration.text = "2.5";
                Control<Button>(root, "RestEnabled").onClick.Invoke();
                Assert.That(duration.interactable, Is.False);
                Control<Button>(root, "Save").onClick.Invoke();
                Assert.That(saved, Is.Not.Null);
                Assert.That(saved.Songs, Is.EqualTo(legacy.Songs.Reverse()));
                Assert.That(saved.SongRates, Is.EqualTo(new[] { 1.25f, 0.5f }));
                Assert.That(saved.AllowPause || saved.FailOnZero || saved.RestEnabled, Is.False);
                Assert.That(saved.RestSeconds, Is.EqualTo(2.5f));
                editor.Open(DanDefinition.Parse(saved.ShareText));
                Control<Button>(root, "RestEnabled").onClick.Invoke();
                Assert.That(duration.interactable, Is.True);
                Assert.That(duration.text, Is.EqualTo("2.5"));
                yield return null;
            }
            finally { Object.Destroy(layer.gameObject); }
        }

        [UnityTest]
        [Explicit("Plays both songs at different rates with fail-on-zero, pause and rest disabled.")]
        public IEnumerator DanCanPlayBothSongsAtZeroLifeWithIndependentRatesAndNoPauseOrRest()
        {
            yield return PlayTwoSongDan(1, DanOutcome.Failed, finishAll: true);
        }

        [UnityTest]
        public IEnumerator DanZeroLifeBeforeTheLastNoteShowsFailedAndSkipsTheRemainingSongs()
        {
            yield return PlayTwoSongDan(1, DanOutcome.Failed, earlyFailure: true);
        }

        [UnityTest]
        public IEnumerator DanWithoutPauseFailsTheSongWhenTheAppGoesToTheBackground()
        {
            yield return PlayTwoSongDan(3, DanOutcome.Failed, background: true);
        }

        private static IEnumerator PlayTwoSongDan(int life, DanOutcome expected, bool finishAll = false, bool earlyFailure = false,
            bool background = false)
        {
            // A previous interrupted smoke test can leave Core live. Let its controller unload
            // before resetting the persistent scene manager for the next cold home.
            var previous = Object.FindFirstObjectByType<SoloLiveController>();
            if (previous != null && SceneLoader.GetActiveScene().name == "Core")
            {
                previous.Exit();
                yield return WaitFor(() => SceneLoader.GetActiveScene().name == "Library",
                    BOOT_TIMEOUT_SECONDS, "leaving the previous live");
            }
            yield return LoadColdHome();
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "DanLive-" + System.Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var address = SonolusServerAddress.Parse("https://dan.test");
                var profile = new PlayerProfileStore(Path.Combine(root, "player"));
                var installer = new SonolusLevelInstaller(new SongPackageManager(Path.Combine(root, "library")),
                    Path.Combine(root, "index"), Path.Combine(root, "staging"));
                var service = new DanChallengeService(profile, installer, Path.Combine(root, "pinned"));
                float restSeconds = expected == DanOutcome.Passed ? 0.3f : DanDefinition.DEFAULT_REST_SECONDS;
                double restStarted = 0;
                double elapsedRest = 0;
                float initialRest = 0;
                // Let the custom rest expire. Other enabled rests exercise the skip button.
                var restSongs = new System.Collections.Generic.List<int>();
                service.Changed += () =>
                {
                    if (service.Phase == DanPhase.StartingSong && service.SongNumber == 2 && expected == DanOutcome.Passed)
                        elapsedRest = Time.realtimeSinceStartupAsDouble - restStarted;
                    if (service.Phase != DanPhase.BetweenSongs) return;
                    restSongs.Add(service.SongNumber);
                    initialRest = service.RestRemaining;
                    restStarted = Time.realtimeSinceStartupAsDouble;
                    if (expected != DanOutcome.Passed) service.ContinueNow();
                };
                var links = new string[2];
                string secondChart = null;
                for (int i = 0; i < links.Length; i++)
                {
                    string dir = Directory.CreateDirectory(Path.Combine(root, "song" + i)).FullName;
                    WriteNextRushTimingPackage(dir);
                    var level = SonolusLevel.From(new JObject { ["name"] = "test" + i });
                    links[i] = address.LevelPage(level.Name);
                    var package = OpenSekai.Shared.Packages.SongPackageStorage.LoadEntry(dir);
                    var data = JObject.Parse(File.ReadAllText(package.ScorePath));
                    data["entities"] = new JArray(((JArray)data["entities"]).Where(e =>
                        (string)e["archetype"] == "Initialization" || (string)e["archetype"] == "#BPM_CHANGE" ||
                        (string)e["archetype"] == "NormalTapNote").Take(i == 0 && (earlyFailure || finishAll) ? 4 : 3));
                    File.WriteAllText(package.ScorePath, data.ToString());
                    installer.CommitPublication(address, level, package);
                    secondChart = package.ScorePath;
                }
                int ordinaryPlays = CustomMusicScorePlayHistoryStorage.Ranking.ReadPage(0, 1).TotalCount;
                var definition = new DanDefinition(life, new DanDamage(0, 0, 0, 0, 1), links, "双曲", "diamond", "#112233",
                    // The background course plays on at 0 life: leaving the app fails it all the same.
                    allowPause: !finishAll && !background, failOnZero: !finishAll && !background, restEnabled: !finishAll, restSeconds: restSeconds,
                    songRates: finishAll ? new[] { 1.5f, 0.75f } : null);
                string chart = File.ReadAllText(secondChart);
                File.WriteAllText(secondChart, "{}");
                yield return service.StartAsync(definition).ToCoroutine(result => Assert.That(result.Started, Is.False));
                Assert.That(service.SongNumber, Is.EqualTo(2));
                Assert.That(profile.ReadDanHistory(), Is.Empty);
                File.WriteAllText(secondChart, chart);
                int coreEntries = 0;
                int libraryEntries = 0;
                void Loaded(Scene scene, LoadSceneMode mode)
                {
                    if (scene.name == "Core") coreEntries++;
                    if (scene.name == "Library") libraryEntries++;
                }
                SceneLoader.sceneLoaded += Loaded;
                DanCourseOverlay overlay = null;
                try
                {
                    if (expected == DanOutcome.Interrupted) overlay = DanCourseOverlay.Ensure(service);
                    // As the 段位 page does: the library opens the result once, for this course only.
                    DanResultHandoff.Await(definition.Id);
                    Assert.That(DanResultHandoff.TakeFinished(service), Is.False, "not before the course ends");
                    yield return service.StartAsync(definition).ToCoroutine(result => Assert.That(result.Started, Is.True, result.Message));
                    File.Delete(secondChart); // Song two plays the copy fixed before the first scene load.
                    if (finishAll)
                    {
                        for (int number = 1; number <= 2; number++)
                        {
                            SoloLiveController live = null;
                            float rate = definition.SongRates[number - 1];
                            yield return WaitFor(() => service.SongNumber == number && coreEntries == number &&
                                (live = Object.FindFirstObjectByType<SoloLiveController>()) != null && live.JustPlayingState &&
                                Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None).Any(source =>
                                    source.isPlaying && Mathf.Abs(source.pitch - rate) < 0.001f), 45f, "playing course audio at " + rate);
                            live.Pause();
                            Assert.That(live.JustPlayingState, Is.True);
                            // A 段位's rate moves neither the judgement windows nor the scroll.
                            Assert.That(LiveConfig.PracticeWindowScale, Is.EqualTo(rate));
                            Assert.That(LiveConfig.PracticeScrollScale, Is.EqualTo(rate));
                            var badge = live.GetComponentInChildren<LiveRateBadge>();
                            badge.Refresh();
                            Assert.That(badge.Text, Is.EqualTo(RateCopy.Format(rate)));
                            Assert.That(badge.Color, Is.EqualTo(RateCopy.WindowsKept));
                            if (number == 2) Assert.That(service.RemainingLife, Is.Zero);
                        }
                    }
                    else if (background)
                    {
                        // The app going to the background fails a no-pause 段位's song as a life run out
                        // does: no pause dialog, and LIVE FAILED once the app is back.
                        SoloLiveController live = null;
                        yield return WaitFor(() => service.SongNumber == 1 && coreEntries == 1 &&
                            (live = Object.FindFirstObjectByType<SoloLiveController>()) != null && live.JustPlayingState,
                            45f, "playing the first song");
                        live.Pause();
                        Assert.That(live.JustPlayingState, Is.True, "a no-pause 段位 ignores the pause button");
                        live.SendMessage("OnApplicationPause", true);
                        Assert.That(live.JustPlayingState, Is.False);
                        Assert.That(live.GetComponentInChildren<LivePausePanel>(), Is.Null);
                        Assert.That(service.Attempt.Outcome, Is.EqualTo(DanOutcome.Failed));
                        Assert.That(service.RemainingLife, Is.Zero);
                        live.SendMessage("OnApplicationPause", false);
                        Assert.That(live.JustPlayingState, Is.False, "the failed song does not resume");
                    }
                    else if (!earlyFailure && expected != DanOutcome.Interrupted)
                        yield return CheckDanOutro(service, skip: expected == DanOutcome.Failed);
                    if (expected == DanOutcome.Interrupted)
                    {
                        string original = service.Attempt.Id;
                        SoloLiveController controller = null;
                        yield return WaitFor(() => coreEntries == 2 &&
                            (controller = Object.FindFirstObjectByType<SoloLiveController>()) != null && controller.JustPlayingState,
                            35f, "reaching the second chart");
                        controller.Pause();
                        yield return null;
                        Assert.That(service.Attempt.Id, Is.EqualTo(original));
                        Assert.That(service.RemainingLife, Is.EqualTo(life - 1));
                        var retry = controller.GetComponentInChildren<LivePausePanel>()
                            .GetComponentsInChildren<Button>().Single(button => button.name == "Retry");
                        retry.onClick.Invoke();
                        retry.onClick.Invoke();
                        LibraryLoadingOverlay loading = null;
                        yield return WaitFor(() => (loading = Object.FindFirstObjectByType<LibraryLoadingOverlay>()) != null,
                            BOOT_TIMEOUT_SECONDS, "showing the first song loading screen on retry");
                        Assert.That(overlay.IsRestShown, Is.False);
                        Assert.That(loading.GetComponentsInChildren<TextMeshProUGUI>().Select(label => label.text),
                            Does.Contain("正在载入第 1 首…"));
                        yield return WaitFor(() => coreEntries == 3 && service.Phase == DanPhase.Playing, BOOT_TIMEOUT_SECONDS,
                            "restarting at the first chart");
                        Assert.That(loading == null, Is.True, "The old scene's loading screen must leave with it.");
                        Assert.That(service.SongNumber, Is.EqualTo(1));
                        Assert.That(service.RemainingLife, Is.EqualTo(life));
                        Assert.That(service.Attempt.Id, Is.Not.EqualTo(original));
                        service.Quit();
                    }
                    if (expected == DanOutcome.Failed)
                    {
                        yield return WaitFor(() => service.Attempt.Outcome == DanOutcome.Failed, 55f, "judging the failing note");
                        var resultView = Object.FindFirstObjectByType<LiveResultView>(FindObjectsInactive.Include);
                        Assert.That(resultView, Is.Not.Null);
                        yield return WaitFor(() => resultView != null && resultView.GetComponentsInChildren<Transform>()
                            .Any(t => t.name.StartsWith("fx_result_failed_v2")), 4f, "showing LIVE FAILED before leaving Core");
                    }
                    yield return WaitFor(() => service.Phase == DanPhase.Finished || service.Phase == DanPhase.Error,
                        55f, "completing two manual charts");
                    Assert.That(service.Error, Is.Null);
                    yield return WaitFor(() => libraryEntries == 1, BOOT_TIMEOUT_SECONDS, "returning directly from the course");
                    if (expected != DanOutcome.Interrupted)
                    {
                        Assert.That(DanResultHandoff.TakeFinished(service), Is.True);
                        Assert.That(DanResultHandoff.TakeFinished(service), Is.False, "the hand-off is taken once");
                    }
                }
                finally
                {
                    DanResultHandoff.Forget();
                    SceneLoader.sceneLoaded -= Loaded;
                    if (overlay != null) Object.Destroy(overlay.gameObject);
                }
                if (background)
                {
                    Assert.That(coreEntries, Is.EqualTo(1));
                    var failed = profile.ReadDanHistory().Single();
                    Assert.That(failed.Outcome, Is.EqualTo(DanOutcome.Failed));
                    Assert.That(failed.Songs.Single().Kind, Is.EqualTo(PlayResultKind.Failed));
                    Assert.That(failed.Songs.Single().Score.life, Is.Zero);
                    Assert.That(service.NewlyAwarded, Is.False);
                    yield break;
                }
                if (earlyFailure)
                {
                    Assert.That(coreEntries, Is.EqualTo(1));
                    Assert.That(restSongs, Is.Empty);
                    var failed = profile.ReadDanHistory().Single();
                    Assert.That(failed.Outcome, Is.EqualTo(DanOutcome.Failed));
                    Assert.That(failed.Songs.Single().Score.missCount, Is.EqualTo(1));
                    Assert.That(service.NewlyAwarded, Is.False);
                    yield break;
                }
                if (!finishAll)
                {
                    Assert.That(initialRest, Is.EqualTo(restSeconds));
                    if (expected == DanOutcome.Passed) Assert.That(elapsedRest, Is.GreaterThanOrEqualTo(restSeconds - 0.001));
                }
                Assert.That(restSongs, Is.EqualTo(finishAll ? System.Array.Empty<int>() : new[] { 2 }), "Only advancing to the second chart should show the rest screen.");
                Assert.That(CustomMusicScorePlayHistoryStorage.Ranking.ReadPage(0, 1).TotalCount, Is.EqualTo(ordinaryPlays));
                if (expected == DanOutcome.Interrupted)
                {
                    var history = profile.ReadDanHistory();
                    Assert.That(history.Count, Is.EqualTo(2));
                    Assert.That(history.All(a => a.Outcome == DanOutcome.Interrupted), Is.True);
                    Assert.That(history.Select(a => a.Songs.Count), Is.EquivalentTo(new[] { 1, 2 }));
                    Assert.That(profile.Read().EarnedDanIds, Is.Empty);
                    yield break;
                }
                Assert.That(coreEntries, Is.EqualTo(2));
                var attempt = profile.ReadDanHistory().Single();
                Assert.That(attempt.Songs.Select(s => s.StartingLife), Is.EqualTo(new[] { life, life - 1 }));
                Assert.That(attempt.Songs.Select(s => s.Score.life), Is.EqualTo(new[] { life - 1, Mathf.Max(0, life - 2) }));
                Assert.That(attempt.Outcome, Is.EqualTo(expected));
                if (finishAll)
                {
                    Assert.That(attempt.Songs.Select(s => s.Kind), Is.EqualTo(new[] { PlayResultKind.Completed, PlayResultKind.Failed }));
                    Assert.That(attempt.Songs.Select(song => song.Score.missCount), Is.EqualTo(new[] { 2, 1 }), "zero life still judges every song");
                }
                Assert.That(attempt.Songs.All(song => song.Ranked.HasValue), Is.True);
                Assert.That(attempt.Songs.Select(song => song.PlayLevel), Is.EqualTo(new[] { 33, 33 }));
                Assert.That(service.NewlyAwarded, Is.EqualTo(expected == DanOutcome.Passed));
                Assert.That(service.ReachedAchievementIds.Contains("DAN-01"), Is.EqualTo(expected == DanOutcome.Passed));
                Assert.That(PlayResultHandoff.Pending, Is.Null);
            }
            finally { Directory.Delete(root, true); }
        }

        private static IEnumerator CheckDanOutro(DanChallengeService service, bool skip)
        {
            // The first song has a long audible tail and enough life to finish in both courses.
            yield return WaitFor(() => service.Attempt.Songs.Count == 1, BOOT_TIMEOUT_SECONDS, "judging the last note");
            var controller = Object.FindFirstObjectByType<SoloLiveController>();
            var life = Object.FindFirstObjectByType<LifeView>();
            var front = Object.FindFirstObjectByType<LiveFrontView>();
            var result = Object.FindFirstObjectByType<LiveResultView>(FindObjectsInactive.Include);
            const BindingFlags FIELDS = BindingFlags.Instance | BindingFlags.NonPublic;
            var span = (LiveTimelineSpan)typeof(BaseLiveController).GetField("timelineSpan", FIELDS).GetValue(controller);
            var fade = (SpriteRenderer)typeof(LiveFrontView).GetField("fade", FIELDS).GetValue(front);
            var resultBackground = (SpriteRenderer)typeof(LiveResultView).GetField("background", FIELDS).GetValue(result);
            Assert.That(fade.enabled, Is.False);
            yield return WaitFor(() => life.IsSkipShown, 4f, "offering to skip the course outro");
            Assert.That(fade.enabled, Is.False);
            if (skip) controller.SkipOutro();
            yield return WaitFor(() => fade.enabled, 5f, "starting the black fade");
            double fadeAt = controller.CaptureTimeMs / 1000d;
            if (skip) Assert.That(fadeAt, Is.LessThan(span.ResultEffectSeconds));
            else Assert.That(fadeAt, Is.EqualTo(span.ResultEffectSeconds).Within(0.15d));
            Assert.That(life.IsSkipShown, Is.False);
            Assert.That(resultBackground.gameObject.activeSelf, Is.False);
            yield return WaitFor(() => fade.color.a > 0f && fade.color.a < 1f, 1f, "fading through partial black");
            Assert.That(service.Phase, Is.EqualTo(DanPhase.Playing));
        }

        private static SonolusLevel BaselineSonolusLevel(int version) => SonolusLevel.From(new JObject
        {
            ["name"] = "baseline-tap",
            ["version"] = version,
            ["engine"] = new JObject { ["name"] = SonolusLevelInstaller.SUPPORTED_ENGINE },
            ["data"] = new JObject { ["url"] = "/chart" },
            ["bgm"] = new JObject { ["url"] = "/music" },
            ["cover"] = new JObject { ["url"] = "/cover" }
        });

        [UnityTest]
        public IEnumerator NextRushOffsetKeepsThePlaybackClockThroughPauseRetryAndResult()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            string directory = Path.Combine(Path.GetTempPath(), "OpenSekai-NextRushTiming-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var settings = OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load();
            int? previousInfoMode = settings.CustomMusicScoreMusicInfoDisplayMode;
            settings.CustomMusicScoreMusicInfoDisplayMode = LiveSettingData.MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE;
            try
            {
                WriteNextRushTimingPackage(directory);
                StartThroughLibraryRetry(directory);

                const BindingFlags FIELDS = BindingFlags.Instance | BindingFlags.NonPublic;
                SoloLiveController controller = null;
                yield return WaitFor(
                    () =>
                    {
                        var activePanel = Object.FindFirstObjectByType<ResultPage>();
                        var loadResult = activePanel == null ? null : activePanel.Current;
                        if (loadResult?.Kind == PlayResultKind.LoadError)
                            Assert.Fail(loadResult.Message);
                        controller = Object.FindFirstObjectByType<SoloLiveController>();
                        return controller != null && controller.JustPlayingState;
                    },
                    BOOT_TIMEOUT_SECONDS, "reaching the signed run-in");

                var clockField = typeof(BaseLiveController).GetField("currentMusicTimeMs", FIELDS);
                var spanField = typeof(BaseLiveController).GetField("timelineSpan", FIELDS);
                var resultPendingField = typeof(SoloLiveController).GetField("_resultEffectPending", FIELDS);
                var logicField = typeof(SoloLiveController).GetField("_liveLogic", FIELDS);
                var front = Object.FindFirstObjectByType<LiveFrontView>();
                var lifeView = (LifeView)typeof(LiveFrontView).GetField("lifeView", FIELDS).GetValue(front);
                var gauge = (SpriteRenderer)typeof(LifeView).GetField("lifeDefaultGauge", FIELDS).GetValue(lifeView);
                var fullGauge = (Vector2)typeof(LifeView).GetField("_lifeDefaultGaugeSize", FIELDS).GetValue(lifeView);
                void AssertStartingLife()
                {
                    Assert.That(((LiveLogic)logicField.GetValue(controller)).Score.life, Is.EqualTo(325));
                    Assert.That(gauge.size.x, Is.EqualTo(fullGauge.x * 0.325f).Within(0.001f));
                }
                long ClockMs() => (long)clockField.GetValue(controller);
                AssertStartingLife();
                var span = (LiveTimelineSpan)spanField.GetValue(controller);
                Assert.That(span.PlaybackEndSeconds, Is.EqualTo(4f).Within(0.002f));
                Assert.That(span.MusicStartSeconds, Is.EqualTo(0.5f).Within(0.002f));
                Assert.That(span.MusicEndSeconds, Is.EqualTo(3f).Within(0.002f));
                Assert.That(span.FirstNoteSeconds, Is.LessThan(span.MusicStartSeconds));
                Assert.That(span.LastNoteSeconds, Is.GreaterThan(span.PlaybackEndSeconds));
                Assert.That(ClockMs() / 1000d, Is.EqualTo(span.StartSeconds).Within(0.20));

                controller.PauseLive();
                long beforeMusic = ClockMs();
                yield return new WaitForSecondsRealtime(0.12f);
                Assert.That(ClockMs(), Is.EqualTo(beforeMusic));
                Assert.That(SoundManager.Instance.GetAudioSyncedUnityTimer(), Is.LessThanOrEqualTo(1L));
                controller.ResumeNoCountDown();
                yield return WaitFor(() => ClockMs() > beforeMusic + 50, 2f, "resuming the silent run-in");

                front.UpdateLife(new LiveScore { life = int.MaxValue });
                var digits = (NumberView)typeof(LifeView).GetField("number", FIELDS).GetValue(lifeView);
                var renderers = (SpriteRenderer[])typeof(NumberView).GetField("_numberSpriteRenderers", FIELDS).GetValue(digits);
                var digitSprites = (Sprite[])typeof(NumberView).GetField("numberSprites", FIELDS).GetValue(digits);
                var hudSkin = (LiveHudSkin)typeof(NumberView).GetField("_hudSkin", FIELDS).GetValue(digits);
                Assert.That(renderers.Take(10).Select(renderer => renderer.sprite),
                    Is.EqualTo("7463847412".Select(digit =>
                        hudSkin?.Resolve("hud.life.digit." + digit, digitSprites[digit - '0'])?.Sprite ?? digitSprites[digit - '0'])));

                controller.Retry();
                yield return WaitFor(() => controller.JustPlayingState, BOOT_TIMEOUT_SECONDS, "restarting the signed run-in");
                Assert.That(ClockMs() / 1000d, Is.EqualTo(span.StartSeconds).Within(0.20));
                AssertStartingLife();

                yield return WaitFor(() =>
                {
                    var line = GameObject.Find("NoteLineView");
                    return line != null && line.GetComponent<MeshRenderer>().enabled
                        && line.GetComponent<MeshFilter>().sharedMesh.vertexCount > 8;
                }, BOOT_TIMEOUT_SECONDS, "drawing the hold with its attached separator after retry");

                MeshRenderer overlay = null;
                yield return WaitFor(() =>
                {
                    overlay = GameObject.Find("GuideLineView/Over")?.GetComponent<MeshRenderer>();
                    return overlay != null && overlay.enabled;
                }, BOOT_TIMEOUT_SECONDS, "drawing the full-screen connector with independent geometry through the live camera");
                Assert.That(overlay.sortingOrder, Is.GreaterThan(31));
                Assert.That(overlay.GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.EqualTo(8));

                yield return WaitFor(() => ClockMs() >= 850L, BOOT_TIMEOUT_SECONDS, "reaching the playing audio");
                controller.PauseLive();
                long duringMusic = ClockMs();
                yield return new WaitForSecondsRealtime(0.20f);
                Assert.That(ClockMs(), Is.EqualTo(duringMusic));
                controller.ResumeNoCountDown();
                yield return WaitFor(() => ClockMs() > duringMusic + 50L, 2f, "resuming the playing audio");
                Assert.That(ClockMs() - duringMusic, Is.LessThan(200L));
                yield return WaitFor(() => !overlay.enabled, 2f, "removing the full-screen guide at the end of its chart interval");

                yield return WaitFor(() => !controller.JustPlayingState, BOOT_TIMEOUT_SECONDS, "judging the last note after the audio file");
                Assert.That(ClockMs() / 1000d, Is.EqualTo(span.LastNoteSeconds).Within(0.20));
                Assert.That((bool)resultPendingField.GetValue(controller), Is.True);
                yield return WaitFor(() => !(bool)resultPendingField.GetValue(controller), 6f, "starting the result effect");
                Assert.That(ClockMs() / 1000d, Is.EqualTo(span.LastNoteSeconds + 1).Within(0.15));
                double resultStarted = Time.timeAsDouble;
                yield return WaitFor(() => SceneLoader.GetActiveScene().name != "Core", BOOT_TIMEOUT_SECONDS,
                    "leaving gameplay after the common result animation and fade");
                Assert.That(Time.timeAsDouble - resultStarted, Is.GreaterThanOrEqualTo(5.9d));

                yield return WaitFor(
                    () => SceneLoader.GetActiveScene().name == "Library" && Object.FindFirstObjectByType<ResultPage>() != null,
                    BOOT_TIMEOUT_SECONDS, "showing the NextRUSH+ result");
                var panel = Object.FindFirstObjectByType<ResultPage>();
                var result = panel.Current;
                Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Completed));
                Assert.That(result.AutoCount, Is.EqualTo(3));
            }
            finally
            {
                settings.CustomMusicScoreMusicInfoDisplayMode = previousInfoMode;
                Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator IntroAndOutroSkipBoundariesMatchInBothModes()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            string directory = Path.Combine(Path.GetTempPath(), "OpenSekai-LiveSkips-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var settings = OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load();
            int? previousInfoMode = settings.CustomMusicScoreMusicInfoDisplayMode;
            settings.CustomMusicScoreMusicInfoDisplayMode = LiveSettingData.MUSIC_INFO_DISPLAY_MODE_SKIP;
            try
            {
                WriteNextRushTimingPackage(directory);
                // Leave enough life to reach the outro even when both notes are missed in manual mode.
                File.WriteAllText(Path.Combine(directory, "level-data.json"), @"{
                    ""bgmOffset"": 0,
                    ""entities"": [
                        { ""archetype"": ""Initialization"", ""data"": [{ ""name"": ""initialLife"", ""value"": 1500 }] },
                        { ""archetype"": ""#BPM_CHANGE"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 0 }, { ""name"": ""#BPM"", ""value"": 120 }] },
                        { ""archetype"": ""NormalTapNote"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 3.5 }, { ""name"": ""lane"", ""value"": 0 }, { ""name"": ""size"", ""value"": 1 }] },
                        { ""archetype"": ""NormalTapNote"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 3.75 }, { ""name"": ""lane"", ""value"": 0 }, { ""name"": ""size"", ""value"": 1 }] }
                    ]
                }");

                const BindingFlags FIELDS = BindingFlags.Instance | BindingFlags.NonPublic;
                var clock = typeof(BaseLiveController).GetField("currentMusicTimeMs", FIELDS);
                var spanField = typeof(BaseLiveController).GetField("timelineSpan", FIELDS);
                var skipShown = typeof(SoloLiveController).GetField("_skipShown", FIELDS);
                var pending = typeof(SoloLiveController).GetField("_resultEffectPending", FIELDS);
                var introSkip = typeof(SoloLiveController).GetMethod("SkipIntro", FIELDS);
                var outroSkip = typeof(SoloLiveController).GetMethod("SkipOutro", FIELDS);
                var resultAnimation = typeof(SoloLiveController).GetMethod("GetLiveResultAnimationType", FIELDS);
                foreach (bool isAuto in new[] { false, true })
                {
                    StartThroughLibraryRetry(directory, isAuto);
                    SoloLiveController controller = null;
                    yield return WaitFor(() =>
                    {
                        var panel = Object.FindFirstObjectByType<ResultPage>();
                        if (panel != null && panel.Current is PlayResult { Kind: PlayResultKind.LoadError } error)
                            Assert.Fail(error.Message);
                        controller = Object.FindFirstObjectByType<SoloLiveController>();
                        return controller != null && controller.JustPlayingState;
                    }, BOOT_TIMEOUT_SECONDS, "starting the chart with a skippable intro");

                    ((FreeLiveBootData)controller.BootData).CustomMusicScoreKey = null;
                    double ClockSeconds() => (long)clock.GetValue(controller) / 1000d;
                    var span = (LiveTimelineSpan)spanField.GetValue(controller);
                    Assert.That((bool)skipShown.GetValue(controller), Is.True);
                    introSkip.Invoke(controller, null);
                    Assert.That(ClockSeconds(), Is.EqualTo(span.FirstNoteSeconds - 2d).Within(0.002));
                    Assert.That((bool)skipShown.GetValue(controller), Is.False);

                    yield return WaitFor(() => (bool)skipShown.GetValue(controller), 6f, "showing the outro skip");
                    Assert.That(ClockSeconds(), Is.EqualTo(span.LastNoteSeconds + 1d).Within(0.12));
                    Assert.That((bool)pending.GetValue(controller), Is.True);
                    Assert.That(resultAnimation.Invoke(controller, null), Is.EqualTo(LiveResultAnimationType.Clear));
                    outroSkip.Invoke(controller, null);
                    Assert.That((bool)pending.GetValue(controller), Is.False, "the result effect starts immediately");
                    Assert.That((bool)skipShown.GetValue(controller), Is.False);

                    yield return WaitFor(() => SceneLoader.GetActiveScene().name == "Library"
                        && Object.FindFirstObjectByType<ResultPage>() != null,
                        BOOT_TIMEOUT_SECONDS, "opening the result panel");
                }
            }
            finally
            {
                settings.CustomMusicScoreMusicInfoDisplayMode = previousInfoMode;
                Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator ClipShowsSongInfoBeforeEachRoundAndFadesWhenLeavingFromPause()
        {
            yield return LibrarySceneBootsAndShowsThePage();
            var settings = OpenSekai.Shared.Settings.LiveSettingsStore.Shared.Load();
            int? previousInfoMode = settings.CustomMusicScoreMusicInfoDisplayMode;
            settings.CustomMusicScoreMusicInfoDisplayMode = LiveSettingData.MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE;
            try
            {
                var steps = new PracticeTemplate("clip", new[] { PracticeStep.Play(1f), PracticeStep.Play(0.5f) });
                var request = new PlayRequest(Path.GetFullPath("Tools/fixtures/baseline_tap"), false, Sekai.SceneManager.Scene.Library)
                {
                    Practice = LibraryModes.Clip(1d, 1.5d, steps)
                };
                var start = PlayService.Instance.StartAsync(request, CancellationToken.None).AsTask();
                yield return WaitFor(() => start.IsCompleted, BOOT_TIMEOUT_SECONDS, "starting the clip");
                Assert.That(start.Result.Started, Is.True, start.Result.Message);

                LiveFrontView front = null;
                yield return WaitFor(() =>
                {
                    front = Object.FindFirstObjectByType<LiveFrontView>();
                    return front != null && !front.IsIntroFinished && front.GetComponentInChildren<MusicInfoView>() != null;
                }, BOOT_TIMEOUT_SECONDS, "showing song info before the first pass");
                yield return WaitFor(() => Object.FindFirstObjectByType<ClipPassOverlay>() != null, BOOT_TIMEOUT_SECONDS, "starting the first round");
                var judgeLane = front.GetComponentsInChildren<SpriteRenderer>(true).Single(sprite => sprite.name == "JudgeLane");
                var lifeView = front.GetComponentInChildren<LifeView>();
                var pauseButton = (SpriteRenderer)typeof(LifeView).GetField("pauseButton", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(lifeView);
                bool Visible(SpriteRenderer sprite) => sprite.enabled && sprite.gameObject.activeInHierarchy && sprite.color.a > 0.5f;
                bool HudVisible() => Visible(judgeLane) && Visible(pauseButton);
                var overlay = Object.FindFirstObjectByType<ClipPassOverlay>();
                var cover = overlay.GetComponent<CanvasGroup>();
                var countdown = front.GetComponentInChildren<CountdownView>(true).transform;
                bool CountdownVisible() => countdown.Cast<Transform>().Any(digit => digit.gameObject.activeInHierarchy);
                yield return WaitFor(() => cover.alpha > 0f && cover.alpha < 1f && HudVisible(), 3f, "revealing the chart and HUD together");
                Assert.That(CountdownVisible(), Is.False);
                Assert.That(overlay.GetComponentInChildren<TextMeshProUGUI>().text, Is.Empty);
                yield return WaitFor(() => cover.alpha == 0f, 4f, "starting the first pass after the opening reveal");
                Assert.That(CountdownVisible(), Is.False);
                var rateLabel = overlay.transform.Find("Rate").GetComponent<TextMeshProUGUI>();
                yield return WaitFor(() => cover.alpha > 0f && cover.alpha < 1f, BOOT_TIMEOUT_SECONDS, "covering the end of the pass");
                Assert.That(rateLabel.text, Is.EqualTo("1x"), "the cover comes in on the rate just played");
                yield return WaitFor(() => cover.alpha == 1f && rateLabel.text == "0.5x", 2f, "taking the next rate under the cover");
                Assert.That(CountdownVisible(), Is.False);
                yield return WaitFor(() => cover.alpha > 0f && cover.alpha < 1f, 2f, "revealing the next pass");
                Assert.That(CountdownVisible(), Is.False);
                yield return WaitFor(() => cover.alpha == 0f, 4f, "starting the next pass with the cover gone");
                Assert.That(CountdownVisible(), Is.False);
                yield return WaitFor(() => !front.IsIntroFinished && front.GetComponentInChildren<MusicInfoView>() != null,
                    BOOT_TIMEOUT_SECONDS, "reopening song info after the last pass");
                yield return WaitFor(() => Object.FindFirstObjectByType<ClipPassOverlay>() != null, BOOT_TIMEOUT_SECONDS, "starting the next round");
                var nextCover = Object.FindFirstObjectByType<ClipPassOverlay>().GetComponent<CanvasGroup>();
                yield return WaitFor(() => nextCover.alpha > 0f && nextCover.alpha < 1f && HudVisible(), 3f, "revealing the chart and HUD again after retry");
                yield return WaitFor(() => nextCover.alpha == 0f, 4f, "starting the retry after its reveal");
                Assert.That(CountdownVisible(), Is.False);

                Object.FindFirstObjectByType<SoloLiveController>().Pause();
                var pause = Object.FindFirstObjectByType<LivePausePanel>();
                var quit = pause.GetComponentsInChildren<Button>().Single(button => button.name == "Quit");
                quit.onClick.Invoke();
                quit.onClick.Invoke();
                var fade = (SpriteRenderer)typeof(LiveFrontView).GetField("fade", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(front);
                yield return WaitFor(() => fade.enabled && fade.color.a > 0f && fade.color.a < 1f, 2f, "fading the live before returning");
                yield return WaitFor(() => SceneLoader.GetActiveScene().name == "Library", BOOT_TIMEOUT_SECONDS, "returning to the library");
            }
            finally { settings.CustomMusicScoreMusicInfoDisplayMode = previousInfoMode; }
        }

        private static void StartThroughLibraryRetry(string directory, bool isAuto = true)
        {
            var library = Object.FindFirstObjectByType<LibraryScreen>();
            library.ShowResult(PlayResult.FromLoadError("Playback test", isAuto, directory, "Retry smoke setup"));
            var panel = Object.FindFirstObjectByType<ResultPage>();
            Assert.That(panel, Is.Not.Null, "the library should display the result page");
            var retry = panel.GetComponentsInChildren<Button>(true).SingleOrDefault(button => button.name == "Retry");
            Assert.That(retry, Is.Not.Null, "the result page should wire its retry button");
            retry.onClick.Invoke();
        }

        private static void WriteShortLegacyPackage(string directory, string id, int tickOffset = 0, bool chord = false)
        {
            var manifest = new SongPackageManifest
            {
                formatVersion = 1,
                id = id,
                title = "Short playback test",
                scoreFileName = "score.json",
                audioFileName = "audio.wav",
                playLevel = 1
            };
            var package = new SongPackage(directory, manifest);
            File.WriteAllText(package.ManifestPath, Newtonsoft.Json.JsonConvert.SerializeObject(manifest));
            var chart = new ChartDocument { MusicScoreTicksMax = 2880 };
            chart.MusicScoreEventDataList.Add(new ChartEvent { id = 1, eventType = ChartEventType.BPM, changeValue = 120 });
            chart.NoteList.Add(new ChartNote(1, 480 + tickOffset, 4, 6, NoteCategory.Normal));
            chart.NoteList.Add(new ChartNote(2, 1440, 5, 7, NoteCategory.Normal));
            if (chord)
            {
                chart.NoteList.Add(new ChartNote(3, 480, 0, 2, NoteCategory.Normal));
                chart.NoteList.Add(new ChartNote(4, 480, 8, 10, NoteCategory.Normal));
            }
            OpenSekai.Infrastructure.Charts.ChartFileReader.Write(package, chart);
            WriteTimingWave(package.AudioPath);
        }

        private static void WriteShortNextRushMistakePackage(string directory, string id)
        {
            File.WriteAllText(Path.Combine(directory, "manifest.json"),
                "{\"formatVersion\":1,\"id\":\"" + id + "\",\"chartFormat\":\"next-rush\",\"playLevel\":1,\"title\":\"Short mistake test\",\"scoreFileName\":\"level-data.json\",\"audioFileName\":\"audio.wav\"}");
            // A two-note legacy chart can never settle as Completed when both notes time out: every
            // miss drains 500 life (the per-note cap), so the gauge empties exactly as the second tap
            // misses. NextRush lets the fixture declare enough starting life for the run to finish.
            File.WriteAllText(Path.Combine(directory, "level-data.json"), @"{
                ""bgmOffset"": 0.51,
                ""entities"": [
                    { ""archetype"": ""Initialization"", ""data"": [{ ""name"": ""initialLife"", ""value"": 100000 }] },
                    { ""archetype"": ""#BPM_CHANGE"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 0 }, { ""name"": ""#BPM"", ""value"": 120 }] },
                    { ""archetype"": ""NormalTapNote"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 1 }, { ""name"": ""lane"", ""value"": 0 }, { ""name"": ""size"", ""value"": 1 }] },
                    { ""archetype"": ""NormalTapNote"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 3 }, { ""name"": ""lane"", ""value"": 0 }, { ""name"": ""size"", ""value"": 1 }] }
                ]
            }");
            WriteTimingWave(Path.Combine(directory, "audio.wav"));
        }

        private static void WriteNextRushTimingPackage(string directory)
        {
            File.WriteAllText(Path.Combine(directory, "manifest.json"),
                "{\"formatVersion\":1,\"id\":\"next-rush-p1-" + System.Guid.NewGuid().ToString("N") +
                "\",\"chartFormat\":\"next-rush\",\"playLevel\":33,\"title\":\"Native timing test\",\"scoreFileName\":\"level-data.json\",\"audioFileName\":\"audio.wav\"}");
            File.WriteAllText(Path.Combine(directory, "level-data.json"), @"{
                ""bgmOffset"": 0.51,
                ""entities"": [
                    { ""archetype"": ""Initialization"", ""data"": [{ ""name"": ""initialLife"", ""value"": 325 }] },
                    { ""archetype"": ""#BPM_CHANGE"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 0 }, { ""name"": ""#BPM"", ""value"": 120 }] },
                    { ""archetype"": ""NormalHeadTapNote"", ""name"": ""head"", ""data"": [{ ""name"": ""#BEAT"", ""value"": -2 }, { ""name"": ""lane"", ""value"": 0 }, { ""name"": ""size"", ""value"": 1 }, { ""name"": ""next"", ""ref"": ""anchor"" }, { ""name"": ""connectorEase"", ""value"": 2 }] },
                    { ""archetype"": ""AnchorNote"", ""name"": ""separator"", ""data"": [{ ""name"": ""#BEAT"", ""value"": -1.5 }, { ""name"": ""isAttached"", ""value"": 1 }, { ""name"": ""isSeparator"", ""value"": 1 }, { ""name"": ""attachHead"", ""ref"": ""head"" }, { ""name"": ""attachTail"", ""ref"": ""anchor"" }, { ""name"": ""activeHead"", ""ref"": ""head"" }] },
                    { ""archetype"": ""AnchorNote"", ""name"": ""anchor"", ""data"": [{ ""name"": ""#BEAT"", ""value"": -1 }, { ""name"": ""lane"", ""value"": 2 }, { ""name"": ""size"", ""value"": 1 }, { ""name"": ""activeHead"", ""ref"": ""head"" }] },
                    { ""archetype"": ""Connector"", ""data"": [{ ""name"": ""head"", ""ref"": ""head"" }, { ""name"": ""tail"", ""ref"": ""separator"" }, { ""name"": ""segmentHead"", ""ref"": ""head"" }, { ""name"": ""segmentTail"", ""ref"": ""separator"" }, { ""name"": ""activeHead"", ""ref"": ""head"" }, { ""name"": ""activeTail"", ""ref"": ""anchor"" }] },
                    { ""archetype"": ""Connector"", ""data"": [{ ""name"": ""head"", ""ref"": ""separator"" }, { ""name"": ""tail"", ""ref"": ""anchor"" }, { ""name"": ""segmentHead"", ""ref"": ""separator"" }, { ""name"": ""segmentTail"", ""ref"": ""anchor"" }, { ""name"": ""activeHead"", ""ref"": ""head"" }, { ""name"": ""activeTail"", ""ref"": ""anchor"" }] },
                    { ""archetype"": ""AnchorNote"", ""name"": ""guideStart"", ""data"": [{ ""name"": ""#BEAT"", ""value"": -1 }, { ""name"": ""lane"", ""value"": -2 }, { ""name"": ""size"", ""value"": 1 }, { ""name"": ""segmentKind"", ""value"": 103 }, { ""name"": ""segmentAlpha"", ""value"": 0 }, { ""name"": ""segmentLayer"", ""value"": 3 }, { ""name"": ""segmentPresentation"", ""value"": 1 }] },
                    { ""archetype"": ""AnchorNote"", ""name"": ""guideEnd"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 1 }, { ""name"": ""lane"", ""value"": -4 }, { ""name"": ""size"", ""value"": 1 }] },
                    { ""archetype"": ""Connector"", ""data"": [{ ""name"": ""head"", ""ref"": ""guideStart"" }, { ""name"": ""tail"", ""ref"": ""guideEnd"" }, { ""name"": ""segmentHead"", ""ref"": ""guideStart"" }, { ""name"": ""segmentTail"", ""ref"": ""guideEnd"" }] },
                    { ""archetype"": ""NormalTapNote"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 1.98 }, { ""name"": ""lane"", ""value"": 0 }, { ""name"": ""size"", ""value"": 1 }] },
                    { ""archetype"": ""NormalTapNote"", ""data"": [{ ""name"": ""#BEAT"", ""value"": 8 }, { ""name"": ""lane"", ""value"": 0 }, { ""name"": ""size"", ""value"": 1 }] }
                ]
            }");

            WriteTimingWave(Path.Combine(directory, "audio.wav"));
        }

        private static void WriteTimingWave(string path)
        {
            const int SAMPLE_RATE = 16000;
            const int SAMPLES = 4 * SAMPLE_RATE;
            using var wav = new BinaryWriter(File.Create(path));
            void Header(string value) => wav.Write(System.Text.Encoding.ASCII.GetBytes(value));
            Header("RIFF");
            wav.Write(36 + 2 * SAMPLES);
            Header("WAVEfmt ");
            wav.Write(16);
            wav.Write((short)1);
            wav.Write((short)1);
            wav.Write(SAMPLE_RATE);
            wav.Write(2 * SAMPLE_RATE);
            wav.Write((short)2);
            wav.Write((short)16);
            Header("data");
            wav.Write(2 * SAMPLES);
            for (int n = 0; n < SAMPLES; n++)
            {
                // Audible between 0.5 s and 3 s, with an impulse at 1.5 s.
                short sample = n == 3 * SAMPLE_RATE / 2 ? (short)12000
                    : n >= SAMPLE_RATE / 2 && n < 3 * SAMPLE_RATE ? (short)(n % 16 < 8 ? 2000 : -2000)
                    : (short)0;
                wav.Write(sample);
            }
        }

        [UnityTest]
        public IEnumerator ShippedWavePackRegistersEveryManifestCue()
        {
            var sound = new SoundManager();
            bool loaded = false;
            sound.LoadExternalSoundPack(() => loaded = true);
            yield return WaitFor(() => loaded, BOOT_TIMEOUT_SECONDS, "loading the built-in WAV manifest");

            string manifest = Path.Combine(Application.streamingAssetsPath, "sound", "manifest.csv");
            var bundles = File.ReadLines(manifest).Skip(1)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => line.Trim().Split(','))
                .GroupBy(row => row[0].Trim(), row => row[1].Trim());

            foreach (var bundle in bundles)
            {
                Assert.That(sound.IsLoadedSoundBundle(bundle.Key), Is.True, bundle.Key);
                var cues = sound.GetCueInfos(bundle.Key);
                Assert.That(cues.Select(cue => cue.name), Is.EquivalentTo(bundle), bundle.Key);
                Assert.That(cues.All(cue => cue.length > 0), Is.True, bundle.Key);
            }

            uint playback = sound.PlaySE("se_live_clear");
            Assert.That(playback, Is.Not.Zero, "the result cue can start playback");
            sound.StopSE(playback);

            // The transition into a live used to warn "SE_AREA_TRANSITION_SEKAI is not registered."
            // on device: the cue was referenced by LiveTransitioner but never shipped.
            uint transition = sound.PlaySE("SE_AREA_TRANSITION_SEKAI");
            Assert.That(transition, Is.Not.Zero, "the live transition cue can start playback");
            sound.StopSE(transition);

            const string MISSING = "__opensekai_missing_sound_fixture__";
            Assert.That(sound.ExistsCueName(MISSING), Is.False);
            string message = MISSING + " is not registered.";
            int warningCount = 0;
            void CountMissingCueWarning(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && condition == message)
                    warningCount++;
            }

            Application.logMessageReceived += CountMissingCueWarning;
            try
            {
                LogAssert.Expect(LogType.Warning, message);
                Assert.That(sound.PlaySE(MISSING), Is.Zero);
                Assert.That(sound.PlaySE(MISSING), Is.Zero);
                Assert.That(warningCount, Is.EqualTo(1));
            }
            finally
            {
                Application.logMessageReceived -= CountMissingCueWarning;
            }
        }

        private static IEnumerator WaitFor(System.Func<bool> condition, float timeout, string stage)
        {
            float deadline = Time.realtimeSinceStartup + timeout;
            while (!condition() && Time.realtimeSinceStartup < deadline)
                yield return null;

            Assert.That(condition(), Is.True,
                $"Timed out {stage}. Active scene: {SceneLoader.GetActiveScene().name}");
        }
    }
}
