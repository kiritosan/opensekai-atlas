using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    // Menu time is independent of the frozen song clock.
    internal sealed class DjPortrait
    {
        private readonly RectTransform _area;
        private readonly bool _result;
        private readonly DjActorMesh _mesh;
        private readonly Spine.Skeleton _skeleton;
        private readonly Spine.AnimationState _state;
        private readonly bool _left;

        internal static (string Body, string Loop, string Face) Grade(int score, int misses) =>
            misses == 0 && score > 0 ? ("body_full", "body_full_loop", "face_full") :
            score >= 950000 ? ("body_S", "body_S_loop", "face_S") :
            score >= 900000 ? ("body_AB", "body_ABC_loop", "face_A") :
            score >= 800000 ? ("body_AB", "body_ABC_loop", "face_BC") :
            score >= 700000 ? ("body_CD", "body_ABC_loop", "face_BC") :
            ("body_CD", "body_DE_loop", "face_DE");

        internal DjPortrait(DjTheme theme, RectTransform area, bool left,
            (string Body, string Loop, string Face) grade = default)
        {
            _left = left;
            _area = area;
            _result = grade.Body != null;
            _mesh = Window(area);
            var data = left ? theme.Left : theme.Right;
            _skeleton = new Spine.Skeleton(data);
            _state = new Spine.AnimationState(new Spine.AnimationStateData(data) { DefaultMix = .12f });
            if (_result)
            {
                _state.SetAnimation(0, grade.Body, false);
                _state.AddAnimation(0, grade.Loop, true, 0);
                _state.SetAnimation(1, grade.Face, false);
            }
            else
            {
                _state.SetAnimation(0, left ? "body_Idle" : "body_Idle_A", true);
                _state.SetAnimation(1, left ? "eye_Idle" : "eye_Idle_A", true);
                _state.SetAnimation(2, left ? "mouth_base_close" : "mouth_close_A", false);
            }
            _state.Apply(_skeleton);
            _skeleton.UpdateWorldTransform(Spine.Physics.Reset);

            DjActorMesh Window(RectTransform rect)
            {
                rect.anchorMin = new Vector2(rect.anchorMin.x, 0);
                rect.gameObject.AddComponent<RectMask2D>();
                return new DjActorMesh(rect, theme, left, null);
            }
        }

        internal void Tick(float delta)
        {
            delta = Mathf.Min(delta, .1f);
            _skeleton.Update(delta);
            _state.Update(delta);
            _state.Apply(_skeleton);
            _skeleton.UpdateWorldTransform(Spine.Physics.Update);
            var r = _area.rect;
            if (_result)
            {
                // The two performers share one drawing, including overlapping limbs.
                float scale = Mathf.Min(r.width / 6550, r.height / 4600);
                _mesh.Draw(_skeleton, r.center - new Vector2(0, 2100 * scale), scale);
            }
            else
            {
                float scale = Mathf.Min(r.width / 2450, r.height / 3450);
                _mesh.Draw(_skeleton, r.min + new Vector2(r.width * .5f + (_left ? -180 : 220) * scale,
                    r.height - 3160 * scale), scale);
            }
        }
    }
}
