using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Storage;
using TMPro;
using UnityEngine;
using OpenSekai.Shared.Localization;

namespace OpenSekai.App.UI
{
    internal sealed class CustomizationPanel : IDisposable
    {
        private enum Section { Gallery, Settings, Partner, Subtitles }
        private readonly LibraryModal _modal;
        private readonly FileTaskPanel _progress;
        private readonly TextMeshProUGUI _notice;
        private CancellationTokenSource _work;
        private CompanionBook _pending;
        private bool _disposed;

        internal bool IsOpen => _modal.IsOpen;

        internal CustomizationPanel(Transform parent)
        {
            var root = LibraryUi.CreateRect("Customization", parent);
            LibraryUi.Stretch(root);
            _modal = new LibraryModal(root, new Vector2(960, 596), L.T("资源备份"), Close, withSubtitle: true);
            _modal.Subtitle.text = L.T("每项单独保存为 ZIP。仅备份自己有权使用的资源。");
            Row(Section.Gallery, 0, L.T("图库与绑定"), L.T("合并图片、主页壁纸与打歌背景，本机已有设置优先。"));
            Row(Section.Settings, 104, L.T("伙伴设置"), L.T("包含布局、互动台词和三个预设。恢复时替换，不影响生日与成长。"));
            Row(Section.Partner, 208, L.T("伙伴资源包"), L.T("导出当前伙伴所在的完整资源包，含包内其他素材。导入后需手动启用。"));
            var subtitles = LibraryWidgets.PillButton("Subtitles", _modal.Body, L.T("导入语音字幕"), () =>
                Run(Section.Subtitles, true).Forget(), 208, 54, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 21);
            LibraryWidgets.Place((RectTransform)subtitles.transform, Vector2.up, Vector2.up,
                new Vector2(672, -316), new Vector2(208, 54));
            _notice = LibraryWidgets.Label("Status", _modal.Body, "", 21, LibraryTheme.Colors.TextPrimary);
            _notice.richText = false;
            _notice.textWrappingMode = TextWrappingModes.Normal;
            LibraryWidgets.TopStrip(_notice.rectTransform, 0, 226, 316, 77);
            _progress = new FileTaskPanel(root);
            _modal.Close();
        }

        private void Row(Section section, int top, string title, string detail)
        {
            var label = LibraryWidgets.Label(title, _modal.Body, title, 25, LibraryTheme.Colors.TextPrimary);
            LibraryWidgets.TopStrip(label.rectTransform, 0, 512, top, 54);
            var note = LibraryWidgets.Label("Details", _modal.Body, detail, 19, LibraryTheme.Colors.TextSecondary);
            LibraryWidgets.TopStrip(note.rectTransform, 0, 0, top + 57, 36);
            void Button(string text, int left, bool import)
            {
                var button = LibraryWidgets.PillButton(text, _modal.Body, text, () => Run(section, import).Forget(),
                    208, 54, LibraryTheme.Colors.Control, LibraryTheme.Colors.TextPrimary, 21);
                LibraryWidgets.Place((RectTransform)button.transform, Vector2.up, Vector2.up,
                    new Vector2(left, -top), new Vector2(208, 54));
            }
            Button(L.T("导出"), 450, false);
            Button(L.T("导入"), 672, true);
        }

        internal void Open()
        {
            _pending = null;
            _notice.text = L.T("换机时先导入伙伴资源包，再恢复设置。玩家档案请在档案页单独备份。");
            _modal.Open();
        }

