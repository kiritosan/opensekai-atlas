using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using OpenSekai.App.Playback;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Settings;
using OpenSekai.Shared.Diagnostics;
using OpenSekai.MaterialPacks;
using Sekai;
using Sekai.Live;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class HomeCompanionPanel : IDisposable
    {
        private const string KEY = "atlas.companion.v1";
        private static readonly string[] _events = { "见面", "点击", "训练", "纪念", "上部", "中部", "下部",
            "待机一", "待机二", "休息提醒", "AP", "FC", "积分新高", "近全连", "通关", "失败", "连续失败",
            "凌晨", "早晨", "中午", "下午", "晚上", "深夜" };
        private readonly CompanionIdle _idle = new();
        private readonly System.Random _random = new();
        private readonly TextMeshProUGUI _idleToggle;
        private static readonly string[] _poses = { "待机", "庆祝", "断连", "担心", "通关", "全连", "完美", "失败", "问候", "指导", "纪念" };
        private static readonly string[] _voices = { "静音", "鼓励一", "鼓励二", "安慰", "问候", "指导", "纪念" };
        private static readonly string[] _quality = { "自动", "高质量", "轻量" };
        private readonly LibraryModal _modal;
        private readonly Transform _parent;
        private CompanionAlbum _album;
        private string _identity;
        private readonly RawImage _screen, _dock;
        private readonly TextMeshProUGUI _pin, _fps;
        private CompanionPerformance _performance;
        private bool _light, _reduced;
        private readonly TextMeshProUGUI _dialogue, _status, _event, _pose, _voice, _tier, _slot, _size, _alpha, _mirror, _zones;
        private readonly RectTransform _header, _field;
        private readonly Vector2 _original;
        private static readonly int[] _sizes = { 116, 180, 252, 328 };
        private readonly TMP_InputField _line;
        private readonly RectTransform[] _pages = new RectTransform[5];
        private readonly TextMeshProUGUI _debugEntry, _debugInfo;
        private bool _rehearsing;
        private float _debugAt;
        private int _debugStage;
        private string _previousEvent, _lastEvent, _lastCue;
        private readonly TextMeshProUGUI[] _tabs = new TextMeshProUGUI[4];
        private readonly TextMeshProUGUI _limit, _schedule, _scope, _interval;
        private static readonly string[] _scheduleNames = { "关闭", "每日", "按时段", "按局数" };
        private static readonly string[] _scopeNames = { "同系列", "全部收藏", "自选池" };
        private CompanionOptions _options;

        private void SelectPage(int selected)
        {
            _confirm = false;
            bool leaving = _rehearsing && selected != 4;
            _rehearsing = selected == 4;
            if (leaving) Reload();
            for (int i = 0; i < _pages.Length; ++i)
            {
                _pages[i].gameObject.SetActive(selected == i);
                if (i >= _tabs.Length) continue;
                _tabs[i].fontStyle = selected == i ? FontStyles.Bold | FontStyles.Underline : FontStyles.Normal;
            }
        }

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
        private CompanionEventPanel _editor;
        private CompanionScript _script;
        private readonly CompanionPicker _picker = new();
        private int _variant;
        private string EventName(int index) => index < _events.Length ? _events[index] :
            _script != null && index - _events.Length < _script.Names.Length ? _script.Names[index - _events.Length] : "自定义";

        private CompanionPreferences.Interaction Current => _preferences.Options(_index, _script)[_variant];

        private int Hit(Vector2 uv)
        {
            if (!_preferences.Zoned || _stage == null || _script?.Regions.Length is not > 0)
                return _preferences.EventAt(uv.y);
            if (_preferences.Mirrored) uv.x = 1 - uv.x;
            var point = _stage.Point(uv);
            return _script.Hit(point.x, point.y);
        }

        private void Select(int index, int variant, bool preview)
        {
            _index = index;
            _variant = variant;
            if (!preview) Save();
            else
            {
                Refresh();
                Play(index, preview: true);
            }
        }

        internal bool IsOpen => _modal.IsOpen;

        internal HomeCompanionPanel(Transform parent, RawImage dock)
        {
            _parent = parent;
            _dock = dock;
            _header = (RectTransform)dock.transform.parent;
            _original = dock.rectTransform.anchoredPosition;
            _field = LibraryUi.CreateRect("CompanionBounds", _header.parent);
            LibraryWidgets.Inset(_field, 14, HomeTheme.Layout.FOOTER_HEIGHT, 14, HomeTheme.Layout.HEADER_HEIGHT);
            var touch = dock.gameObject.AddComponent<CompanionTouch>();
            touch.Tap = y => Open(Hit(y));
            touch.Move = MoveDock;
            touch.Save = () =>
            {
                if (!IsOpen && _preferences.Pinned) Save();
            };
            var root = LibraryUi.CreateRect("CompanionRoom", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(1120, 636), "伙伴中心", Close, withSubtitle: true);
            string[] names = { "我的伙伴", "语音互动", "外观布局", "显示性能" };
            for (int i = 0; i < names.Length; ++i)
            {
                int page = i;
                _pages[i] = LibraryUi.CreateRect("Section" + i, _modal.Body);
                LibraryUi.Stretch(_pages[i]);
                _tabs[i] = Button("Tab" + i, names[i], 390 + i * 165, 0, 155, () => SelectPage(page));
            }
            _pages[4] = LibraryUi.CreateRect("Rehearsal", _modal.Body);
            LibraryUi.Stretch(_pages[4]);
            SelectPage(0);
            var portrait = Button("Talk", "点击互动", 0, 0, 360, () => Play(1), 360);
            _screen = LibraryUi.CreateRect("Portrait", portrait.transform.parent).gameObject.AddComponent<RawImage>();
            LibraryUi.Stretch(_screen.rectTransform);
            _screen.raycastTarget = true;
            _screen.gameObject.AddComponent<CompanionTouch>().Tap = y => Play(Hit(y));
            _screen.enabled = false;
            _screen.transform.SetAsFirstSibling();
            LibraryWidgets.TopStrip(portrait.rectTransform, 0, 0, 314, 40);
            _size = Button("Size", "", 390, 150, 204, () =>
            {
                _preferences.Size = (_preferences.Size + 1) % _sizes.Length;
                _preferences.FreePosition = true;
                Save();
            }, page: 2);
            _alpha = Button("Alpha", "", 610, 150, 204, () =>
            {
                _preferences.Transparency = (_preferences.Transparency + 1) % 4;
                Save();
            }, page: 2);
            _mirror = Button("Mirror", "", 830, 150, 204, () => { _preferences.Mirrored = !_preferences.Mirrored; Save(); }, page: 2);
            _zones = Button("Zones", "", 390, 294, 204, () =>
            {
                _preferences.Zoned = !_preferences.Zoned;
                if (!_preferences.Zoned && _index is >= 4 and < 7) { _index = 1; _variant = 0; }
                Save();
                _status.text = _preferences.Zoned ? "在事件中选择上部、中部或下部，分别设置动作、语音和台词。" : "已恢复整幅点击";
            }, page: 1);
            Button("LibraryVoice", "语音库", 830, 294, 204, OpenVoices, page: 1);
            Button("Reset", "重置首页布局", 390, 222, 204, () => { _preferences.ResetLayout(); Save(); }, page: 2);
            _dialogue = Label("Dialogue", 390, 64, 650, 74, 23);
            Button("Training", "训练建议", 610, 150, 204, () => Play(2), page: 0);
            Button("Milestone", "成长 · 相册", 184, 378, 176, () =>
            {
                Play(3);
                (_album ??= new CompanionAlbum(_parent)).Open(_book, _book.Profile(_identity));
            });
            _tier = Button("Tier", "", 390, 150, 204, () =>
            {
                var live = LiveSettingsStore.Shared.Load();
                live.CompanionDisplay = (LiveSettingData.CompanionDisplayType)(((int)live.CompanionDisplay + 1) % 3);
                LiveSettingsStore.Shared.Save(live);
                Refresh();
                Reload();
            }, page: 3);
            _event = Button("Event", "", 390, 150, 204, () =>
            {
                (_editor ??= new CompanionEventPanel(_parent, EventName, Select)).Open(_preferences, _script, _index, _variant);
            }, page: 1);
            _pose = Button("Pose", "", 610, 150, 204, () =>
            {
                _preferences.Edit(_index, _script)[_variant].Pose = (LiveCompanionPose)(((int)Current.Pose + 1) % _poses.Length);
                Save();
                Play(_index, preview: true);
            }, page: 1);
            _voice = Button("Voice", "", 830, 150, 204, () =>
            {
                var option = _preferences.Edit(_index, _script)[_variant];
                option.Voice = option.Clip != null ? 0 : (option.Voice + 1) % _voices.Length;
                option.Clip = null;
                Save();
                Play(_index, preview: true);
            }, page: 1);
            _line = LibraryWidgets.TextField("CustomLine", _pages[1], 54, "自定义台词，留空恢复默认");
            _line.characterLimit = 30;
            _line.richText = false;
            LibraryWidgets.TopStrip(_line.GetComponent<RectTransform>(), 390, 0, 222, 54);
            _line.onEndEdit.AddListener(text =>
            {
                if (text.Trim() == (Current.Line ?? "")) return;
                _preferences.Edit(_index, _script)[_variant].Line = text.Trim();
                Save();
                Play(_index, preview: true);
            });
            _slot = Button("Slot", "", 390, 222, 204, () => { _number = _number % 3 + 1; Refresh(); }, page: 0);
            Button("Save", "保存预设", 610, 222, 204, SavePreset, page: 0);
            Button("Apply", "应用为混搭", 830, 222, 204, ApplyPreset, page: 0);
            _status = Label("Status", 390, 371, 650, 78, 20);
            _status.richText = false;
            _pin = Button("Pin", "", 390, 150, 204, () =>
            {
                _preferences.Pinned = !_preferences.Pinned;
                Save();
                _status.text = _preferences.Pinned ? "关闭面板后可在首页顶部看到伙伴" : "关闭面板后隐藏伙伴";
            }, page: 0);
            _idleToggle = Button("Idle", "", 610, 294, 204, () =>
            {
                _preferences.IdleEnabled = !_preferences.IdleEnabled;
                Save();
                _status.text = "空闲 45、90 秒随机互动，3 分钟提醒休息。常驻语音可在场景设置中开启。";
            }, page: 1);
            _debugEntry = Button("Debug", "演出调试", 830, 294, 204, BeginRehearsal, page: 3);
            _debugInfo = Label("DebugInfo", 390, 307, 650, 58, 18);
            _debugInfo.richText = false;
            _debugInfo.transform.SetParent(_pages[4], false);
            string[] actions = { "上一阶段", "下一阶段", "重播本段", "从头推进", "50 连击", "断连", "低生命", "恢复 · 开曲",
                "普通通关", "全连", "全完美", "失败" };
            for (int i = 0; i < actions.Length; ++i)
            {
                int action = i;
                Button("Simulate" + i, actions[i], 390 + i % 4 * 165, 148 + i / 4 * 53, 154,
                    () => Rehearse(action, actions[action]), 45, 4);
            }
            _fps = Label("Performance", 390, 300, 410, 40, 17);
            _fps.transform.SetParent(_pages[3], false);
            _limit = Button("Limit", "", 610, 150, 204, () =>
            {
                _preferences.PreviewFps = _preferences.PreviewFps switch { 0 => 15, 15 => 30, 30 => 60, _ => 0 };
                if (_stage != null) _stage.FrameLimit = _preferences.PreviewFps;
                Save();
            }, page: 3);
            Button("Cache", "清理预览缓存", 830, 150, 204, () =>
            {
                CompanionMediaCache.Clear();
                _status.text = "已清空预览缓存，当前角色保持显示";
            }, page: 3);
            void Options() => (_options ??= new CompanionOptions(_parent, () => { Refresh(); Reload(); })).Open();
            Button("Layout", "调整局内布局", 610, 222, 424, Options, page: 2);
            Button("Scenes", "场景显示与语音", 390, 222, 644, Options, page: 3);
            void SaveRotation()
            {
                _book.Rotation.Reset(DateTime.Now);
                Save();
                _status.text = _book.Rotation.Mode == CompanionRotation.Schedule.Off ? "已关闭自动轮换" :
                    "下次到期返回首页时切换为混搭 · 在图鉴中加入自选池";
            }
            _schedule = Button("Schedule", "", 390, 294, 204, () =>
            {
                _book.Rotation.Mode = (CompanionRotation.Schedule)(((int)_book.Rotation.Mode + 1) % 4);
                SaveRotation();
            }, page: 0);
            _scope = Button("Scope", "", 610, 294, 204, () =>
            {
                _book.Rotation.Scope = (CompanionRotation.Selection)(((int)_book.Rotation.Scope + 1) % 3);
                SaveRotation();
            }, page: 0);
            _interval = Button("Interval", "", 830, 294, 204, () =>
            {
                _book.Rotation.Interval = _book.Rotation.Interval % 10 + 1;
                SaveRotation();
            }, page: 0);
            Button("Greeting", "打招呼", 830, 150, 204, () => Play(1), page: 0);
            Button("Wardrobe", "图鉴 · 换装", 0, 378, 176, OpenWardrobe, 48);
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
            UnityEngine.Events.UnityAction onClick, float height = 54, int page = -1)
        {
            var button = LibraryWidgets.PillButton(id, page < 0 ? _modal.Body : _pages[page], title, onClick, width, height,
                LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 21);
            LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                new Vector2(x, -y), new Vector2(width, height));
            return button.GetComponentInChildren<TextMeshProUGUI>();
        }

        private void MoveDock(Vector2 screen, Camera camera)
        {
            if (IsOpen || !_preferences.Pinned || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _field, screen, camera, out var local)) return;
            var bounds = _field.rect;
            float half = Mathf.Min(_sizes[_preferences.Size], Mathf.Min(bounds.width, bounds.height)) / 2;
            _preferences.X = Mathf.InverseLerp(bounds.xMin + half, bounds.xMax - half, local.x);
            _preferences.Y = Mathf.InverseLerp(bounds.yMin + half, bounds.yMax - half, local.y);
            _preferences.FreePosition = true;
            ApplyLayout();
        }

        private void ApplyLayout()
        {
            var rect = _dock.rectTransform;
            var prefs = _preferences;
            if (prefs.FreePosition)
            {
                if (rect.parent != _field) rect.SetParent(_field, false);
                var anchor = new Vector2(prefs.X, prefs.Y);
                var size = Mathf.Min(_sizes[prefs.Size], Mathf.Min(_field.rect.width, _field.rect.height));
                LibraryWidgets.Place(rect, anchor, anchor, Vector2.zero, Vector2.one * size);
            }
            else
            {
                if (rect.parent != _header) rect.SetParent(_header, false);
                var anchor = new Vector2(1, .5f);
                LibraryWidgets.Place(rect, anchor, anchor, _original, Vector2.one * _sizes[0]);
            }
            _dock.color = _screen.color = new Color(1, 1, 1, 1 - prefs.Transparency * .2f);
            _dock.uvRect = _screen.uvRect = prefs.Mirrored ? new Rect(1, 0, -1, 1) : new Rect(0, 0, 1, 1);
        }

        internal void ShowResident(CompanionBook book, string key)
        {
            if (_load != null) return;
            _book = book;
            _preferences = book.SettingsFor(key);
            ApplyLayout();
            ShowBond(key);
            Reload();
        }

        internal void Open(int interaction = 0)
        {
            _book = PlayerProfileStore.Local.ReadCompanions();
            if (_stage == null)
            {
                _store = MaterialPackStore.Shared;
                _identity = CompanionBook.Identity(_store.Bind(_store.List().ActiveConfiguration()));
            }
            _preferences = _book.SettingsFor(_identity);
            ShowBond(_identity);
            _index = _variant = 0;
            _modal.Open();
            Refresh();
            if (_stage != null)
            {
                _stage.Present(_screen);
                Play(interaction);
                return;
            }
            Reload();
        }

        private void ShowBond(string key)
        {
            _identity = key;
            _bond = _book.Bonds.TryGetValue(_book.Profile(key), out var bond) ? bond : new CompanionBond();
            int xp = _bond.Experience;
            _modal.Subtitle.richText = false;
            _modal.Subtitle.text = $"{_bond.Title}  ·  {key}  ·  Lv.{1 + xp / 10}  ·  {xp % 10} / 10    演奏 {_bond.Sessions} 局  ·  掌握 {_bond.Masteries} 次";
        }

        private CompanionQueue _queue = new();

        private void Play(int index, bool idle = false, bool preview = false)
        {
            if (!preview && index == 0)
                index = _preferences.GreetingEvent(DateTime.Now.Hour, _script,
                    _book.SpecialGreeting(_bond, AtlasFootprintView.GameToday) != null);
            int priority = idle ? 10 : index == 2 ? 50 : index == 0 || index is >= 17 and <= 22 ? 40 : 30;
            if (preview) _queue = new CompanionQueue();
            else if (!_queue.Request(index, priority, Time.unscaledTimeAsDouble)) return;
            var action = preview ? Current : _picker.Pick(_preferences, _script, index,
                identity: _identity, now: Time.unscaledTimeAsDouble);
            if (!idle) _idle.Advance(0, true, _random);
            string feedback = index == 2 ? CompanionPreferences.Feedback(TrainingJournal.Progress, AtlasFootprintView.GameToday) : "";
            string line = index switch
            {
                0 => _book.Greeting(_bond, AtlasFootprintView.GameToday, DateTime.Now.Hour),
                1 => "我在听。再点一下，或者看看训练建议吧。",
                2 => feedback,
                4 => "嗨，今天想从哪一首开始？",
                5 => "节奏不错！我们一起加油。",
                6 => "先活动一下手指，再挑战难点吧。",
                7 => "我还在这里，选好下一首了吗？",
                8 => "跟着节奏轻轻打两拍吧！",
                9 => "休息一下，活动活动手腕吧。",
                >= CompanionScript.CUSTOM_START => EventName(index),
                >= CompanionScript.TIME_START => CompanionBook.TimedGreeting(index switch
                {
                    17 => 0, 18 => 5, 19 => 11, 20 => 14, 21 => 18, _ => 22
                }),
                >= CompanionPreferences.RESULTS => ResultCompanion.Message(index).Line,
                _ => _bond.First == default ? "一起完成第一局，解锁同行纪念吧。" :
                    $"从 {_bond.First:yyyy-MM-dd} 开始，我们已经一起完成 {_bond.Sessions} 局啦！"
            };
            _dialogue.text = string.IsNullOrWhiteSpace(action.Line) ? line : action.Line + (index == 2 ? "  " + feedback : "");
            if (_stage == null) return;
            if (!IsOpen && !LiveSettingsStore.Shared.Load().CompanionHomeVoice) _stage.React(action.Pose, 0);
            else if (!_stage.PlayBank(_preferences.Voices, index, action.Pose, out var subtitle))
                _stage.ReactEvent(_preferences, index, action.Pose, action.Voice, action.Clip);
            else if (!string.IsNullOrWhiteSpace(subtitle)) _dialogue.text = subtitle;
        }

        private void BeginRehearsal()
        {
            if (!LiveTrace.Enabled || _stage == null) return;
            _queue = new CompanionQueue();
            _previousEvent = _lastEvent = _lastCue = null;
            _debugStage = -1;
            _debugAt = 0;
            _dialogue.text = "模拟事件仅影响预览。点上方任意分页退出并恢复配置。";
            SelectPage(4);
        }

        private void RecordEvent(string message)
        {
            _previousEvent = _lastEvent;
            _lastEvent = $"{Time.unscaledTime:F1}s  {message}";
            _status.text = _previousEvent + "\n" + _lastEvent;
            Debug.Log($"[Companion] {_identity} {_lastEvent} {_stage.MotionInfo}");
        }

        private void Rehearse(int action, string title)
        {
            if (!_rehearsing || _stage == null) return;
            _queue = new CompanionQueue();
            _lastCue = null;
            _stage.Silence();
            if (action == 1)
            {
                if (!_stage.PreviewNextStage()) title += " · 当前无法切换";
            }
            else if (action < 4)
            {
                _stage.Rehearse(LiveCompanionPose.Idle);
                _dialogue.text = title;
                _stage.Configure(new CompanionPreferences.Performance
                {
                    Mode = action == 3 ? CompanionPerformanceMode.Automatic : CompanionPerformanceMode.Fixed,
                    Start = action == 3 ? 0 : Math.Max(0, _stage.CurrentStage - (action == 0 ? 1 : 0))
                });
            }
            else if (action < 8)
            {
                _dialogue.text = title;
                _stage.Rehearse(action switch
                {
                    4 => LiveCompanionPose.Celebrate, 5 => LiveCompanionPose.Break,
                    6 => LiveCompanionPose.LowLife, _ => LiveCompanionPose.Idle
                });
                string subtitle = _stage.RehearseVoice(_preferences.Voices, action switch
                {
                    4 => CrewSpeech.COMBO, 5 => CrewSpeech.BREAK, 6 => CrewSpeech.LOW, _ => CrewSpeech.START
                });
                if (subtitle != null) _dialogue.text = title + " · " + subtitle;
            }
            else
            {
                _stage.PreviewFinish();
                Play(action switch { 8 => 12, 9 => 11, 10 => 10, _ => 15 });
            }
            RecordEvent(title);
            _debugAt = 0;
        }

        private void UpdateRehearsal()
        {
            if (Time.unscaledTime < _debugAt) return;
            _debugAt = Time.unscaledTime + .25f;
            if (_debugStage != _stage.CurrentStage)
            {
                _debugStage = _stage.CurrentStage;
                RecordEvent($"阶段 {_debugStage + 1}");
            }
            if (_lastCue != _stage.LastVoice)
            {
                _lastCue = _stage.LastVoice;
                if (_lastCue != null) RecordEvent("语音 " + _lastCue.Substring(0, Math.Min(32, _lastCue.Length)));
            }
            _debugInfo.text = $"{_stage.RenderMode} · 阶段 {_debugStage + 1} · 语音 {_lastCue ?? "无"}\n{_stage.MotionInfo}";
        }

        private void Refresh()
        {
            _debugEntry.transform.parent.gameObject.SetActive(LiveTrace.Enabled);
            _confirm = false;
            _variant = Math.Min(_variant, _preferences.Options(_index, _script).Count - 1);
            ApplyLayout();
            _size.text = $"尺寸 {_sizes[_preferences.Size]}";
            _alpha.text = $"显 {100 - 20 * _preferences.Transparency}%";
            _mirror.text = _preferences.Mirrored ? "镜像 开" : "镜像 关";
            _zones.text = _preferences.Zoned ? "分区互动 · 开" : "分区互动 · 关";
            _idleToggle.text = _preferences.IdleEnabled ? "待机互动 · 开" : "待机互动 · 关";
            _pin.text = _preferences.Pinned ? "首页常驻 · 开" : "首页常驻 · 关";
            _event.text = "事件 · " + EventName(_index) + (_variant == 0 ? "" : $" {_variant + 1}");
            _pose.text = "动作 · " + _poses[(int)Current.Pose];
            _voice.text = Current.Clip != null ? "语音 · 独立 WAV" : "语音 · " + _voices[Current.Voice];
            var rotation = _book.Rotation;
            _schedule.text = "轮换 · " + _scheduleNames[(int)rotation.Mode];
            _scope.text = _scopeNames[(int)rotation.Scope] +
                (rotation.Scope == CompanionRotation.Selection.Pool ? $" · {rotation.Pool.Count}" : "");
            _interval.transform.parent.gameObject.SetActive(rotation.Mode == CompanionRotation.Schedule.Sessions);
            _interval.text = $"每 {rotation.Interval} 局 · {rotation.Completed}/{rotation.Interval}";
            _limit.text = "预览帧率 · " + (_preferences.PreviewFps == 0 ? "自动" : _preferences.PreviewFps.ToString());
            _tier.text = "画质 · " + _quality[(int)LiveSettingsStore.Shared.Load().CompanionDisplay];
            _slot.text = "预设 " + _number + (Slot != null ? " · 已存" : " · 空");
            _line.SetTextWithoutNotify(Current.Line ?? "");
        }

        private void Save()
        {
            _book.SetSettings(_identity, _preferences);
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
                ShowBond(CompanionBook.Identity(_store.Bind(_store.List().ActiveConfiguration())));
                _index = _variant = 0;
                _preferences = snapshot.Preferences;
                Save();
                bool saved = LiveSettingsStore.Shared.Save(live);
                Reload(saved ? $"已应用预设 {_number}" : "混搭已应用，伙伴设置未能写入磁盘");
            }
            catch (Exception error) { _status.text = "应用失败 · " + error.Message; }
        }

        private void Reload(string message = "")
        {
            Release();
            _load = new CancellationTokenSource();
            _fps.text = "等待采样";
            _status.text = "正在准备伙伴…";
            _script = null;
            _variant = 0;
            _dialogue.text = _book.Greeting(_bond, AtlasFootprintView.GameToday, DateTime.Now.Hour);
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
                _script = CompanionStage.Script(source);
                ShowBond(CompanionBook.Identity(source));
                _preferences = _book.SettingsFor(_identity);
                if (_book.Partners.Count == 0 && _book.Preferences != null)
                {
                    _book.SetSettings(_identity, _preferences);
                    PlayerProfileStore.Local.SaveCompanions(_book);
                }
                if (IsOpen) Refresh();
                else ApplyLayout();
                var live = LiveSettingsStore.Shared.Load();
                bool light = (live.CompanionDisplay == 0 && _reduced) || live.LightCompanion(SystemInfo.systemMemorySize, SystemInfo.processorCount);
                for (;;)
                {
                    pending = new CompanionStage();
                    bool ready;
                    try { ready = await pending.Load(source, IsOpen ? _screen : _dock, light, token, preferences: _preferences); }
                    catch (Exception error) when (!light && !token.IsCancellationRequested)
                    {
                        Debug.LogWarning("[Home] 伙伴预览失败，尝试轻量模式 · " + error.Message);
                        ready = false;
                    }
                    if (ready)
                    {
                        token.ThrowIfCancellationRequested();
                        _stage = pending;
                        _stage.FrameLimit = _preferences.PreviewFps;
                        _stage.BindBanks(store);
                        _stage.Present(IsOpen ? _screen : _dock);
                        _performance = new CompanionPerformance();
                        _light = light;
                        pending = null;
                        _status.text = message + (light ? "  轻量" : "  跟随全局画质");
                        Play(0);
                        return;
                    }
                    token.ThrowIfCancellationRequested();
                    if (light) break;
                    pending.Dispose();
                    pending = null;
                    light = true;
                }
                Play(0);
                _status.text = message + "  未找到可用形象。请在图鉴选择可用的角色包。";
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
            if (_wardrobe != null) { _galleryPreview?.Tick(); return; }
            if (!_rehearsing && _preferences?.IdleEnabled == true && (IsOpen || _stage != null))
            {
                int index = _idle.Advance(Time.unscaledDeltaTime, !Application.isFocused || _options?.IsOpen == true || _closeVoices != null || _editor?.IsOpen == true || _album?.IsOpen == true ||
                    _line.isFocused || Bootstrap.MenuIdleFramerate.HasUserActivity(), _random);
                if (index >= 0) Play(index, true);
            }
            if (_stage == null) return;
            _stage.Tick();
            if (_rehearsing) { UpdateRehearsal(); return; }
            int next = _queue.Next(Time.unscaledTimeAsDouble);
            if (next >= 0) Play(next);
            if (!_performance.Observe(Time.unscaledDeltaTime, Application.targetFrameRate)) return;
            if (IsOpen) _fps.text = $"{_performance.Fps:F0} FPS · {1000 / _performance.Fps:F1} ms";
            if (!_performance.Reduced || _light || LiveSettingsStore.Shared.Load().CompanionDisplay != 0) return;
            _reduced = true;
            Debug.Log("[Companion] 自动降级 · " + _performance.Fps.ToString("F1") + " FPS");
            Reload("帧率持续偏低，已切换轻量");
        }

        private void Release()
        {
            _queue = new CompanionQueue();
            _load?.Cancel();
            _load?.Dispose();
            _load = null;
            _stage?.Dispose();
            _stage = null;
        }

        internal void Close()
        {
            if (_closeVoices != null) { _closeVoices(); return; }
            if (_closeWardrobe != null) { _closeWardrobe(true); return; }
            if (_options?.IsOpen == true) { _options.Close(); return; }
            if (_editor?.IsOpen == true) { _editor.Close(); return; }
            if (_album?.IsOpen == true) { _album.Close(); return; }
            if (_rehearsing) SelectPage(3);
            if (_preferences?.Pinned != true) { Hide(); return; }
            _modal.Close();
            _queue = new CompanionQueue();
            _stage?.Silence();
            _stage?.Present(_dock);
        }

        internal void Hide()
        {
            _rehearsing = false;
            if (_pages[4].gameObject.activeSelf) SelectPage(3);
            _closeVoices?.Invoke();
            _closeWardrobe?.Invoke(false);
            _options?.Close();
            _editor?.Close();
            _album?.Close();
            Release();
            _modal.Close();
        }

        public void Dispose()
        {
            _closeVoices?.Invoke();
            _closeWardrobe?.Invoke(false);
            Release();
            _options?.Dispose();
            _editor?.Dispose();
            _album?.Dispose();
            _modal.Dispose();
        }
    }
}
