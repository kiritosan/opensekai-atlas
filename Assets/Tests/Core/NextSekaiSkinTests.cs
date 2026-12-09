using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.MaterialPacks;
using OpenSekai.NextSekai;

namespace OpenSekai.Tests.Core
{
    /// <summary>
    /// The dynamic stage drawn with the note skin's own art: every upstream sprite maps to a region of the skin atlas,
    /// the atlas files match <see cref="NextSekaiSkinLayout"/>, and <see cref="SonolusQuadBatch"/> puts note bodies,
    /// arrows and ribbons where the live view would.
    /// </summary>
    public class NextSekaiSkinTests
    {
        private const string ENGINE_DIRECTORY = "Assets/Game/Resources/NextSekai";
        private const string FIXTURE_DIRECTORY = "Tools/fixtures/next-sekai-stage";
        private const string ARROW_TABLE = "ArtSource/Tools/data/flick-arrows.csv";

        private static readonly string[] _atlasFiles =
        {
            "Assets/Game/Resources/live/note/custom01/textures/next_sekai.png",
            "Assets/Game/Resources/live/note/custom02/textures/next_sekai.png",
            "ArtSource/Notes/next_sekai.png",
            "ArtSource/NotesV2/next_sekai.png",
        };

        private static SonolusEngine _engine;

