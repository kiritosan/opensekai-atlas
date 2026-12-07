using NUnit.Framework;
using OpenSekai.Shared.Live;
using Sekai;
using Sekai.Live;
using UnityEngine;

namespace OpenSekai.Tests.EditMode.Live
{
    /// <summary>
    /// The stage frame moves and scales what is drawn and maps touches back to the stage's base place: a lane drawn
    /// at a pixel must be the lane a touch at that pixel resolves to, and the effects' matrix must draw where the
    /// frame says.
    /// </summary>
    public sealed class LiveStageFrameTests
    {
        private const int WIDTH = 1920;
        private const int HEIGHT = 1080;
        private const float TOLERANCE = 1e-3f;

        private GameObject _liveRoot;
        private GameObject _cameraObject;
        private RenderTexture _target;
        private Camera _camera;

        [SetUp]
        public void SetUp()
        {
            LiveConfig.LoadMasterConfig();
            _target = new RenderTexture(WIDTH, HEIGHT, 0);
            _cameraObject = new GameObject("Front camera");
            _camera = _cameraObject.AddComponent<Camera>();
            _camera.orthographic = true;
            _camera.orthographicSize = 5f;
            _camera.targetTexture = _target;
            _cameraObject.transform.position = new Vector3(0f, 0f, -10f);
            _liveRoot = new GameObject("Live root");
        }

        [TearDown]
        public void TearDown()
        {
            LiveStageRoot.Clear();
            Object.DestroyImmediate(_liveRoot);
            Object.DestroyImmediate(_cameraObject);
            _target.Release();
            Object.DestroyImmediate(_target);
        }

        [Test]
        public void TheFrameAndItsInverseMeet()
        {
            var frame = new LiveStageFrame(0.75f, new Vector2(0.5f, 0.2f), new Vector2(0.05f, -0.1f));
            foreach (Vector2 viewport in new[] { Vector2.zero, Vector2.one, new Vector2(0.3f, 0.8f), new Vector2(0.9f, 0.1f) })
            {
                Vector2 framed = frame.ToFramedViewport(viewport);
                AssertClose(frame.ToBaseViewport(framed), viewport);
                AssertClose(frame.ToBaseNdc(framed * 2f - Vector2.one), viewport * 2f - Vector2.one);
            }

            // The pivot only moves by the offset.
            AssertClose(frame.ToFramedViewport(frame.Pivot), frame.Pivot + frame.Offset);
        }

        [Test]
        public void TheShaderClipDrawsWhereTheFrameSays()
        {
            var frame = new LiveStageFrame(1.3f, new Vector2(0.5f, 0.25f), new Vector2(-0.08f, 0.04f));
            Matrix4x4[] projections =
            {
                Matrix4x4.Perspective(60f, 16f / 9f, 0.3f, 100f),
                Matrix4x4.Ortho(-8.9f, 8.9f, -5f, 5f, 0.3f, 100f),
            };
            var point = new Vector4(1.3f, -0.7f, -5f, 1f);
            foreach (Matrix4x4 projection in projections)
            {
                // What the hit effect shader does with _LiveStageClip, after the projection and with y up.
                Vector4 clip = projection * point;
                Vector4 stage = frame.ShaderClip;
                float scale = 1f + stage.x;
                var framed = new Vector4(scale * clip.x + stage.y * clip.w, scale * clip.y + stage.z * clip.w, clip.z, clip.w);
                Vector2 drawn = Viewport(framed);
                AssertClose(drawn, frame.ToFramedViewport(Viewport(projection * point)));
            }
        }

        [Test]
        public void ATouchOnADrawnLaneResolvesToThatLane()
        {
            var settings = new LiveSettingData { StageScale = 0.8f, StageOffsetX = 0.1f, StageOffsetY = -0.05f };
            LiveStageRoot stage = LiveStageRoot.Create(_liveRoot.transform, settings, new Transform[0]);
            Assert.That(stage, Is.Not.Null);
            stage.Apply(_camera);
            Assert.That(LiveStageFrame.Current.IsIdentity, Is.False);

            Vector2[] positions = LiveConfig.JudgmentPositions;
            for (int lane = 0; lane < positions.Length; lane++)
            {
                Vector3 drawn = _camera.WorldToScreenPoint(stage.Root.TransformPoint(positions[lane]));
                Vector3 designed = _camera.WorldToScreenPoint(_liveRoot.transform.TransformPoint(positions[lane]));
                Assert.That(Vector2.Distance(drawn, designed), Is.GreaterThan(10f), "the lane should have moved");

                Vector2 basePixel = LiveStageFrame.Current.ScreenToBase(drawn, WIDTH, HEIGHT);
                Vector3 touch = _camera.ScreenToWorldPoint(new Vector3(basePixel.x, basePixel.y, 0f));
                // A small edge tolerance, as the judging has: the outer lanes sit exactly on the edge of the hit area.
                Assert.That(TouchLane.Resolve(positions, touch, 0.01f), Is.EqualTo(lane).Within(TOLERANCE));
                Assert.That(touch.y, Is.EqualTo(positions[lane].y).Within(TOLERANCE));
            }
        }

        [Test]
        public void ScalingKeepsTheMiddleOfTheJudgementLineInPlace()
        {
            var settings = new LiveSettingData { StageScale = 0.6f };
            LiveStageRoot stage = LiveStageRoot.Create(_liveRoot.transform, settings, new Transform[0]);
            stage.Apply(_camera);

            var middle = new Vector3(0f, LiveConfig.JudgmentPositions[0].y, 0f);
            Vector3 drawn = stage.Root.TransformPoint(middle);
            Vector3 designed = _liveRoot.transform.TransformPoint(middle);
            Assert.That(drawn.x, Is.EqualTo(designed.x).Within(TOLERANCE));
            Assert.That(drawn.y, Is.EqualTo(designed.y).Within(TOLERANCE));
            Assert.That(stage.Root.lossyScale.x, Is.EqualTo(0.6f).Within(TOLERANCE));
        }

        [Test]
        public void TheDesignedStageMakesNoNodeAndPublishesNothing()
        {
            Transform child = new GameObject("Lane").transform;
            child.SetParent(_liveRoot.transform, false);

            Assert.That(LiveStageRoot.Create(_liveRoot.transform, new LiveSettingData(), new[] { child }), Is.Null);
            Assert.That(child.parent, Is.SameAs(_liveRoot.transform));
            Assert.That(LiveStageFrame.Current.IsIdentity, Is.True);
            var pixel = new Vector2(123.4f, 567.8f);
            Assert.That(LiveStageFrame.Current.ScreenToBase(pixel, WIDTH, HEIGHT), Is.EqualTo(pixel));
        }

        private static Vector2 Viewport(Vector4 clip) => new Vector2(clip.x / clip.w, clip.y / clip.w) * 0.5f + new Vector2(0.5f, 0.5f);

        private static void AssertClose(Vector2 actual, Vector2 expected)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(TOLERANCE));
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(TOLERANCE));
        }
    }
}
