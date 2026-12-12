using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;

namespace OpenSekai.Tests.EditMode
{
    public sealed class LibraryCollectionsTests
    {
        private static SongPackageItem Song(string title, char key) => new(
            new SongPackage(title, new SongPackageManifest { id = title, title = title }), DateTime.MinValue,
            true, true, true, false, DateTimeOffset.MinValue, new string(key, 64));

        [Test]
        public void OverlappingListsSurviveReloadAndKeepEmptySearchResults()
        {
            var a = Song("Alpha", 'a');
            var b = Song("Beta", 'b');
            var songs = new[] { a, b };
            var lists = new LibraryCollections();
            lists.Toggle(LibraryCollections.FAVORITES, a);
            lists.Toggle(LibraryCollections.PINNED, b);
            Assert.That(lists.Create("热身", a), Is.True);
            Assert.That(lists.Create("热身", b), Is.False);
            Assert.That(lists.Create("全部", a), Is.False);
            lists.Toggle("热身", b);
            var model = new LibraryModel { Collections = new LibraryCollections(lists.Serialize()) };
            Assert.That(model.Build(songs).Items[0], Is.SameAs(b));
            model.SetGroupKey(LibraryGroupKey.Collections);
            model.SelectedGroup = LibraryCollections.FAVORITES;
            Assert.That(model.Build(songs).Items, Is.EqualTo(new[] { a }));
            model.SearchText = "Beta";
            Assert.That(model.Build(songs).Items, Is.Empty);
            model.SelectedGroup = "热身";
            Assert.That(model.Build(songs).Items, Is.EqualTo(new[] { b }));
            model.Collections.Toggle("热身", b);
            Assert.That(model.Build(songs).Items, Is.Empty);
            model.Collections.Delete("热身");
            Assert.That(model.Build(songs).SelectedGroup, Is.Null);
            Assert.That(model.Collections.Contains(LibraryCollections.FAVORITES, Song("Moved", 'a')), Is.True);
        }

        [Test]
        public void AnalysisReusesPatternsButRebindsTheCurrentPackage()
        {
            SongPackageItem Fixture(char hash) => new(
                new SongPackage("Tools/fixtures/baseline_tap", new SongPackageManifest { id = "fixture", scoreFileName = "score.json" }),
                DateTime.MinValue, true, true, true, true, DateTimeOffset.MinValue, new string(hash, 64));
            AtlasChart Analyze(SongPackageItem item) => AtlasChartIndex.Scan(new[] { item }, default, default)[0];
            var first = Analyze(Fixture('a'));
            var replacement = Fixture('a');
            var hit = Analyze(replacement);
            Assert.That(hit.Patterns, Is.SameAs(first.Patterns));
            Assert.That(hit.Item, Is.SameAs(replacement));
            Assert.That(Analyze(Fixture('b')).Patterns, Is.Not.SameAs(first.Patterns));
        }

        [Test]
        public void PinningWorksInBothDirectionsAndDoesNotBypassSearch()
        {
            var a = Song("Alpha", 'a');
            var b = Song("Beta", 'b');
            var model = new LibraryModel { SortDirection = LibrarySortDirection.Descending };
            model.Collections.Toggle(LibraryCollections.PINNED, a);
            Assert.That(model.Build(new[] { a, b }).Items[0], Is.SameAs(a));
            model.SearchText = "Beta";
            Assert.That(model.Build(new[] { a, b }).Items, Is.EqualTo(new[] { b }));
            model.SearchText = "";
            model.Collections.Toggle(LibraryCollections.PINNED, a);
            Assert.That(model.Build(new[] { a, b }).Items[0], Is.SameAs(b));
        }

        [Test]
        public void DrawOnlyConsumesAcceptedPackagesAndSurvivesReordering()
        {
            var a = Song("Alpha", 'a');
            var b = Song("Beta", 'b');
            var songs = new List<SongPackageItem> { a, b };
            var draw = new LibraryDraw();
            Assert.That(draw.Pick(songs, _ => 0), Is.SameAs(a));
            Assert.That(draw.Pick(songs, _ => 0), Is.SameAs(a));
            draw.Accept(a);
            songs.Reverse();
            Assert.That(draw.Pick(songs, n => n - 1), Is.SameAs(b));
            draw.Accept(b);
            Assert.That(draw.Pick(songs, _ => 0), Is.SameAs(a));
            Assert.That(draw.Pick(new List<SongPackageItem> { b }, _ => 0), Is.SameAs(b));
        }
    }
}
