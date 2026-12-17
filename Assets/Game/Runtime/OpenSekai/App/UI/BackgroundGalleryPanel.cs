using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Shared.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed class BackgroundGalleryPanel : IDisposable
    {
        private readonly LibraryModal _modal;
        private readonly RawImage _preview;
        private readonly TextMeshProUGUI _status, _binding, _shuffle, _zoom, _light, _wallpaper;
        private readonly string _root = BackgroundGallery.Root;
        private CancellationTokenSource _work;
        private BackgroundGallery _gallery;
        private Texture2D _texture;
        private string _chart;
        private int _index;
        private bool _busy, _armed;
        private BackgroundGallery.Photo Current => _gallery?.Images.Count > 0 ? _gallery.Images[_index] : null;
        internal bool IsOpen => _modal.IsOpen;

        internal BackgroundGalleryPanel(Transform parent)
        {
            var root = LibraryUi.CreateRect("BackgroundGallery", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(1120, 636), L.T("背景图库"), Close, withSubtitle: true);
            var frame = LibraryWidgets.Panel("Photo", _modal.Body, 20, LibraryTheme.Colors.Control);
            LibraryWidgets.Place(frame.rectTransform, Vector2.up, Vector2.up, Vector2.zero, new Vector2(620, 310));
            _preview = LibraryUi.CreateRect("Crop", frame.transform).gameObject.AddComponent<RawImage>();
            _preview.enabled = false;
            _preview.raycastTarget = false;
            Add(L.T("上一张"), 0, 322, 144, () => Move(-1));
            Add(L.T("下一张"), 158, 322, 144, () => Move(1));
            _zoom = Add(L.T("缩放"), 316, 322, 144, () => Edit(p => p.Zoom = (p.Zoom + 1) % 5));
            _light = Add(L.T("亮度"), 474, 322, 146, () => Edit(p => p.Brightness = p.Brightness % 10 + 1));
            Add(L.T("向左"), 0, 387, 115, () => Edit(p => p.X = Mathf.Max(0, p.X - .1f)));
            Add(L.T("向右"), 126, 387, 115, () => Edit(p => p.X = Mathf.Min(1, p.X + .1f)));
            Add(L.T("向上"), 252, 387, 115, () => Edit(p => p.Y = Mathf.Max(0, p.Y - .1f)));
            Add(L.T("向下"), 378, 387, 115, () => Edit(p => p.Y = Mathf.Min(1, p.Y + .1f)));
            Add(L.T("重置"), 504, 387, 116, () => Edit(p => { p.X = p.Y = .5f; p.Zoom = 0; p.Brightness = 7; }));
            Add(L.T("导入 PNG / JPEG"), 650, 0, 390, () => Load(true).Forget());
            _binding = Add(L.T("绑定当前谱面"), 650, 65, 390, Bind);
            Add(L.T("设为全局背景"), 650, 130, 390, () => Edit(p => { _gallery.Global = p.Id; _gallery.Shuffle = false; }));
            _shuffle = Add(L.T("随机轮换"), 650, 195, 390, () => Edit(p => _gallery.Shuffle = !_gallery.Shuffle));
            Add(L.T("关闭全局"), 650, 260, 188, () => Edit(p => { _gallery.Global = null; _gallery.Shuffle = false; }));
            Add(L.T("删除图片"), 852, 260, 188, Delete, destructive: true);
            _wallpaper = Add(L.T("设为主页壁纸"), 650, 325, 390, () =>
                Edit(p => _gallery.Wallpaper = _gallery.Wallpaper == p.Id ? null : p.Id));
            _status = LibraryWidgets.Label("Status", _modal.Body, "", 20, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(_status.rectTransform, 652, 0, 383, 67);
            _status.textWrappingMode = TextWrappingModes.Normal;
            _status.richText = false;
            _modal.Close();
        }

        private TextMeshProUGUI Add(string text, float x, float y, float width, Action action, bool destructive = false)
        {
            var button = LibraryWidgets.PillButton(text, _modal.Body, text, () =>
            {
                if (_busy || _gallery == null) return;
                if (!destructive) _armed = false;
                try { action(); }
                catch (Exception error) { _status.text = error.Message; }
            }, width, 53, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 20);
            LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up, new Vector2(x, -y), new Vector2(width, 53));
            return button.GetComponentInChildren<TextMeshProUGUI>();
        }

        internal void Open(string chart)
        {
            _chart = chart;
            _index = 0;
            _armed = false;
            _gallery = null;
            _modal.Open();
            Load(false).Forget();
        }

        private void Move(int amount)
        {
            if (Current == null) return;
            int count = _gallery.Images.Count;
            _index = (_index + amount + count) % count;
            Load(false).Forget();
        }

        private void Edit(Action<BackgroundGallery.Photo> apply)
        {
            if (Current == null) return;
            apply(Current);
            _gallery.Save(_root);
            Refresh();
        }

        private void Bind()
        {
            if (string.IsNullOrEmpty(_chart)) { _status.text = L.T("当前谱面缺少标识"); return; }
            Edit(p =>
            {
                if (_gallery.Bindings.TryGetValue(_chart, out string id) && id == p.Id) _gallery.Bindings.Remove(_chart);
                else _gallery.Bindings[_chart] = p.Id;
            });
        }

        private void Delete()
        {
            if (Current == null) return;
            if (!_armed) { _armed = true; _status.text = L.T("再次点击删除这张图库副本及全部关联。不会删除原图。"); return; }
            _armed = false;
            var path = Current.FileAt(_root);
            _gallery.Remove(Current);
            _index = Math.Max(0, _index - 1);
            _gallery.Save(_root);
            try { File.Delete(path); }
            finally { Load(false).Forget(); }
        }

        private async UniTaskVoid Load(bool import)
        {
            _busy = true;
            _work?.Dispose();
            var source = _work = new CancellationTokenSource();
            var token = source.Token;
            string picked = null;
            Texture2D fresh = null;
            _status.text = L.T("正在准备图片…");
            try
            {
                if (_gallery == null)
                {
                    var data = await Task.Run(() => BackgroundGallery.Read(_root), token);
                    token.ThrowIfCancellationRequested();
                    _gallery = data;
                    if (_chart != null && data.Bindings.TryGetValue(_chart, out string bound))
                        _index = Math.Max(0, data.Images.FindIndex(p => p.Id == bound));
                }
                if (import)
                {
                    if (_gallery.Images.Count >= BackgroundGallery.MAX_IMAGES) throw new InvalidDataException(L.T("最多保存 40 张图片"));
#if UNITY_ANDROID && !UNITY_EDITOR
                    picked = await AndroidDocumentPicker.OpenBackgroundAsync(BackgroundGallery.MAX_BYTES, token);
#elif UNITY_IOS && !UNITY_EDITOR
                    picked = await IosDocumentPicker.OpenBackgroundAsync(token);
#elif UNITY_EDITOR
                    picked = UnityEditor.EditorUtility.OpenFilePanelWithFilters(L.T("选择背景"), "", new[] { L.T("图片"), "png,jpg,jpeg" });
#endif
                    await UniTask.SwitchToMainThread();
                    token.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(picked)) { Refresh(); return; }
                }
                else ClearImage();
                if (!import && Current == null) { Refresh(); return; }
                var photo = import ? new BackgroundGallery.Photo() : Current;
                string copy = photo.FileAt(_root);
                var bytes = await Task.Run(() => BackgroundGallery.ReadImage(picked ?? copy), token);
                token.ThrowIfCancellationRequested();
                fresh = BackgroundGallery.Decode(bytes);
                if (import)
                {
                    await Task.Run(() => AtomicFile.Write(copy, temp => File.WriteAllBytes(temp, bytes)), token);
                    if (token.IsCancellationRequested) { File.Delete(copy); return; }
                    _gallery.Images.Add(photo);
                    try { _gallery.Save(_root); }
                    catch { _gallery.Images.Remove(photo); File.Delete(copy); throw; }
                    _index = _gallery.Images.Count - 1;
                }
                ClearImage();
                _texture = fresh;
                fresh = null;
                Refresh();
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested)
                {
                    if (_gallery != null) Refresh();
                    _status.text = error.Message;
                }
            }
            finally
            {
                if (fresh != null) Object.Destroy(fresh);
                PackImport.DiscardPicked(picked);
                if (_work == source) _busy = false;
            }
        }

        private void Refresh()
        {
            var photo = Current;
            bool bound = _chart != null && _gallery.Bindings.TryGetValue(_chart, out string id) && id == photo?.Id;
            _wallpaper.text = photo != null && _gallery.Wallpaper == photo.Id ? L.T("恢复默认主页") : L.T("设为主页壁纸");
            _binding.text = bound ? L.T("解除当前谱面绑定") : L.T("绑定当前谱面");
            _shuffle.text = _gallery.Shuffle ? L.T("随机轮换 · 开") : L.T("随机轮换 · 关");
            string mode = _gallery.Shuffle ? L.T("随机轮换") : _gallery.Global == null ? L.T("原有背景") :
                L.T("全局第 {0} 张", _gallery.Images.FindIndex(p => p.Id == _gallery.Global) + 1);
            string position = L.T("第 {0} / {1} 张", _index + 1, _gallery.Images.Count);
            _modal.Subtitle.text = photo == null ? L.T("暂无图片") : bound
                ? L.T("{0}   ·   {1}   ·   当前谱面已绑定此图", position, mode)
                : L.T("{0}   ·   {1}", position, mode);
            _status.text = photo == null ? L.T("可导入最多 40 张本机图片，每张不超过 12 MiB。") :
                L.T("裁剪和亮度自动保存。单谱绑定优先于全局背景。关闭全局不会解除单谱绑定。");
            _zoom.text = L.T("缩放 {0}%", 100 + 25 * (photo?.Zoom ?? 0));
            _light.text = L.T("亮度 {0}%", 10 * (photo?.Brightness ?? 7));
            if (_texture == null || photo == null) return;
            float aspect = Screen.width / (float)Math.Max(1, Screen.height);
            var size = new Vector2(Mathf.Min(620, 310 * aspect), Mathf.Min(310, 620 / aspect));
            var center = Vector2.one * .5f;
            LibraryWidgets.Place(_preview.rectTransform, center, center, Vector2.zero, size);
            int w = _texture.width, h = _texture.height;
            _preview.uvRect = photo.Uv(w, h, aspect);
            float value = photo.Brightness / 10f;
            _preview.color = new Color(value, value, value, 1);
            _preview.texture = _texture;
            _preview.enabled = true;
        }

        private void ClearImage()
        {
            _preview.texture = null;
            _preview.enabled = false;
            if (_texture != null) Object.Destroy(_texture);
            _texture = null;
        }

        internal void Close()
        {
            _work?.Cancel();
            _work?.Dispose();
            _work = null;
            ClearImage();
            _modal.Close();
        }

        public void Dispose()
        {
            Close();
            _modal.Dispose();
        }
    }
}
