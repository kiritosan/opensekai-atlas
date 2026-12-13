using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.App.Playback;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Settings;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed class HomeCompanionPanel : IDisposable
    {
        private const string KEY = "atlas.companion.v1";
        private static readonly string[] _events = { "见面", "点击", "训练", "纪念" };
        private static readonly string[] _poses = { "待机", "庆祝", "断连", "担心", "通关", "全连", "完美", "失败", "问候", "指导", "纪念" };
        private static readonly string[] _voices = { "静音", "鼓励一", "鼓励二", "安慰", "问候", "指导", "纪念" };
        private static readonly string[] _quality = { "自动", "高清", "轻量" };
        private readonly LibraryModal _modal;
        private readonly Transform _parent;
        private CompanionAlbum _album;
        private string _identity;
        private readonly RawImage _screen, _dock;
        private readonly TextMeshProUGUI _pin, _fps;
        private CompanionPerformance _performance;
        private bool _light, _reduced;
        private readonly TextMeshProUGUI _dialogue, _status, _event, _pose, _voice, _tier, _slot, _memories;
        private readonly TMP_InputField _line;
        private CompanionPreferences _preferences;
        private MaterialPackStore _store;
        private CompanionStage _stage;
        private CancellationTokenSource _load;
        private int _index, _number = 1;
        private bool _confirm;
        private CompanionBook _book;
        private CompanionBond _bond;
        private CompanionPreset Slot => _book.Slots[_number - 1];

        internal static void Migrate()
        {
            try
            {
                var store = PlayerProfileStore.Local;
                if (store.HasCompanions) return;
                var book = new CompanionBook();
                T Read<T>(string key) where T : class
                {
                    try { return JsonConvert.DeserializeObject<T>(PlayerPrefs.GetString(key)); }
                    catch (JsonException) { return null; }
                }
                var prefs = Read<CompanionPreferences>(KEY);
                if (prefs?.Valid == true) book.Preferences = prefs;
                for (int i = 0; i < 3; i++)
                {
                    var slot = Read<CompanionPreset>(KEY + ".slot." + (i + 1));
                    if (slot?.Preferences?.Valid == true && slot.Packs != null) book.Slots[i] = slot;
                }
                var log = TrainingJournal.Progress;
                if (log.Sessions + log.Masteries > 0)
                    book.Bonds[CompanionBook.DEFAULT] = new CompanionBond { Sessions = log.Sessions, Masteries = log.Masteries,
                        First = log.FirstSession, Perfect = log.FirstPerfect, Mastery = log.FirstMastery };
                if (book.Bonds.Count > 0 || book.Preferences != null || Array.Exists(book.Slots, slot => slot != null))
                    store.SaveCompanions(book);
            }
            catch (Exception error) { Debug.LogWarning("[Companion] " + error.Message); }
        }
        private CompanionPreferences.Interaction Current => _preferences.Events[_index];
        internal bool IsOpen => _modal.IsOpen;

        internal HomeCompanionPanel(Transform parent, RawImage dock)
        {
            _parent = parent;
            _dock = dock;
            var root = LibraryUi.CreateRect("CompanionRoom", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(1120, 636), "伙伴", Close, withSubtitle: true);
            var portrait = Button("Talk", "点击互动", 0, 0, 360, () => Play(1), 360);
            _screen = LibraryUi.CreateRect("Portrait", portrait.transform).gameObject.AddComponent<RawImage>();
            LibraryUi.Stretch(_screen.rectTransform);
            _screen.raycastTarget = false;
            _screen.enabled = false;
            _screen.transform.SetAsFirstSibling();
            LibraryWidgets.TopStrip(portrait.rectTransform, 0, 0, 314, 40);
            _memories = Label("Memories", 0, 365, 360, 88, 18);
            _dialogue = Label("Dialogue", 390, 0, 650, 64, 23);
            Button("Training", "训练建议", 390, 72, 204, () => Play(2));
            Button("Milestone", "相册 · 周报", 610, 72, 204, () =>
            {
                Play(3);
                (_album ??= new CompanionAlbum(_parent)).Open(_book, _identity);
            });
            _tier = Button("Tier", "", 830, 72, 210, () =>
            {
                _preferences.Quality = (_preferences.Quality + 1) % 3;
                Save();
                Reload();
            });
            _event = Button("Event", "", 390, 140, 204, () =>
            {
                _index = (_index + 1) % 4;
                Refresh();
                Play(_index);
            });
            _pose = Button("Pose", "", 610, 140, 204, () =>
            {
                Current.Pose = (LiveCompanionPose)(((int)Current.Pose + 1) % _poses.Length);
                Save();
                Play(_index);
            });
            _voice = Button("Voice", "", 830, 140, 210, () =>
            {
                Current.Voice = (Current.Voice + 1) % _voices.Length;
                Save();
                Play(_index);
            });
            _line = LibraryWidgets.TextField("CustomLine", _modal.Body, 54, "自定义台词，留空恢复默认");
            _line.characterLimit = 30;
            _line.richText = false;
            LibraryWidgets.TopStrip(_line.GetComponent<RectTransform>(), 390, 0, 208, 54);
            _line.onEndEdit.AddListener(text =>
            {
                Current.Line = text.Trim();
                Save();
                Play(_index);
            });
            _slot = Button("Slot", "", 390, 276, 204, () => { _number = _number % 3 + 1; Refresh(); });
            Button("Save", "保存预设", 610, 276, 204, SavePreset);
            Button("Apply", "应用为混搭", 830, 276, 210, ApplyPreset);
            _status = Label("Status", 390, 340, 650, 66, 20);
            _pin = Button("Pin", "", 390, 405, 204, () =>
            {
                _preferences.Pinned = !_preferences.Pinned;
                Save();
                _status.text = _preferences.Pinned ? "关闭面板后可在首页顶部看到伙伴" : "关闭面板后隐藏伙伴";
            }, 48);
            _fps = Label("Performance", 610, 405, 430, 48, 19);
            _modal.Close();
        }

        private TextMeshProUGUI Label(string id, float x, float y, float width, float height, int size)
        {
            var label = LibraryWidgets.Label(id, _modal.Body, "", size, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.Place(label.rectTransform, Vector2.up, Vector2.up, new Vector2(x, -y), new Vector2(width, height));
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.enableAutoSizing = true;
            label.fontSizeMax = size;
            label.fontSizeMin = 15;
            return label;
        }

        private TextMeshProUGUI Button(string id, string title, float x, float y, float width,
            UnityEngine.Events.UnityAction onClick, float height = 54)
        {
            var button = LibraryWidgets.PillButton(id, _modal.Body, title, onClick, width, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 21);
            LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                new Vector2(x, -y), new Vector2(width, height));
            return button.GetComponentInChildren<TextMeshProUGUI>();
        }

        internal void ShowResident(CompanionBook book)
        {
            if (_load != null) return;
            _book = book;
            _preferences = book.Preferences;
            ShowBond(CompanionBook.DEFAULT);
            Reload();
        }

        internal void Open()
        {
            _book = PlayerProfileStore.Local.ReadCompanions();
            _preferences = _book.Preferences ?? new CompanionPreferences();
            _index = 0;
            _modal.Open();
            Refresh();
            if (_stage != null)
            {
                _stage.Present(_screen);
                Play(0);
                return;
            }
            ShowBond(CompanionBook.DEFAULT);
            Reload();
        }

        private void ShowBond(string key)
        {
            _identity = key;
            _bond = _book.Bonds.TryGetValue(key, out var bond) ? bond : new CompanionBond();
            int xp = _bond.Experience;
            _modal.Subtitle.richText = false;
            _modal.Subtitle.text = $"{_bond.Title}  ·  {key}  ·  Lv.{1 + xp / 10}  ·  {xp % 10} / 10    演奏 {_bond.Sessions} 局  ·  掌握 {_bond.Masteries} 次";
            string Date(DateTime date) => date == default ? "待解锁" : date.ToString("yyyy-MM-dd");
            _memories.text = $"首次同行    {Date(_bond.First)}\n首次掌握    {Date(_bond.Mastery)}\n首次 AP      {Date(_bond.Perfect)}";
        }

        private void Play(int index)
        {
            var action = _preferences.Events[index];
            var log = TrainingJournal.Progress;
            string feedback = index == 2 ? CompanionPreferences.Feedback(log, AtlasFootprintView.GameToday) : "";
            string line = index switch
            {
                0 => _book.Greeting(_bond, AtlasFootprintView.GameToday),
                1 => "我在听。再点一下，或者看看训练建议吧。",
                2 => feedback,
                _ => _bond.First == default ? "一起完成第一局，解锁同行纪念吧。" :
                    $"从 {_bond.First:yyyy-MM-dd} 开始，我们已经一起完成 {_bond.Sessions} 局啦！"
            };
            _dialogue.text = string.IsNullOrWhiteSpace(action.Line) ? line : action.Line + (index == 2 ? "  " + feedback : "");
            _stage?.React(action.Pose, IsOpen ? action.Voice : 0);
        }

        private void Refresh()
        {
            _confirm = false;
            _pin.text = _preferences.Pinned ? "首页常驻 · 开" : "首页常驻 · 关";
            _event.text = "事件 · " + _events[_index];
            _pose.text = "动作 · " + _poses[(int)Current.Pose];
            _voice.text = "语音 · " + _voices[Current.Voice];
            _tier.text = "画质 · " + _quality[_preferences.Quality];
            _slot.text = "预设 " + _number + (Slot != null ? " · 已存" : " · 空");
            _line.SetTextWithoutNotify(Current.Line ?? "");
        }

        private void Save()
        {
            _book.Preferences = _preferences;
            PlayerProfileStore.Local.SaveCompanions(_book);
            Refresh();
        }

        private void SavePreset()
        {
            if (_store == null) { _status.text = "资源库尚未就绪"; return; }
            if (Slot != null && !_confirm)
            {
                _confirm = true;
                _status.text = $"再次保存将覆盖预设 {_number}";
                return;
            }
            var snapshot = CompanionPreset.Capture(_store.List().ActiveConfiguration(), _preferences, LiveSettingsStore.Shared.Load());
            _book.Slots[_number - 1] = JsonConvert.DeserializeObject<CompanionPreset>(JsonConvert.SerializeObject(snapshot));
            Save();
            _status.text = $"已保存预设 {_number}";
        }

        private void ApplyPreset()
        {
            _confirm = false;
            if (_store == null || Slot == null) { _status.text = "请先保存预设并等待资源库就绪"; return; }
            try
            {
                var snapshot = JsonConvert.DeserializeObject<CompanionPreset>(JsonConvert.SerializeObject(Slot));
                if (snapshot?.Packs == null || snapshot.Preferences?.Valid != true) { _status.text = "预设损坏"; return; }
                _store.SaveConfiguration(snapshot.Packs, _store.List().Revision);
                var live = LiveSettingsStore.Shared.Load();
                snapshot.Apply(live);
                _preferences = snapshot.Preferences;
                Save();
                bool saved = LiveSettingsStore.Shared.Save(live);
                Reload(saved ? $"已应用预设 {_number}" : "混搭已应用，陪伴设置未能写入磁盘");
            }
            catch (Exception error) { _status.text = "应用失败 · " + error.Message; }
        }

        private void Reload(string message = "")
        {
            Release();
            _load = new CancellationTokenSource();
            _fps.text = "等待采样";
            _status.text = "正在准备伙伴…";
            Play(0);
            Load(_load.Token, message).Forget();
        }

        private async UniTaskVoid Load(CancellationToken token, string message)
        {
            CompanionStage pending = null;
            try
            {
                await UniTask.NextFrame(cancellationToken: token);
                var store = await MaterialPackStore.OpenSharedAsync();
                token.ThrowIfCancellationRequested();
                _store = store;
                var source = store.Bind(store.List().ActiveConfiguration());
                ShowBond(CompanionBook.Identity(source));
                Play(0);
                bool light = (_preferences.Quality == 0 && _reduced) || _preferences.Light(SystemInfo.systemMemorySize, SystemInfo.processorCount);
                for (;;)
                {
                    pending = new CompanionStage();
                    bool ready;
                    try { ready = await pending.Load(source, IsOpen ? _screen : _dock, light, token); }
                    catch (Exception error) when (!light && !token.IsCancellationRequested)
                    {
                        Debug.LogWarning("[Home] 伙伴高清预览失败，改用姿态图 · " + error.Message);
                        ready = false;
                    }
                    if (ready)
                    {
                        token.ThrowIfCancellationRequested();
                        _stage = pending;
                        _stage.Present(IsOpen ? _screen : _dock);
                        _performance = new CompanionPerformance();
                        _light = light;
                        pending = null;
                        _status.text = message + (light ? "  轻量 · 姿态图" : "  高清 · 跟随陪伴设置");
                        Play(0);
                        return;
                    }
                    token.ThrowIfCancellationRequested();
                    if (light) break;
                    pending.Dispose();
                    pending = null;
                    light = true;
                }
                _status.text = message + "  未找到可用形象。请启用带伙伴姿态图的资源包，或尝试高清模式。";
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested) _status.text = message + "  伙伴加载失败 · " + error.Message;
            }
            finally { pending?.Dispose(); }
        }

        internal void Tick()
        {
            if (_stage == null) return;
            _stage.Tick();
            if (!_performance.Observe(Time.unscaledDeltaTime, Application.targetFrameRate)) return;
            if (IsOpen) _fps.text = $"{(_light ? "轻量" : "高清")}  ·  {_performance.Fps:F1} FPS  ·  {1000 / _performance.Fps:F1} ms / 帧";
            if (!_performance.Reduced || _light || _preferences.Quality != 0) return;
            _reduced = true;
            Debug.Log("[Companion] 自动降级 · " + _performance.Fps.ToString("F1") + " FPS");
            Reload("帧率持续偏低，已切换轻量");
        }

        private void Release()
        {
            _load?.Cancel();
            _load?.Dispose();
            _load = null;
            _stage?.Dispose();
            _stage = null;
        }

        internal void Close()
        {
            if (_album?.IsOpen == true) { _album.Close(); return; }
            if (_preferences?.Pinned != true) { Hide(); return; }
            _modal.Close();
            _stage?.Present(_dock);
        }

        internal void Hide()
        {
            _album?.Close();
            Release();
            _modal.Close();
        }

        public void Dispose()
        {
            Release();
            _album?.Dispose();
            _modal.Dispose();
        }
    }
}