        [OneTimeSetUp]
        public void LoadEngine()
        {
            if (_engine != null) return;
            using (var play = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EnginePlay.bytes")))
            using (var configuration = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EngineConfiguration.bytes")))
            {
                _engine = SonolusEngine.Load(play, configuration,
                    File.ReadAllBytes(Path.Combine(ENGINE_DIRECTORY, "EngineRom.bytes")));
            }
        }

        [Test]
        public void RegionsFitTheAtlasWithoutOverlapping()
        {
            var regions = Enumerable.Range(0, NextSekaiSkinLayout.RegionCount).Select(NextSekaiSkinLayout.RegionAt).ToArray();
            int gutter = NextSekaiSkinLayout.GUTTER;
            for (int i = 0; i < regions.Length; i++)
            {
                var a = regions[i];
                NextSekaiSkinLayout.SizeOf(i, out int width, out int height);
                Assert.That((a.Width, a.Height), Is.EqualTo((width, height)), $"region {i}");
                Assert.That(a.X, Is.GreaterThanOrEqualTo(gutter), $"region {i}");
                Assert.That(a.Y, Is.GreaterThanOrEqualTo(gutter), $"region {i}");
                Assert.That(a.X + a.Width + gutter, Is.LessThanOrEqualTo(NextSekaiSkinLayout.WIDTH), $"region {i}");
                Assert.That(a.Y + a.Height + gutter, Is.LessThanOrEqualTo(NextSekaiSkinLayout.HEIGHT), $"region {i}");
                for (int j = 0; j < i; j++)
                {
                    var b = regions[j];
                    bool apart = a.X + a.Width + gutter <= b.X || b.X + b.Width + gutter <= a.X ||
                                 a.Y + a.Height + gutter <= b.Y || b.Y + b.Height + gutter <= a.Y;
                    Assert.That(apart, Is.True, $"regions {j} and {i} touch");
                }
            }
        }

        [Test]
        public void ArrowSizesMatchTheArtTable()
        {
            var rows = File.ReadAllLines(ARROW_TABLE).Skip(1).Where(line => line.Trim().Length > 0)
                .Select(line => line.Split(',')).ToArray();
            Assert.That(rows, Has.Length.EqualTo(2 * NextSekaiSkinLayout.ARROW_SIZES));
            foreach (var row in rows)
            {
                bool diagonal = row[0].EndsWith("_diagonal", StringComparison.Ordinal);
                int size = int.Parse(row[0].Substring(0, 2));
                foreach (bool critical in new[] { false, true })
                {
                    var region = NextSekaiSkinLayout.Arrow(size, diagonal, critical);
                    Assert.That((region.Width, region.Height), Is.EqualTo((int.Parse(row[1]), int.Parse(row[2]))), row[0]);
                }
            }
        }

        [Test]
        public void AtlasFilesHaveTheLayoutSize()
        {
            byte[] first = null;
            foreach (string file in _atlasFiles)
            {
                byte[] bytes = File.ReadAllBytes(file);

                // PNG: an 8-byte signature, then the IHDR chunk with the width and height, big-endian.
                Assert.That(Ascii(bytes, 12, 4), Is.EqualTo("IHDR"), file);
                Assert.That(BigEndian(bytes, 16), Is.EqualTo(NextSekaiSkinLayout.WIDTH), file);
                Assert.That(BigEndian(bytes, 20), Is.EqualTo(NextSekaiSkinLayout.HEIGHT), file);
                first = first ?? bytes;
            }

            // The skins ship what ArtSource/Tools generated (Tools/apply-paint-kit.ps1 copies it over).
            CollectionAssert.AreEqual(File.ReadAllBytes(_atlasFiles[2]), File.ReadAllBytes(_atlasFiles[0]));
            CollectionAssert.AreEqual(File.ReadAllBytes(_atlasFiles[3]), File.ReadAllBytes(_atlasFiles[1]));
        }

        [Test]
        public void EverySpriteTheEngineNeedsIsDrawn()
        {
            var missing = new List<string>();
            foreach (string name in _engine.SpriteNames)
            {
                var style = SonolusSpriteStyle.For(name);
                if (style.Kind == SonolusSpriteKind.Hidden) continue;
                if (style.IsDrawn)
                {
                    Assert.That(style.Region, Is.InRange(0, NextSekaiSkinLayout.RegionCount - 1), name);
                    var region = NextSekaiSkinLayout.RegionAt(style.Region);
                    Assert.That(style.X0, Is.InRange(0f, region.Width), name);
                    Assert.That(style.X1, Is.InRange(0f, region.Width), name);
                    Assert.That(style.Y0, Is.InRange(0f, region.Height), name);
                    Assert.That(style.Y1, Is.InRange(0f, region.Height), name);
                    Assert.That(style.A, Is.GreaterThan(0f), name);
                    continue;
                }

                // Previews, the plain standard sprites and whole-note sprites have stand-ins upstream.
                if (name.Contains("Preview") || name.StartsWith("#", StringComparison.Ordinal)) continue;
                if (name.EndsWith(" Basic", StringComparison.Ordinal) || name == "Sekai Stage") continue;
                missing.Add(name);
            }

            Assert.That(missing, Is.Empty);
        }

        // A level's note styles (sekai/lib/note_style.py) recolour a note from its luminance while keeping its shape.
        [Test]
        public void StyledNotesKeepTheirShapeAndRecolourInAllEightColours()
        {
            var red = SonolusSpriteStyle.For("Sekai Normal Note Left Red");
            Assert.That((SkinPiece)red.Region, Is.EqualTo(SkinPiece.TapNote));
            Assert.That(red.Kind, Is.EqualTo(SonolusSpriteKind.BodyLeft));
            Assert.That(red.Recolor, Is.True);
            Assert.That(red.R, Is.GreaterThan(0.9f));

            var green = SonolusSpriteStyle.For("Sekai Critical Flick Note Middle Green");
            Assert.That((SkinPiece)green.Region, Is.EqualTo(SkinPiece.CriticalNote));
            Assert.That(green.Recolor, Is.True);
            Assert.That(green.G, Is.GreaterThan(0.9f));

            var neutral = SonolusSpriteStyle.For("Sekai Slide Note Left Neutral");
            Assert.That((SkinPiece)neutral.Region, Is.EqualTo(SkinPiece.HoldNote));
            Assert.That(neutral.Recolor, Is.True, "neutral is greyscale/white, not the note's default colour");
            Assert.That((neutral.R, neutral.G, neutral.B), Is.EqualTo((0.5f, 0.5f, 0.5f)));

            var black = SonolusSpriteStyle.For("Sekai Flick Note Middle Black");
            Assert.That((SkinPiece)black.Region, Is.EqualTo(SkinPiece.FlickNote));
            Assert.That(black.Recolor, Is.True);
            Assert.That((black.R, black.G, black.B), Is.EqualTo((0.16f, 0.16f, 0.16f)));

            var plain = SonolusSpriteStyle.For("Sekai Normal Note Left");
            Assert.That(plain.Recolor, Is.False);

            var trace = SonolusSpriteStyle.For("Sekai Normal Trace Note Right Green");
            Assert.That(trace.Slim, Is.True);
            Assert.That(trace.Recolor, Is.True);

            var arrowYellow = SonolusSpriteStyle.For("Sekai Flick Arrow Up 3 Yellow");
            Assert.That(arrowYellow.IsDrawn, Is.True);
            Assert.That(arrowYellow.Region, Is.EqualTo(NextSekaiSkinLayout.ArrowIndex(3, false, false)));
            Assert.That(arrowYellow.Recolor, Is.True);
            var arrowNeutral = SonolusSpriteStyle.For("Sekai Flick Arrow Up 4 Neutral");
            Assert.That(arrowNeutral.Recolor, Is.True);
            Assert.That((arrowNeutral.R, arrowNeutral.G, arrowNeutral.B), Is.EqualTo((0.5f, 0.5f, 0.5f)));

            var diamondBlack = SonolusSpriteStyle.For("Sekai Critical Slide Diamond Black");
            Assert.That((SkinPiece)diamondBlack.Region, Is.EqualTo(SkinPiece.CriticalNode));
            Assert.That(diamondBlack.Recolor, Is.True);
            Assert.That((diamondBlack.R, diamondBlack.G, diamondBlack.B), Is.EqualTo((0.16f, 0.16f, 0.16f)));
            Assert.That(SonolusSpriteStyle.For("Sekai Diamond Green").Recolor, Is.False, "legacy default name stays untinted");

            var connNormal = SonolusSpriteStyle.For("Sekai Normal Active Slide Connection Normal Black");
            var connActive = SonolusSpriteStyle.For("Sekai Normal Active Slide Connection Active Black");
            Assert.That(connNormal.Recolor, Is.True);
            Assert.That(connActive.Recolor, Is.True);
            Assert.That(connActive.Y0, Is.LessThan(connNormal.Y0), "styled active connection still selects the held band");

            var guideNeutral = SonolusSpriteStyle.For("Sekai Guide Neutral");
            var guideBlack = SonolusSpriteStyle.For("Sekai Guide Black");
            Assert.That(guideNeutral.A, Is.EqualTo(1f), "guide alpha comes from the engine's draw call");
            Assert.That(guideBlack.A, Is.EqualTo(1f));
            Assert.That((guideBlack.R, guideBlack.G, guideBlack.B), Is.EqualTo((0f, 0f, 0f)));

            Assert.That(SonolusSkinMap.LayerOf("Sekai Normal Note Left Red"), Is.EqualTo(SonolusDrawLayer.Note));
            Assert.That(SonolusSkinMap.LayerOf("Sekai Slide Note Middle Neutral"), Is.EqualTo(SonolusDrawLayer.Note));
        }

        [Test]
        public void PackNoteSlotsEachReplaceTheirOwnRegion()
        {
            IReadOnlyList<NextSekaiSkinSlot> slots = NextSekaiSkinSlots.All;
            Assert.That(slots.Select(s => s.Key), Is.Unique);
            Assert.That(slots.Select(s => s.Region), Is.Unique);
            foreach (NextSekaiSkinSlot slot in slots)
            {
                Assert.That(MaterialNoteSlots.HasSlot(slot.Key), slot.Key);
                bool cell = slot.Region <= (int)SkinPiece.DamageNote;
                Assert.That(slot.Cell, Is.EqualTo(cell), slot.Key);
            }

            // Every note piece but the damage trace node, which has no slot, and every arrow.
            var covered = new HashSet<int>(slots.Select(s => s.Region));
            for (int piece = (int)SkinPiece.CriticalNote; piece <= (int)SkinPiece.SimultaneousLine; piece++)
            {
                if (piece == (int)SkinPiece.DamageNode) continue;
                Assert.That(covered, Does.Contain(piece), ((SkinPiece)piece).ToString());
            }

            int arrows = Enum.GetValues(typeof(SkinPiece)).Length;
            for (int region = arrows; region < NextSekaiSkinLayout.RegionCount; region++)
            {
                Assert.That(covered, Does.Contain(region), $"arrow region {region}");
            }

            // The upward arrows only: downward ones are drawn by turning these over.
            Assert.That(slots.Any(s => s.Key.EndsWith("_down", StringComparison.Ordinal)), Is.False);
        }

        [Test]
        public void NoteSpritesUseTheirKindsCell()
        {
            Assert.That(Cell("Sekai Normal Note Left"), Is.EqualTo(SkinPiece.TapNote));
            Assert.That(Cell("Sekai Critical Note Middle"), Is.EqualTo(SkinPiece.CriticalNote));
            Assert.That(Cell("Sekai Flick Note Right"), Is.EqualTo(SkinPiece.FlickNote));
            Assert.That(Cell("Sekai Down Flick Note Left"), Is.EqualTo(SkinPiece.FlickNote));
            Assert.That(Cell("Sekai Slide Note Left"), Is.EqualTo(SkinPiece.HoldNote));
            Assert.That(Cell("Sekai Critical Slide Note Left"), Is.EqualTo(SkinPiece.CriticalNote));
            Assert.That(Cell("Sekai Normal Trace Note Left"), Is.EqualTo(SkinPiece.TraceNote));
            Assert.That(Cell("Sekai Critical Trace Note Left"), Is.EqualTo(SkinPiece.CriticalTraceNote));
            Assert.That(Cell("Sekai Trace Flick Note Left"), Is.EqualTo(SkinPiece.FlickTraceNote));
            Assert.That(Cell("Sekai Damage Note Middle"), Is.EqualTo(SkinPiece.DamageNote));
            Assert.That(SonolusSpriteStyle.For("Sekai Normal Trace Note Left").Slim, Is.True);
            Assert.That(SonolusSpriteStyle.For("Sekai Normal Note Left").Slim, Is.False);

            var arrow = SonolusSpriteStyle.For("Sekai Critical Flick Arrow Down Left 3");
            Assert.That(arrow.Region, Is.EqualTo(NextSekaiSkinLayout.ArrowIndex(3, diagonal: true, critical: true)));
            Assert.That(arrow.V0, Is.GreaterThan(arrow.V1), "a down arrow is the up arrow turned over");
        }

        [Test]
        public void ResliceKeepsTheSkinsEndWidth([Values(1.0, 2.0, 6.0, 12.0)] double lanes)
        {
            Reslice(lanes, slim: false, out double left, out double middle, out double right, out double endShare);
            Assert.That(left, Is.EqualTo(SonolusSkinGeometry.BODY_END_LANES).Within(1e-9));
            Assert.That(right, Is.EqualTo(SonolusSkinGeometry.BODY_END_LANES).Within(1e-9));
            Assert.That(middle, Is.EqualTo(lanes - 2 * SonolusSkinGeometry.BODY_END_LANES).Within(1e-9));
            Assert.That(endShare, Is.EqualTo(1));

            Reslice(lanes, slim: true, out left, out _, out right, out _);
            Assert.That(left, Is.EqualTo(SonolusSkinGeometry.BODY_END_LANES).Within(1e-9), "slim");
            Assert.That(right, Is.EqualTo(SonolusSkinGeometry.BODY_END_LANES).Within(1e-9), "slim");
        }

        [Test]
        public void ResliceSplitsANarrowBodyInHalf()
        {
            Reslice(0.5, slim: false, out double left, out double middle, out double right, out double endShare);
            Assert.That(left, Is.EqualTo(0.25).Within(1e-9));
            Assert.That(right, Is.EqualTo(0.25).Within(1e-9));
            Assert.That(middle, Is.EqualTo(0).Within(1e-9));
            Assert.That(endShare, Is.EqualTo(0.25 / SonolusSkinGeometry.BODY_END_LANES).Within(1e-9));
        }

        [Test]
        public void BatchCutsAWholeBodyIntoTheSkinsSlices()
        {
            var names = new[] { "Sekai Normal Note Left", "Sekai Normal Note Middle", "Sekai Normal Note Right", "Sekai Guide Green" };
            var batch = new SonolusQuadBatch(names);
            DrawBody(batch, 0, 3, 0.25, z: 1);
            batch.Sort();
            Assert.That(batch.Count, Is.EqualTo(3));

            // The ends come out as wide as notes.png's, glow included past the body's edge.
            double glow = SonolusSkinMap.BODY_GLOW / SonolusSkinMap.LANE_PIXELS;
            Assert.That(batch.Corners[0], Is.EqualTo(-glow).Within(1e-4));
            Assert.That(batch.Corners[6], Is.EqualTo(SonolusSkinGeometry.BODY_END_LANES).Within(1e-4));
            Assert.That(batch.Corners[8 + 0], Is.EqualTo(SonolusSkinGeometry.BODY_END_LANES).Within(1e-4));
            Assert.That(batch.Corners[8 + 6], Is.EqualTo(3 - SonolusSkinGeometry.BODY_END_LANES).Within(1e-4));
            Assert.That(batch.Corners[16 + 6], Is.EqualTo(3 + glow).Within(1e-4));

            // The cell's rows 1 to 187 stand around the body's rows 50 to 133, which fill the quad's height.
            double unit = 1.0 / (SonolusSkinMap.BODY_BOTTOM - SonolusSkinMap.BODY_TOP);
            Assert.That(batch.Corners[1], Is.EqualTo(-(187 - SonolusSkinMap.BODY_BOTTOM) * unit).Within(1e-4));
            Assert.That(batch.Corners[3], Is.EqualTo(1 + (SonolusSkinMap.BODY_TOP - 1) * unit).Within(1e-4));

            // Texture rectangles: the left end, the stretched middle and the right end of the tap note cell.
            var cell = NextSekaiSkinLayout.Of(SkinPiece.TapNote);
            float texel = 1f / NextSekaiSkinLayout.WIDTH;
            Assert.That(batch.TextureRects[0], Is.EqualTo((cell.X + SonolusSkinMap.BODY_LEFT - SonolusSkinMap.BODY_GLOW) * texel).Within(1e-6));
            Assert.That(batch.TextureRects[4], Is.EqualTo((cell.X + SonolusSkinMap.BODY_LEFT + SonolusSkinMap.BODY_END) * texel).Within(1e-6));
            Assert.That(batch.TextureRects[10], Is.EqualTo((cell.X + SonolusSkinMap.BODY_RIGHT + SonolusSkinMap.BODY_GLOW) * texel).Within(1e-6));
        }

        // The body's cell reaches far past its rows, so weights of the extended quad would move the rows that stand on the
        // judgement line, and the node beside them, a tenth of the body's height apart: bodies are laid on flat.
        [Test]
        public void BatchLaysNoteBodiesFlatAndEverythingElseInPerspective()
        {
            var names = new[] { "Sekai Normal Note Left", "Sekai Normal Note Middle", "Sekai Normal Note Right", "Sekai Guide Green" };
            var batch = new SonolusQuadBatch(names);
            DrawBody(batch, 0, 3, 0.25, z: 1);
            batch.Draw(3, 0, 0, 0, 1, 1, 1, 1, 0, 2, 1);
            batch.Sort();
            Assert.That(batch.Count, Is.EqualTo(4));
            Assert.That(batch.Flat.Take(3), Is.All.True);
            Assert.That(batch.Flat[3], Is.False);
        }

        [Test]
        public void BatchDrawsStraySlicesAndSortsByDepthKeepingCallOrder()
        {
            var names = new[] { "Sekai Normal Note Left", "Sekai Normal Note Middle", "Sekai Normal Note Right", "Sekai Guide Green" };
            var batch = new SonolusQuadBatch(names);
            batch.Draw(3, 0, 0, 0, 1, 1, 1, 1, 0, 5, 1);
            batch.Draw(0, 0, 0, 0, 1, 0.25, 1, 0.25, 0, 2, 1);
            batch.Draw(3, 0, 0, 0, 1, 1, 1, 1, 0, 5, 0.5);
            DrawBody(batch, 0, 2, 0.25, z: 2);
            batch.Draw(2, 0, 0, 0, 1, 0.25, 1, 0.25, 0, 1, 1);
            batch.Draw(3, 0, 0, 0, 1, 1, 1, 1, 0, 0, 0);
            batch.Sort();

            // A guide, a lone left slice, a guide, a body of three and a lone right slice; the clear guide is skipped.
            Assert.That(batch.Count, Is.EqualTo(7));
            var order = batch.Order.Take(batch.Count).ToArray();
            Assert.That(order, Is.EqualTo(new[] { 6, 1, 3, 4, 5, 0, 2 }));
            Assert.That(batch.Colors[2 * 4 + 3], Is.EqualTo(Math.Round(255 * 0.5)).Within(1));
        }

        [Test]
        public void BatchDrawsHoldRibbonsUnderTheNotesOfTheSameDepth()
        {
            // The engine gives nearly every sprite the same z, and a level lists its hold bodies after its notes.
            var names = new[]
            {
                "#JUDGMENT_LINE", "Sekai Normal Slide Diamond", "Sekai Normal Active Slide Connection Normal", "Sekai Guide Green",
                "Sekai Flick Arrow Up 2",
            };
            var batch = new SonolusQuadBatch(names);
            batch.Draw(0, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // quad 0: the line, before every note
            batch.Draw(1, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 1: a node
            batch.Draw(2, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 2: a ribbon after it
            batch.Draw(4, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 3: a flick arrow
            batch.Draw(3, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 4: a guide after it
            batch.Draw(2, 0, 0, 0, 1, 1, 1, 1, 0, 20, 1); // 5: a ribbon in front by depth
            batch.Draw(1, 0, 0, 0, 1, 1, 1, 1, 0, 12, 1); // 6: a node behind by depth
            batch.Sort();

            Assert.That(batch.LayerOfQuad(0), Is.EqualTo(SonolusDrawLayer.Stage));
            Assert.That(batch.LayerOfQuad(1), Is.EqualTo(SonolusDrawLayer.Note));
            Assert.That(batch.LayerOfQuad(2), Is.EqualTo(SonolusDrawLayer.Ribbon));
            Assert.That(batch.LayerOfQuad(4), Is.EqualTo(SonolusDrawLayer.Ribbon));

            // Depth still decides first; at depth 16 the line stays first, the two ribbons come up to the first note in
            // their own order, and the node and the arrow keep theirs.
            var order = batch.Order.Take(batch.Count).ToArray();
            Assert.That(order, Is.EqualTo(new[] { 6, 0, 2, 4, 1, 3, 5 }));
        }

        // Upstream draws a held hold's body twice, in the normal band and over it in the held band, the alphas
        // crossfading; the live view draws one layer whose colour moves between the bands. The held piece is folded
        // into the normal piece at the same corners: the two layers' combined alpha, and the row where the bands meet,
        // in the held layer's share.
        [Test]
        public void BatchFoldsAHeldRibbonIntoTheNormalPieceUnderIt()
        {
            var names = new[]
            {
                "Sekai Critical Active Slide Connection Normal", "Sekai Critical Active Slide Connection Active",
                "Sekai Normal Active Slide Connection Active",
            };
            var batch = new SonolusQuadBatch(names);
            SkinRegion line = NextSekaiSkinLayout.Of(SkinPiece.HoldLine);
            float RowV(float row) => 1f - (line.Y + row) / NextSekaiSkinLayout.HEIGHT;

            batch.Draw(0, 0, 0, 0, 1, 1, 1, 1, 0, 16, 0.8); // the normal piece
            batch.Draw(1, 0, 0, 0, 1, 1, 1, 1, 0, 16, 0.6); // the held piece over it: together 0.92, the held 0.6 of it
            Assert.That(batch.Count, Is.EqualTo(1));
            Assert.That(batch.TextureRects[1], Is.EqualTo(RowV(12.5f - 0.6f / 0.92f)).Within(1e-5), "between the critical bands");
            Assert.That(batch.TextureRects[3], Is.EqualTo(batch.TextureRects[1]));
            Assert.That(batch.Colors[3], Is.EqualTo(Math.Round(255 * 0.92)).Within(1), "the two layers' alpha");

            batch.Draw(0, 0, 0, 0, 1, 1, 1, 1, 0, 16, 0.5);
            batch.Draw(1, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // the held layer covers all: the held band's last row
            Assert.That(batch.Count, Is.EqualTo(2));
            Assert.That(batch.TextureRects[4 + 1], Is.EqualTo(RowV(11.5f)).Within(1e-6));
            Assert.That(batch.Colors[4 + 3], Is.EqualTo(255));

            batch.Draw(0, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1);
            batch.Draw(1, 0, 0, 0, 2, 1, 2, 1, 0, 16, 1); // elsewhere
            batch.Draw(0, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1);
            batch.Draw(2, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // another kind's held band
            batch.Draw(0, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1);
            batch.Draw(1, 0, 0, 0, 1, 1, 1, 1, 0, 20, 1); // another depth
            Assert.That(batch.Count, Is.EqualTo(8), "each drawn as it was called");
            Assert.That(batch.TextureRects[2 * 4 + 1], Is.EqualTo(RowV(15f)).Within(1e-6), "the critical band's own rows");
        }

        [Test]
        public void BatchLeavesTheOrderAloneWhereRibbonsAreAlreadyUnderTheNotesOrThereAreNone()
        {
            var names = new[] { "#JUDGMENT_LINE", "Sekai Normal Slide Diamond", "Sekai Normal Active Slide Connection Normal" };
            var batch = new SonolusQuadBatch(names);
            batch.Draw(0, 0, 0, 0, 1, 1, 1, 1, 0, 1, 1); // depth 1: the line, then a ribbon: no note
            batch.Draw(2, 0, 0, 0, 1, 1, 1, 1, 0, 1, 1);
            batch.Draw(2, 0, 0, 0, 1, 1, 1, 1, 0, 2, 1); // depth 2: a ribbon already under a node
            batch.Draw(1, 0, 0, 0, 1, 1, 1, 1, 0, 2, 1);
            batch.Draw(2, 0, 0, 0, 1, 1, 1, 1, 0, 3, 1); // depth 3: ribbons only
            batch.Draw(2, 0, 0, 0, 1, 1, 1, 1, 0, 3, 1);
            batch.Draw(0, 0, 0, 0, 1, 1, 1, 1, 0, 4, 1); // depth 4: the line, then a node: no ribbon
            batch.Draw(1, 0, 0, 0, 1, 1, 1, 1, 0, 4, 1);
            batch.Sort();

            var order = batch.Order.Take(batch.Count).ToArray();
            Assert.That(order, Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }));
        }

        // A level without stage entities has the engine draw its default stage after every note and hold body of the
        // same depth; as in the live view, the lane floor, the dividers, the borders and the judgement line lie under
        // the stage cover, which lies under the appearance line, ribbons and notes (matching upstream's layers.cover).
        [Test]
        public void BatchDrawsTheStageUnderTheNotesAndRibbonsOfTheSameDepth()
        {
            var names = new[]
            {
                "Sekai Normal Slide Diamond", "Sekai Normal Active Slide Connection Normal", "#SIMULTANEOUS_CONNECTION_NEUTRAL",
                "Sekai Lane Background", "Sekai Lane Divider", "Sekai Judgment Center Purple", "#STAGE_COVER",
            };
            var batch = new SonolusQuadBatch(names);
            batch.Draw(0, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // quad 0: a node
            batch.Draw(1, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 1: a hold body
            batch.Draw(2, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 2: a simultaneous line
            batch.Draw(3, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 3: the lane floor
            batch.Draw(4, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 4: a divider
            batch.Draw(5, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 5: the judgement line
            batch.Draw(6, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1); // 6: the cover
            batch.Sort();

            // The floor and the divider are cut in strips along the depth; the runs of layers are what counts.
            var runs = new List<SonolusDrawLayer>();
            foreach (int quad in batch.Order.Take(batch.Count))
            {
                SonolusDrawLayer layer = batch.LayerOfQuad(quad);
                if (runs.Count == 0 || runs[runs.Count - 1] != layer) runs.Add(layer);
            }

            Assert.That(runs, Is.EqualTo(new[] { SonolusDrawLayer.Stage, SonolusDrawLayer.Cover, SonolusDrawLayer.Ribbon, SonolusDrawLayer.Note }));
        }

        // A level without stages draws the engine's default stage, whose judgement line is purple by fiat: it is the
        // live view's own line, untinted. A level with stages chose its purple, which stays purple; other colours tint.
        [Test]
        public void OnlyTheDefaultStagesPurpleJudgementLineIsTheLiveViewsOwn()
        {
            var names = new List<string>();
            foreach (string piece in new[] { "Background", "Center", "Edge", "Single Line" })
            {
                names.Add($"Sekai Judgment {piece} Purple");
                names.Add($"Sekai Judgment {piece} Red");
            }

            var levelStages = new SonolusQuadBatch(names);
            var defaultStage = new SonolusQuadBatch(names, defaultStage: true);
            for (int i = 0; i < names.Count; i += 2)
            {
                string piece = names[i];
                var plain = SonolusSpriteStyle.For(SonolusSkinMap.OnDefaultStage(piece));
                Assert.That(SonolusSkinMap.OnDefaultStage(piece), Does.Not.EndWith("Purple"), piece);
                SonolusSpriteStyle chosen = levelStages.StyleOf(i), byDefault = defaultStage.StyleOf(i);
                Assert.That(chosen.G, Is.LessThan(byDefault.G), piece + ": a level's purple is purple");
                Assert.That((byDefault.R, byDefault.G, byDefault.B, byDefault.A), Is.EqualTo((plain.R, plain.G, plain.B, plain.A)), piece);
                Assert.That(defaultStage.StyleOf(i + 1).G, Is.EqualTo(levelStages.StyleOf(i + 1).G), names[i + 1] + " is unchanged");
            }

            Assert.That(SonolusSkinMap.OnDefaultStage("Sekai Lane Background Purple"), Is.EqualTo("Sekai Lane Background Purple"));
            Assert.That(SonolusSkinMap.OnDefaultStage("Sekai Normal Note Left Purple"), Is.EqualTo("Sekai Normal Note Left Purple"));
        }

        // The border at the judgement line's ends is a piece of its own that only a pack has art for, so a built-in line
        // has none, and it is the last piece of the atlas, which leaves the others where they were.
        [Test]
        public void TheJudgementLinesEndBorderIsAPiecePacksFill()
        {
            var edge = SonolusSpriteStyle.For("Sekai Judgment Edge Left Purple");
            Assert.That(edge.Region, Is.EqualTo((int)SkinPiece.JudgeEdge));
            Assert.That(NextSekaiSkinSlots.Stage.Select(slot => slot.Region), Does.Contain((int)SkinPiece.JudgeEdge));
            Assert.That((int)SkinPiece.JudgeEdge, Is.EqualTo((int)SkinPiece.JudgeTick + 1));
            SkinRegion tick = NextSekaiSkinLayout.Of(SkinPiece.JudgeTick), last = NextSekaiSkinLayout.Of(SkinPiece.JudgeEdge);
            Assert.That(last.Y >= tick.Y, Is.True, "below the pieces that were there");
        }

        [TestCase("arc-test")]
        [TestCase("lane-color-demo")]
        public void ALevelWithAStageEntityHasStages(string fixture)
        {
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, fixture, "level-data.json.gz")))
            {
                Assert.That(SonolusLevel.Load(stream).HasStages, Is.True);
            }
        }

        // Stage events alone do not make a stage: the engine still draws its default one.
        [Test]
        public void ALevelWithoutAStageEntityHasNone()
        {
            var level = new SonolusLevel(0, new[]
            {
                new SonolusLevelEntity("Initialization", null, Array.Empty<SonolusLevelValue>()),
                new SonolusLevelEntity("StageStyleChange", null, Array.Empty<SonolusLevelValue>()),
            });
            Assert.That(level.HasStages, Is.False);
        }

        [TestCase("Sekai Normal Note Left", SonolusDrawLayer.Note)]
        [TestCase("Sekai Critical Flick Note Middle", SonolusDrawLayer.Note)]
        [TestCase("Sekai Normal Slide Note Right", SonolusDrawLayer.Note)]
        [TestCase("Sekai Critical Trace Diamond", SonolusDrawLayer.Note)]
        [TestCase("Sekai Flick Arrow Up Left 6", SonolusDrawLayer.Note)]
        [TestCase("Sekai Normal Active Slide Connection Active", SonolusDrawLayer.Ribbon)]
        [TestCase("Sekai Critical Active Slide Connection Normal", SonolusDrawLayer.Ribbon)]
        [TestCase("Sekai Guide Yellow", SonolusDrawLayer.Ribbon)]
        [TestCase("Sekai Lane Background", SonolusDrawLayer.Stage)]
        [TestCase("Sekai Lane Divider", SonolusDrawLayer.Stage)]
        [TestCase("Sekai Stage Border", SonolusDrawLayer.Stage)]
        [TestCase("Sekai Judgment Center Green", SonolusDrawLayer.Stage)]
        [TestCase("#SIMULTANEOUS_CONNECTION_NEUTRAL", SonolusDrawLayer.Ribbon)]
        [TestCase("#JUDGMENT_LINE", SonolusDrawLayer.Stage)]
        [TestCase("#STAGE_COVER", SonolusDrawLayer.Cover)]
        public void SpritesBelongToTheLayerTheirNameSays(string name, SonolusDrawLayer layer)
        {
            Assert.That(SonolusSkinMap.LayerOf(name), Is.EqualTo(layer));
        }

        [Test]
        public void BatchLaysStagePiecesOutAlongTheirDepth()
        {
            var batch = new SonolusQuadBatch(new[] { "Sekai Lane Background" });
            batch.SetStageDepths(0.0, 3.0);
            batch.Draw(0, -1, 0, -1, 3, 1, 3, 1, 0, 0, 1);
            batch.Sort();
            Assert.That(batch.Count, Is.EqualTo(SonolusQuadBatch.STAGE_STRIPS));

            // Each strip's rows are the depths at its edges: depth 3 at the bottom, 0 at the top, so depth d at y 3 - d
            // and the art's judgement line (depth 1) at y 2. Past the art's last row the strips repeat it.
            var floor = NextSekaiSkinLayout.Of(SkinPiece.StageFloor);
            const float ROWS = NextSekaiSkinLayout.STAGE_ROWS;
            for (int k = 0; k < batch.Count; k++)
            {
                double y = 3.0 * k / SonolusQuadBatch.STAGE_STRIPS;
                Assert.That(batch.Corners[k * 8 + 1], Is.EqualTo(y).Within(1e-5));
                double row = Math.Max(0.5, Math.Min(ROWS - 0.5, (3.0 - y) / NextSekaiSkinLayout.STAGE_DEPTH * ROWS));
                float v = 1f - (float)(floor.Y + row) / NextSekaiSkinLayout.HEIGHT;
                Assert.That(batch.TextureRects[k * 4 + 1], Is.EqualTo(v).Within(1e-6), $"strip {k}");
            }
        }

        [Test]
        public void BatchKeepsTheJudgementLinesEndsAtTheirShape()
        {
            var batch = new SonolusQuadBatch(new[] { "Sekai Judgment Background", "Sekai Judgment Gradient Neutral" });
            const float SLAB = NextSekaiSkinLayout.BAR_SLAB, MARGIN = NextSekaiSkinLayout.BAR_MARGIN, CAP = NextSekaiSkinLayout.BAR_CAP;

            // A line ten units long and 0.83 high: a texture pixel is 0.01 units either way.
            batch.Draw(0, 0, 0, 0, SLAB * 0.01, 10, SLAB * 0.01, 10, 0, 0, 1);
            batch.Draw(1, 0, 0, 0, 1, 10, 1, 10, 0, 0, 1);
            batch.Sort();
            Assert.That(batch.Count, Is.EqualTo(3), "the gradient is part of the line's art");
            Assert.That(batch.HasSprite(1), Is.True);
            Assert.That(batch.Corners[0], Is.EqualTo(-MARGIN * 0.01).Within(1e-4));
            Assert.That(batch.Corners[6], Is.EqualTo((CAP - MARGIN) * 0.01).Within(1e-4));
            Assert.That(batch.Corners[16 + 6], Is.EqualTo(10 + MARGIN * 0.01).Within(1e-4));
            Assert.That(batch.Corners[1], Is.EqualTo(-MARGIN * 0.01).Within(1e-4));
            var bar = NextSekaiSkinLayout.Of(SkinPiece.JudgeBar);
            float texel = 1f / NextSekaiSkinLayout.WIDTH;
            Assert.That(batch.TextureRects[2], Is.EqualTo((bar.X + CAP) * texel).Within(1e-6));
            Assert.That(batch.TextureRects[4 + 2], Is.EqualTo((bar.X + CAP + NextSekaiSkinLayout.BAR_MIDDLE) * texel).Within(1e-6));

            // Half a unit long: the two ends meet in the middle with no stretched part.
            batch.Clear();
            batch.Draw(0, 0, 0, 0, SLAB * 0.01, 0.5, SLAB * 0.01, 0.5, 0, 0, 1);
            batch.Sort();
            Assert.That(batch.Count, Is.EqualTo(2));
            Assert.That(batch.Corners[6], Is.EqualTo(0.25).Within(1e-4));
            Assert.That(batch.TextureRects[2], Is.EqualTo((bar.X + MARGIN + 25) * texel).Within(1e-6));
        }

        [Test]
        public void RibbonsKeepTheirRailsInsideTheirLanesAtThePlayersOpacity()
        {
            var batch = new SonolusQuadBatch(new[] { "Sekai Normal Active Slide Connection Normal" }, 0.5f);
            batch.Draw(0, 0, 0, 0, 1, 3, 1, 3, 0, 0, 1);
            batch.Sort();
            Assert.That(batch.Count, Is.EqualTo(1));
            Assert.That(batch.Corners[0], Is.EqualTo(0).Within(1e-6));
            Assert.That(batch.Corners[6], Is.EqualTo(3).Within(1e-6));

            // The rails (longNoteLine.png x 34 to 38 and 268 to 272) start at the quad's edges.
            var line = NextSekaiSkinLayout.Of(SkinPiece.HoldLine);
            float texel = 1f / NextSekaiSkinLayout.WIDTH;
            Assert.That(batch.TextureRects[0], Is.EqualTo((line.X + 33.5f) * texel).Within(1e-6));
            Assert.That(batch.TextureRects[2], Is.EqualTo((line.X + 272.5f) * texel).Within(1e-6));
            Assert.That(batch.Colors[3], Is.EqualTo(128).Within(1));
        }

        [Test]
        public void SlotEffectsCanBeHiddenWithoutFallback()
        {
            string[] names =
            {
                "Sekai Slot Glow Normal",
                "Sekai Normal Slide Slot Glow",
                "Sekai Critical Slide Slot Glow Cyan",
                "Sekai Slot Normal",
                "Sekai Slot Critical Slide",
                "Sekai Normal Note Left",
            };

            var hidden = new SonolusQuadBatch(names, hideSlotEffects: true);
            for (int i = 0; i < 5; i++)
            {
                Assert.That(hidden.HasSprite(i), Is.True, names[i]);
                hidden.Draw(i, 0, 0, 0, 1, 1, 1, 1, 0, 16, 0.8);
            }

            hidden.Sort();
            Assert.That(hidden.Count, Is.EqualTo(0));

            hidden.Draw(5, 0, 0, 0, 1, 1, 1, 1, 0, 16, 1);
            hidden.Sort();
            Assert.That(hidden.Count, Is.EqualTo(1));

            var shown = new SonolusQuadBatch(names);
            for (int i = 0; i < 5; i++)
            {
                shown.Draw(i, 0, 0, 0, 1, 1, 1, 1, 0, 16, 0.8);
            }

            shown.Sort();
            Assert.That(shown.Count, Is.EqualTo(5));
        }

        [Test]
        public void TestLevelFramesStayInsideTheAtlas()
        {
            SonolusLevel level;
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, "test", "level-data.json.gz")))
            {
                level = SonolusLevel.Load(stream);
            }

            var host = new BatchHost(_engine.SpriteNames);
            var runtime = new SonolusPlayRuntime(_engine, level.PlayableBy(_engine), host, 16.0 / 9.0);
            runtime.Prepare();
            var autoplay = new SonolusAutoplay(runtime);
            int quads = 0;
            const double STEP = 1 / 30.0;
            for (double time = -1; time < 20; time += STEP)
            {
                host.Batch.Clear();
                host.Batch.SetStageDepths(runtime);
                runtime.Step(time, STEP, autoplay.Touches(time, STEP));
                host.Batch.Sort();
                quads = Math.Max(quads, host.Batch.Count);
                for (int i = 0; i < host.Batch.Count * 4; i++)
                {
                    Assert.That(host.Batch.TextureRects[i], Is.InRange(0f, 1f), $"t={time:0.00}");
                }
            }

            Assert.That(quads, Is.GreaterThan(100));
        }

        [Test]
        public void StageCoverIsOrderedBetweenStageAndRibbons()
        {
            Assert.That(SonolusSkinMap.LayerOf("#STAGE_COVER"), Is.EqualTo(SonolusDrawLayer.Cover));

            // Default stage order: notes first, then the stage floor, the stage cover and its appearance line.
            string[] names =
            {
                "Sekai Normal Note Left",
                "Sekai Normal Note Middle",
                "Sekai Normal Note Right",
                "Sekai Lane Background",
                "#STAGE_COVER",
                "Sekai Guide Neutral",
            };
            var batch = new SonolusQuadBatch(names);
            DrawBody(batch, 0, 2, 0.25, 16);
            batch.Draw(3, -1, 0, -1, 1, 1, 1, 1, 0, 16, 1);
            batch.Draw(4, -1, 0.5, -1, 1, 1, 1, 1, 0.5, 16, 0.6);
            batch.Draw(5, -1, 0.49, -1, 0.5, 1, 0.5, 1, 0.49, 16, 0.75);
            batch.Sort();

            int lastStage = -1, firstCover = int.MaxValue, lastCover = -1, firstRibbon = int.MaxValue, firstNote = int.MaxValue;
            for (int i = 0; i < batch.Count; i++)
            {
                SonolusDrawLayer layer = batch.LayerOfQuad(batch.Order[i]);
                if (layer == SonolusDrawLayer.Stage) lastStage = i;
                else if (layer == SonolusDrawLayer.Cover)
                {
                    if (firstCover == int.MaxValue) firstCover = i;
                    lastCover = i;
                }
                else if (layer == SonolusDrawLayer.Ribbon && firstRibbon == int.MaxValue) firstRibbon = i;
                else if (layer == SonolusDrawLayer.Note && firstNote == int.MaxValue) firstNote = i;
            }

            Assert.That(lastStage, Is.GreaterThanOrEqualTo(0));
            Assert.That(firstCover, Is.GreaterThan(lastStage), "stage cover sits over the stage floor");
            Assert.That(firstRibbon, Is.GreaterThan(lastCover), "appearance line and ribbons sit over the stage cover");
            Assert.That(firstNote, Is.GreaterThan(firstRibbon), "notes sit over ribbons");
        }

        [Test]
        public void StageCoverOptionDrawsCoverAndKeepsAutoplayFullScore()
        {
            SonolusLevel level;
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, "test", "level-data.json.gz")))
            {
                level = SonolusLevel.Load(stream);
            }

            var options = new Dictionary<string, double>
            {
                ["#STAGE_COVER_VERTICAL"] = 0.5,
                ["Stage Cover Mode"] = 1.0,
                ["#STAGE_COVER_ALPHA"] = 0.6,
                ["Stage Cover Note Speed Compensation"] = 0.0,
            };
            var host = new BatchHost(_engine.SpriteNames);
            var runtime = new SonolusPlayRuntime(_engine, level.PlayableBy(_engine), host, 16.0 / 9.0, options);
            runtime.Prepare();
            var autoplay = new SonolusAutoplay(runtime);
            var tally = new SonolusJudgmentTally(runtime, auto: true);
            double endTime = SonolusTimelineBounds.Compute(runtime).LastNote + 1.0;

            bool sawCover = false;
            const double STEP = 1 / 60.0;
            for (double time = -1.0; time < endTime; time += STEP)
            {
                host.Batch.Clear();
                host.Batch.SetStageDepths(runtime);
                runtime.Step(time, STEP, autoplay.Touches(time, STEP));
                host.Batch.Sort();
                tally.Update();

                int lastStage = -1, firstCover = int.MaxValue, lastCover = -1, firstNote = int.MaxValue;
                for (int i = 0; i < host.Batch.Count; i++)
                {
                    int q = host.Batch.Order[i];
                    SonolusDrawLayer layer = host.Batch.LayerOfQuad(q);
                    if (layer == SonolusDrawLayer.Stage) lastStage = i;
                    else if (layer == SonolusDrawLayer.Cover)
                    {
                        sawCover = true;
                        if (firstCover == int.MaxValue) firstCover = i;
                        lastCover = i;
                    }
                    else if (layer == SonolusDrawLayer.Note && firstNote == int.MaxValue) firstNote = i;
                }

                if (firstCover != int.MaxValue)
                {
                    Assert.That(firstCover, Is.GreaterThan(lastStage), $"t={time:0.00}");
                    if (firstNote != int.MaxValue) Assert.That(firstNote, Is.GreaterThan(lastCover), $"t={time:0.00}");
                }
            }

            Assert.That(sawCover, Is.True, "expected #STAGE_COVER quad when #STAGE_COVER_VERTICAL > 0");
            Assert.That(tally.Remaining, Is.EqualTo(0));
            Assert.That(tally.Score.totalScore, Is.EqualTo(1_000_000));
        }

        private static SkinPiece Cell(string name) => (SkinPiece)SonolusSpriteStyle.For(name).Region;


        /// <summary>A flat body from x0 to x1 one unit high, cut the way upstream cuts it, at the given end width.</summary>
        private static void DrawBody(SonolusQuadBatch batch, double x0, double x1, double end, double z)
        {
            double cut = Math.Min(end, (x1 - x0) / 2);
            batch.Draw(0, x0, 0, x0, 1, x0 + cut, 1, x0 + cut, 0, z, 1);
            batch.Draw(1, x0 + cut, 0, x0 + cut, 1, x1 - cut, 1, x1 - cut, 0, z, 1);
            batch.Draw(2, x1 - cut, 0, x1 - cut, 1, x1, 1, x1, 0, z, 1);
        }

        private static void Reslice(double lanes, bool slim, out double left, out double middle, out double right, out double endShare)
        {
            double end = Math.Min(slim ? SonolusSkinGeometry.UPSTREAM_SLIM_END_LANES : SonolusSkinGeometry.UPSTREAM_END_LANES, lanes / 2);
            double[] leftSlice = { 0, 0, 0, 1, end, 1, end, 0 };
            double[] rightSlice = { lanes - end, 0, lanes - end, 1, lanes, 1, lanes, 0 };
            var slices = new double[24];
            SonolusSkinGeometry.Reslice(leftSlice, rightSlice, slim, slices, out endShare);
            left = slices[6] - slices[0];
            middle = slices[14] - slices[8];
            right = slices[22] - slices[16];
        }

        private static string Ascii(byte[] bytes, int offset, int count) => System.Text.Encoding.ASCII.GetString(bytes, offset, count);

        private static int BigEndian(byte[] bytes, int offset) =>
            (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];

        private sealed class BatchHost : NullSonolusPlayHost
        {
            public BatchHost(IReadOnlyList<string> names)
            {
                Batch = new SonolusQuadBatch(names);
            }

            public SonolusQuadBatch Batch { get; }

            public override bool HasSprite(int spriteId) => Batch.HasSprite(spriteId);

            public override void Draw(int spriteId, double x1, double y1, double x2, double y2, double x3, double y3, double x4,
                double y4, double z, double alpha) =>
                Batch.Draw(spriteId, x1, y1, x2, y2, x3, y3, x4, y4, z, alpha);
        }
    }
}
