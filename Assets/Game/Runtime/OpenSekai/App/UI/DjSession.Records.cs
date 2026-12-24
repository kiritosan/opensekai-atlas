using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private readonly RawImage[] _records = new RawImage[3];
        private CancellationTokenSource _recordLoad;
        private Image _wash;
        private Color _light;
        private float _rotation;

        private void ClearRecords()
        {
            _recordLoad?.Cancel();
            _recordLoad?.Dispose();
            _recordLoad = null;
            Array.Clear(_records, 0, _records.Length);
            _light = Color.clear;
        }

        private void AnimateRecords(float pulse)
        {
            if (_wash != null)
            {
                Color light = _light.a > 0 ? _light : new Color(.45f, .26f, .94f, .17f);
                light.a *= .78f + pulse * .62f;
                _wash.color = Color.Lerp(_wash.color, light, 1 - Mathf.Exp(-12 * Time.unscaledDeltaTime));
            }
            if (!_preview.IsAudible) return;
            _rotation = Mathf.Repeat(_rotation + Time.unscaledDeltaTime * 80, 360);
            var spin = Quaternion.Euler(0, 0, -_rotation);
            if (_radio && _vinyl != null) _vinyl.rectTransform.localRotation = spin;
            foreach (var record in _records)
                if (record != null) record.rectTransform.parent.localRotation = spin;
        }

        private DjSongSwipe BuildRecords(RectTransform parent = null)
        {
            _recordLoad ??= new CancellationTokenSource();
            var viewport = LibraryUi.CreateImage("Browse", parent ?? _lobby, _ink);
            Area(viewport.rectTransform, .26f, .565f, .74f, .775f);
            viewport.raycastTarget = !_settingsOpen && !_listOpen;
            viewport.gameObject.AddComponent<RectMask2D>();
            var strip = LibraryUi.CreateRect("Records", viewport.transform);
            LibraryUi.Stretch(strip);
            BuildSleeve(strip, _selected, 0);
            if (_settingsOpen || _listOpen) return null;
            if (_songs.Length > 1)
            {
                BuildSleeve(strip, _songs[(_songIndex + _songs.Length - 1) % _songs.Length], -1);
                BuildSleeve(strip, _songs[(_songIndex + 1) % _songs.Length], 1);
            }
            var swipe = viewport.gameObject.AddComponent<DjSongSwipe>();
            swipe.Bind(strip, OpenList, _songs.Length > 1 ? StepSong : null);
            return swipe;
        }

        private static Image Circle(Transform parent, float inset, Color32 color)
        {
            var disc = LibraryWidgets.Shape("Groove", parent, LibraryShapes.Frame(UiCorner.Round, 48), color);
            disc.type = Image.Type.Simple;
            disc.raycastTarget = false;
            Area(disc.rectTransform, inset, inset, 1 - inset, 1 - inset);
            return disc;
        }

        private void BuildSleeve(RectTransform strip, SongPackageItem song, int offset)
        {
            var card = LibraryUi.CreateImage("Sleeve", strip, new Color32(35, 26, 55, 255));
            card.raycastTarget = false;
            Area(card.rectTransform, offset, 0, offset + 1, 1);
            var rim = LibraryUi.CreateImage("Spine", card.transform, _rose);
            Area(rim.rectTransform, 0, 0, .009f, 1);
            rim.raycastTarget = false;
            var box = LibraryUi.CreateRect("Artwork", card.transform);
            Area(box, .022f, .059f, .375f, .941f);
            var art = LibraryUi.CreateRect("Album", box);
            var fit = art.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectRatio = 1.6f;
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            // Clip opaque square pack textures to the platter even when the UI theme uses square corners.
            var face = LibraryWidgets.Shape("Disc", art, LibraryShapes.Frame(UiCorner.Round, 48), new Color32(8, 7, 16, 255));
            face.type = Image.Type.Simple;
            face.raycastTarget = false;
            face.gameObject.AddComponent<Mask>();
            var disc = face.rectTransform;
            Area(disc, .4f, .02f, 1, .98f);
            for (int i = 1; i <= 4; i++)
            {
                Circle(disc, i * .053f, new Color32(52, 48, 66, 255));
                Circle(disc, i * .053f + .015f, _ink);
            }
            var vinyl = LibraryUi.CreateRect("Vinyl", disc).gameObject.AddComponent<RawImage>();
            vinyl.raycastTarget = false;
            LibraryUi.Stretch(vinyl.rectTransform);
            vinyl.texture = _vinyl.texture;
            vinyl.enabled = vinyl.texture != null;
            _records[offset + 1] = vinyl;
            var hub = Circle(disc, .32f, _rose);
            Circle(disc, .455f, _ink);
            Strip(disc, .479f, .72f, .521f, .92f, new Color32(255, 255, 255, 125));
            var jacket = LibraryUi.CreateImage("Jacket", art, _panel);
            jacket.raycastTarget = false;
            Area(jacket.rectTransform, 0, 0, .625f, 1);
            Label(jacket.transform, $"{(_songIndex + offset + _songs.Length) % _songs.Length + 1:00}", 0, 0, 1, 1, 34, _muted);
            Label(card.transform, LibraryModel.BuildTitle(song), .398f, .42f, .96f, .92f, 38, Color.white, TextAlignmentOptions.Left);
            Label(card.transform, song.Entry.Manifest.composer, .398f, .08f, .78f, .43f, 23, _muted, TextAlignmentOptions.Left);
            Label(card.transform, $"Lv. {song.Entry.Manifest.playLevel}", .78f, .08f, .96f, .43f, 25, _rose, TextAlignmentOptions.Right);
            if (song.HasJacket)
                LoadSleeve(song, jacket, card, rim, hub, offset == 0, _recordLoad.Token).Forget();
        }

        private async UniTask LoadSleeve(SongPackageItem song, Image jacket, Image card, Image rim, Image hub,
            bool current, CancellationToken token)
        {
            try
            {
                var thumbnail = await _covers.LoadAsync(song.Entry.JacketPath, song.LastWriteTime.Ticks, token);
                if (token.IsCancellationRequested || jacket == null || thumbnail.Sprite == null) return;
                var image = LibraryUi.CreateImage("Cover", jacket.transform, Color.white);
                image.sprite = thumbnail.Sprite;
                image.raycastTarget = false;
                LibraryUi.Stretch(image.rectTransform);
                rim.color = hub.color = thumbnail.Palette.Accent;
                card.color = Color.Lerp(_ink, thumbnail.Palette.Glow, .34f);
                if (current && song == _selected) _light = HomeTheme.Colors.WithAlpha(thumbnail.Palette.Glow, 105);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { Debug.LogWarning($"DJ jacket: {e.Message}"); }
        }
    }
}
