using System;
using OpenSekai.Shared.Live.Simulation;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    // A single mesh for the entire highway, including the two views of the shared deck.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class DjBoard : MaskableGraphic
    {
        internal const float SIDE = .225f;
        private const float LINE = .19f;
        internal static readonly Color32 Mint = new(71, 243, 205, 255);
        internal static readonly Color32 Pink = new(255, 116, 160, 255);
        private DjArrangement _chart;
        private DjRun _run;
        private double _time;
        private int _first;
        private float _turn;
        private float _progress;
        private int _nextAuto;
        private readonly double[] _flash = new double[5];

        internal void Bind(DjArrangement chart, DjRun run)
        {
            _chart = chart;
            _run = run;
            _first = 0;
            Array.Fill(_flash, double.NegativeInfinity);
            raycastTarget = false;
        }

        internal void Flash(int lane) => _flash[lane] = Time.unscaledTimeAsDouble + .095;

        internal void Draw(double time, float turn, float progress, double autoTime)
        {
            _time = time;
            _turn += turn;
            _progress = Mathf.Clamp01(progress);
            while (_nextAuto < _chart.Notes.Count && _chart.Notes[_nextAuto].Start <= autoTime)
            {
                int lane = _chart.Notes[_nextAuto++].Lane;
                Flash(lane);
                if (lane == _chart.Keys) _turn += 1.2f;
            }
            SetVerticesDirty();
        }

        internal int Lane(float x) => x < SIDE || x >= 1 - SIDE ? _chart.Keys :
            Mathf.Clamp((int)((x - SIDE) * _chart.Keys / (1 - 2 * SIDE)), 0, _chart.Keys - 1);

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_chart == null) return;
            Rect r = rectTransform.rect;
            float w = r.width, h = r.height, line = h * LINE;
            float side = w * SIDE, step = (w - 2 * side) / _chart.Keys;
            double now = Time.unscaledTimeAsDouble;
            for (int i = 0; i < _chart.Keys; i++)
            {
                float x = side + i * step;
                Box(mesh, r, x + 2, 0, step - 4, h, new Color32(23, 35, 56, 255));
                float intensity = Mathf.Clamp01((float)(_flash[i] - now) / .095f);
                Box(mesh, r, x + 2, 0, step - 4, line, Color.Lerp(new Color32(36, 69, 84, 255), new Color32(27, 145, 138, 255), intensity));
                if (intensity > 0)
                    Box(mesh, r, x + 2, line, step - 4, h * .12f * intensity, new Color32(71, 243, 205, (byte)(90 * intensity)));
                Box(mesh, r, x + 2, line - 3, step - 4, 6, Mint);
            }
            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? side * .5f : w - side * .5f;
                float radius = Mathf.Min(side * .39f, line * .94f);
                var center = new Vector2(x, line);
                Box(mesh, r, x - 1, line, 2, h - line, new Color32(255, 116, 160, 55));
                Ring(mesh, r, center, radius, radius, new Color32(37, 29, 55, 255));
                Ring(mesh, r, center, radius, _flash[_chart.Keys] > now ? 14 : 4, Pink);
                for (int j = 1; j < 5; j++)
                    Ring(mesh, r, center, radius * (.36f + j * .115f), 2, new Color32(88, 57, 86, 255));
                Ring(mesh, r, center, radius * .31f, radius * .31f, Pink);
                Ring(mesh, r, center, radius * .09f, radius * .09f, new Color32(12, 18, 33, 255));
                Box(mesh, r, x - radius * 1.1f, line - 2, radius * .54f, 4, Pink);
                Box(mesh, r, x + radius * .56f, line - 2, radius * .54f, 4, Pink);
                float angle = _turn + (float)_time * 1.5f;
                Ring(mesh, r, center + new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * radius * .75f, 7, 7, Color.white);
            }

            Box(mesh, r, 0, h - 5, w, 5, new Color32(51, 68, 92, 255));
            Box(mesh, r, 0, h - 5, w * _progress, 5, Mint);
            var notes = _chart.Notes;
            while (_first < notes.Count && notes[_first].End < _time - .4) _first++;
            for (int i = _first; i < notes.Count && notes[i].Start <= _time + 1.35; i++)
            {
                var n = notes[i];
                var state = _run.State(i);
                if (state > DjGrade.Holding) continue;
                float y = state == DjGrade.Holding ? line : line + (float)(n.Start - _time) * h * .63f;
                float top = Mathf.Min(h, line + (float)(n.End - _time) * h * .63f);
                if (y > h || y < 0) continue;
                bool deck = n.Lane == _chart.Keys;
                float width = deck ? side * .57f : step - 18;
                for (int j = 0; j < (deck ? 2 : 1); j++)
                {
                    float x = deck ? (j == 0 ? side * .5f : w - side * .5f) : side + step * (n.Lane + .5f);
                    Color32 tint = deck ? Pink : Mint;
                    if (top > y)
                    {
                        var body = tint;
                        body.a = 100;
                        Box(mesh, r, x - width * .36f, y, width * .72f, top - y, body);
                        Box(mesh, r, x - width * .36f, top - 4, width * .72f, 4, tint);
                    }
                    Box(mesh, r, x - width * .5f, y - 10, width, 20, tint);
                    Box(mesh, r, x - width * .5f, y + 6, width, 4, Color.white);
                }
            }
        }

        private static void Box(VertexHelper mesh, Rect r, float x, float y, float width, float height, Color32 tint)
        {
            var p = r.min + new Vector2(x, y);
            Quad(mesh, p, p + new Vector2(0, height), p + new Vector2(width, height), p + new Vector2(width, 0), tint);
        }

        private static void Ring(VertexHelper mesh, Rect r, Vector2 center, float radius, float thickness, Color32 tint)
        {
            center += r.min;
            var prev = Vector2.up;
            for (int i = 1; i <= 64; i++)
            {
                float a = i * Mathf.PI / 32;
                var next = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                float inner = radius - thickness;
                Quad(mesh, center + prev * inner, center + prev * radius, center + next * radius, center + next * inner, tint);
                prev = next;
            }
        }

        private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 tint)
        {
            int k = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(k, k + 1, k + 2);
            mesh.AddTriangle(k, k + 2, k + 3);
        }
    }
}
