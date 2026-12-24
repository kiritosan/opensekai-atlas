using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    internal sealed partial class DjSession
    {
        private CanvasGroup _entrance;
        private RectTransform _flyingDisc;
        private MotionHandle _flight;

        private bool PrepareEntrance()
        {
            if (_lobby == null || _page == null) return false;
            _entrance = _lobby.gameObject.AddComponent<CanvasGroup>();
            _entrance.interactable = false;
            var swipe = _lobby.GetComponentInChildren<DjSongSwipe>();
            if (swipe != null) swipe.enabled = false;
            var start = _lobby.Find("Start");
            if (start != null) start.GetComponentInChildren<TextMeshProUGUI>().text = L.T("加载中");
            return true;
        }

        private void CancelEntrance()
        {
            _flight.TryCancel();
            _flight = default;
            if (_flyingDisc != null)
            {
                _flyingDisc.gameObject.SetActive(false);
                Destroy(_flyingDisc.gameObject);
            }
            _flyingDisc = null;
            _entrance = null;
        }

        internal static Vector3 Landing(DjLayout layout, Rect rect)
        {
            return new Vector3(rect.width * layout.Center(0), rect.height * layout.DiscY,
                layout.Radius(rect) * 1.98f);
        }

        private async UniTask RevealStage(double lead, CancellationToken token)
        {
            // Keep the song clock parked until the landing. No live notes or input are advanced here.
            _board.Draw(lead, 0, 0);
            var layout = _board.Layout;
            var root = (RectTransform)transform;
            var page = _page.gameObject.AddComponent<CanvasGroup>();
            var disc = _radio ? _vinyl.rectTransform : (RectTransform)_records[1].transform.parent;
            var sleeve = (RectTransform)disc.parent;
            var fade = disc.gameObject.AddComponent<CanvasGroup>();
            var fit = disc.GetComponent<AspectRatioFitter>();
            var veil = LibraryUi.CreateImage("StageFade", _stage, _ink);
            LibraryUi.Stretch(veil.rectTransform);
            var shutter = LibraryUi.CreateImage("TrackReveal", _stage, _ink);
            shutter.raycastTarget = false;
            var line = LibraryUi.CreateImage("Sweep", shutter.transform, _rose);
            line.raycastTarget = false;
            Area(line.rectTransform, 0, 0, 1, 0);
            line.rectTransform.sizeDelta = new Vector2(0, 4);
            Vector2 start = default;
            float diameter = 0;
            bool done = false;
            void Draw(float progress)
            {
                float lift = Mathf.SmoothStep(0, 1, progress / .25f);
                float travel = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.24f, .83f, progress));
                float open = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.57f, .98f, progress));
                veil.color = Color.Lerp(_ink, Color.clear, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.66f, .91f, progress)));
                _entrance.alpha = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.25f, .5f, progress));
                page.alpha = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.33f, .66f, progress));
                Area(shutter.rectTransform, layout.Left, open, layout.Right, 1);
                disc.localRotation = Quaternion.Euler(0, 0, -_rotation - progress * 255);
                if (_flyingDisc == null)
                {
                    if (!_radio) disc.anchoredPosition = new Vector2(sleeve.rect.width * .24f * lift, 0);
                    if (progress < .24f) return;
                    start = Rect.PointToNormalized(root.rect, root.InverseTransformPoint(disc.position));
                    diameter = disc.rect.width / root.rect.height;
                    if (fit != null) fit.enabled = false;
                    disc.SetParent(root, false);
                    _flyingDisc = disc;
                }
                Vector3 target = Landing(layout, root.rect);
                float arc = Mathf.Sin(Mathf.PI * travel);
                Vector2 position = Vector2.Lerp(start, new Vector2(target.x / root.rect.width, target.y / root.rect.height), travel)
                    + Vector2.up * (.085f * arc);
                float size = Mathf.Lerp(diameter, target.z / root.rect.height, travel);
                var half = new Vector2(size * root.rect.height / root.rect.width, size) * .5f;
                Area(disc, position.x - half.x, position.y - half.y, position.x + half.x, position.y + half.y);
                fade.alpha = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.81f, 1, progress));
            }
            Draw(0);
            _flight = LMotion.Create(0f, 1f, .76f).WithScheduler(HomeMotion.Scheduler)
                .WithOnComplete(() => done = true).Bind(Draw);
            await UniTask.WaitUntil(() => done, cancellationToken: token);
            token.ThrowIfCancellationRequested();
            shutter.gameObject.SetActive(false);
            Destroy(shutter.gameObject);
            veil.gameObject.SetActive(false);
            Destroy(veil.gameObject);
            CancelEntrance();
            ClearPage();
            ReleaseMenuArt();
        }
    }
}