        private async UniTaskVoid Run(Section section, bool import)
        {
            if (_work != null || _disposed) return;
            var source = _work = new CancellationTokenSource();
            var token = source.Token;
            string folder = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            string temp = Path.Combine(folder, "Atlas-" + section + ".zip");
            string picked = null;
            try
            {
                var pending = _pending;
                _pending = null;
                if (pending != null && section == Section.Settings && import)
                {
                    var profile = PlayerProfileStore.Local;
                    var current = profile.ReadCompanions();
                    current.Partners = pending.Partners;
                    current.Preferences = pending.Preferences;
                    current.Slots = pending.Slots;
                    current.Rotation = pending.Rotation;
                    current.Rotation.Reset(DateTime.Now);
                    profile.SaveCompanions(current);
                    _notice.text = L.T("已恢复伙伴设置与三个预设。需要切换资源组合时，请在伙伴面板应用预设。");
                    return;
                }
                _progress.Show(import ? L.T("导入资源") : L.T("导出资源"), L.T("请勿关闭游戏"), L.T("准备文件…"), source.Cancel);
                await FileTaskPanel.DrawnAsync(token);
                Directory.CreateDirectory(folder);
                string root = BackgroundGallery.Root;
                if (import)
                {
                    picked = await Pick(section, token);
                    token.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(picked)) throw new OperationCanceledException();
                    _progress.SetStatus(L.T("正在校验备份…"));
                    if (section == Section.Subtitles)
                    {
                        var path = CompanionVoices.IndexPath;
                        var entries = await Task.Run(() =>
                        {
                            var data = CustomizationArchive.ReadVoiceIndex(picked);
                            token.ThrowIfCancellationRequested();
                            AtomicFile.WriteAllText(path, Newtonsoft.Json.JsonConvert.SerializeObject(data));
                            return data;
                        }, token);
                        CompanionVoices.SetIndex(entries);
                        if (!_disposed) _notice.text = L.N("已更新 {0} 条语音标记和字幕，手动绑定优先", "已更新 {0} 条语音标记和字幕，手动绑定优先", entries.Count);
                    }
                    else if (section == Section.Settings)
                    {
                        var settings = await Task.Run(() => CustomizationArchive.ReadSettings(picked), token);
                        token.ThrowIfCancellationRequested();
                        _pending = settings;
                        _notice.text = L.T("已校验。再次点「伙伴设置 → 导入」将覆盖全部伙伴布局、互动、轮换和三个预设。关闭或选择其他操作可取消。");
                    }
                    else if (section == Section.Gallery)
                    {
                        long? available = SafeZipExtractor.GetAvailableBytes(root);
                        int count = await Task.Run(() => CustomizationArchive.MergeGallery(picked, root, token, available), token);
                        if (!_disposed) _notice.text = L.N("已合并图库，写入 {0} 张图片。原有绑定优先。", "已合并图库，写入 {0} 张图片。原有绑定优先。", count);
                    }
                    else
                    {
                        var store = await MaterialPackStore.OpenSharedAsync();
                        await Task.Run(() =>
                        {
                            if (new FileInfo(picked).Length > MaterialPackArchive.MAX_ZIP_BYTES) throw new InvalidDataException(L.T("资源包过大"));
                            File.Copy(picked, temp);
                        }, token);
                        var pack = await store.ValidateAsync(temp, token);
                        if (!pack.Groups.Any(g => g.Sprites.ContainsKey(MaterialHudSlots.COMPANION_IDLE)))
                            throw new InvalidDataException(L.T("资源包没有伙伴待机形象"));
                        await store.ImportAsync(temp, token);
                        if (!_disposed) _notice.text = L.T("伙伴包已安装，请在资源包页启用或应用已有预设。");
                    }
                    return;
                }

                _progress.SetStatus(L.T("正在打包…"));
                if (section == Section.Gallery)
                    await Task.Run(() => CustomizationArchive.ExportGallery(temp, root, token), token);
                else if (section == Section.Settings)
                {
                    var book = PlayerProfileStore.Local.ReadCompanions();
                    await Task.Run(() => CustomizationArchive.ExportSettings(temp, book), token);
                }
                else
                {
                    var store = await MaterialPackStore.OpenSharedAsync();
                    var files = store.ActiveCompanionFiles();
                    await Task.Run(() => CustomizationArchive.ExportPack(temp, files.Root, files.Digest, token), token);
                    if ((await store.ValidateAsync(temp, token)).Digest != files.Digest)
                        throw new InvalidDataException(L.T("打包期间资源发生变化，请重试"));
                }
                token.ThrowIfCancellationRequested();
                _progress.Show(L.T("导出资源"), L.T("请选择保存位置"), L.T("等待系统保存…"), null);
                bool saved = await Save(temp);
                if (!_disposed) _notice.text = saved ? L.T("资源备份已导出") : L.T("已取消");
            }
            catch (OperationCanceledException) { if (!_disposed) _notice.text = L.T("已取消"); }
            catch (Exception error) { if (!_disposed) _notice.text = L.T("操作失败 · {0}", error.Message); }
            finally
            {
                if (!_disposed) _progress.Hide();
                _work = null;
                source.Dispose();
                PackImport.DiscardPicked(picked);
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
                catch (Exception error) { Debug.LogWarning("[Atlas] " + error.Message); }
            }
        }

        private static async Task<string> Pick(Section section, CancellationToken token)
        {
#if UNITY_EDITOR
            await Task.CompletedTask;
            return UnityEditor.EditorUtility.OpenFilePanel(L.T("选择对应的资源备份"), "", "zip");
#elif UNITY_ANDROID
            long limit = section == Section.Gallery ? CustomizationArchive.MAX_ZIP :
                section == Section.Partner ? MaterialPackArchive.MAX_ZIP_BYTES : CompanionBook.LIMIT * 2;
            return await AndroidDocumentPicker.OpenCustomizationAsync(limit, token);
#elif UNITY_IOS
            return await IosDocumentPicker.OpenZipAsync(token);
#else
            throw new PlatformNotSupportedException();
#endif
        }

        private static async Task<bool> Save(string temp)
        {
#if UNITY_EDITOR
            string path = UnityEditor.EditorUtility.SaveFilePanel(L.T("保存资源备份"), "", Path.GetFileNameWithoutExtension(temp), "zip");
            if (string.IsNullOrEmpty(path)) return false;
            await Task.Run(() => AtomicFile.Write(path, copy => File.Copy(temp, copy)));
            return true;
#elif UNITY_ANDROID
            return await AndroidDocumentPicker.SaveAsync(temp) != null;
#elif UNITY_IOS
            return await IosDocumentPicker.ExportAsync(temp);
#else
            throw new PlatformNotSupportedException();
#endif
        }

        internal void Close()
        {
            if (_progress.TryCancel()) return;
            _pending = null;
            _modal.Close();
        }

        internal void Hide()
        {
            _work?.Cancel();
            _pending = null;
            _modal.Close();
        }

        public void Dispose()
        {
            _disposed = true;
            _work?.Cancel();
            _progress.Dispose();
            _modal.Dispose();
        }
    }
}
