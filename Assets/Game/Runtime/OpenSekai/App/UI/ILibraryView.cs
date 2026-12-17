using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Playback;

namespace OpenSekai.App.UI
{
    /// <summary>Everything the page needs to draw the list, the group bar and the detail side.</summary>
    internal sealed class LibraryViewState
    {
        internal LibraryViewState(
            LibraryListing listing,
            LibraryGroupKey groupKey,
            LibrarySortKey sortKey,
            LibrarySortDirection sortDirection,
            LibraryViewMode viewMode,
            SongPackageItem selected,
            IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> history,
            bool offersRandom = false,
            bool randomAtBottom = false)
        {
            Listing = listing;
            GroupKey = groupKey;
            SortKey = sortKey;
            SortDirection = sortDirection;
            ViewMode = viewMode;
            Selected = selected;
            History = history;
            OffersRandom = offersRandom;
            RandomAtBottom = randomAtBottom;
        }

        internal LibraryListing Listing { get; }
        internal LibraryGroupKey GroupKey { get; }
        internal LibrarySortKey SortKey { get; }
        internal LibrarySortDirection SortDirection { get; }
        internal LibraryViewMode ViewMode { get; }

        /// <summary>The package shown on the detail side; null when the list is empty.</summary>
        internal SongPackageItem Selected { get; }

        internal IReadOnlyDictionary<string, CustomMusicScorePlayHistorySummary> History { get; }

        /// <summary>The list shows <see cref="LibraryModel.Random"/> as well as the packages of the listing.</summary>
        internal bool OffersRandom { get; }

        /// <summary>With <see cref="OffersRandom"/>, the 随机 entry ends the list instead of starting it.</summary>
        internal bool RandomAtBottom { get; }
    }

    internal interface ILibraryView
    {
        bool HasList { get; }

        /// <summary>Redraws the list, the group bar, the option labels and the detail side.</summary>
        void Render(LibraryViewState state);

        /// <summary>Moves the selection inside the list that is already on screen.</summary>
        /// <param name="reveal">Also scroll the list just far enough to show it.</param>
        void SetSelection(SongPackageItem selected, bool reveal = false);

        /// <summary>
        /// Spins the list until it stops on <paramref name="pick"/> and shows its details for a moment. Cancelled,
        /// it puts the list back on the 随机 entry.
        /// </summary>
        UniTask SpinToAsync(SongPackageItem pick, CancellationToken cancellationToken);

        /// <summary>Redraws the visible cells and the detail side of the package with this score key.</summary>
        void RefreshScore(string scoreKey);

        /// <summary>Redraws the scores of every visible cell and of the detail side.</summary>
        void RefreshScores();

        /// <summary>Redraws the visible cells and the 详情 button of the packages with this Ranked key.</summary>
        void RefreshRank(string rankKey);

        void SetStatus(string message);
        void ShowSettings();
        void ShowResult(PlayResult result);
        void ShowPracticeError(PlayResult result, string message);
        void ShowLoading(string title, string packageDirectory);
        void HideLoading();
        void SetLoadingMessage(string message);

        /// <summary>Puts the import's progress card over the page, or moves the open one to its next step.</summary>
        /// <param name="cancel">Null for a step that cannot be stopped.</param>
        void ShowImport(string status, Action cancel);
        void HideImport();

        /// <summary>Puts the refresh's progress card over the page, or moves the open one on.</summary>
        /// <param name="progress">Share of the work done; null while its length is not known.</param>
        /// <param name="cancel">Null for a step that cannot be stopped.</param>
        void ShowRefresh(string status, float? progress, Action cancel);
        void HideRefresh();
        void ShowActions(SongPackageItem item, Action export, Action delete);
    }
}
