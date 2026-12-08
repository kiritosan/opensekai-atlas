using OpenSekai.Shared.Playback;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The result tabs in the area right of the jacket. A sideways
    /// swipe anywhere on the page, or the tabs beside 重试, turns between them; the jacket column and
    /// the actions stay put. The pages do not slide a full width: the one leaving drifts a little and
    /// fades as the one arriving drifts in, so the award glow is never cut off at the column's edge.
    /// </summary>
    internal sealed partial class ResultPage : IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal const int SUMMARY_PAGE = 0;
        internal const int TIMING_PAGE = 1;
        private const int MISTAKES_PAGE = 2;
        private const int NO_POINTER = int.MinValue;
        private const float PAGE_DRIFT = 120f;
        private const float RUBBER = 0.25f;

        private static readonly string[] _pageNames = { "总评", "延迟统计" };
        private static readonly string[] _practicePageNames = { "总评", "延迟统计", "失误热图" };
        private static readonly string[] _ghostPageNames = { "总评", "延迟统计", "幽灵战报" };
        private static readonly string[] _practiceGhostPageNames = { "总评", "延迟统计", "失误热图", "幽灵战报" };

        private RectTransform _summaryPage;
        private CanvasGroup _summaryGroup;
        private CanvasGroup _timingGroup;
        private Vector2 _summaryHome;
        private Vector2 _timingHome;
        private ResultTimingView _timing;
        private HomePageTabs _pageTabs;
        private HomePageTabs _practiceTabs;
        private HomePageTabs _ghostTabs;
        private HomePageTabs _practiceGhostTabs;
        private ResultGhostView _ghostView;
        private RectTransform _ghostResults;
        private RectTransform _ghostActions;
        private CanvasGroup _ghostGroup;
        private Vector2 _ghostHome;
        private int _ghostPage = -1;
        private ResultMistakeView _mistakes;
        private CanvasGroup _mistakesGroup;
        private Vector2 _mistakesHome;
        private HomePageMotion _pageMotion;
        private bool _paged;
        private int _lastPage;
        private int _page;
        private float _pageProgress = -1f;
        private int _swipePointer = NO_POINTER;
        private bool _swiping;
        private float _swipeStartX;
        private float _swipeOrigin;
        private float _swipeLastX;
        private float _swipeLastTime;
        private float _swipeVelocity;

        /// <summary>The page in view, or the one a turn is heading to.</summary>
        internal int Page => _page;

        /// <summary>Whether the run has a 延迟统计 page: a manual run that produced a score.</summary>
        internal bool HasTimingPage => _paged;

        internal ResultTimingView Timing => _timing;

        /// <summary>Turns to <paramref name="page"/>; without animation the page is there at once, its bars grown.</summary>
        internal void ShowPage(int page, bool animate)
        {
            page = Mathf.Clamp(page, SUMMARY_PAGE, _lastPage);
            if (page != SUMMARY_PAGE) Skip();
            if (!animate)
            {
                _pageMotion.Stop();
                _page = page;
                ApplyPage(page);
                if (page == TIMING_PAGE) _timing.Settle();
                return;
            }

            if (page != _page) UiSound.Play(UiCue.Select);
            _page = page;
            _pageMotion.Run(_pageProgress, page, ApplyPage, null);
        }

        internal void ShowPracticeError(PlayResult result, string message)
        {
            if (_current != result) return;
            if (_page == _ghostPage) _ghostView?.ShowPracticeError(message);
            else _mistakes?.ShowPracticeError(message);
        }

        private void BuildPager(RectTransform results, RectTransform actions)
        {
            _summaryGroup = _summaryPage.gameObject.AddComponent<CanvasGroup>();
            RectTransform timing = LibraryUi.CreateRect("Timing", results);
            LibraryWidgets.Inset(timing, 0f, BUTTON_HEIGHT + GAP, 0f, 0f);
            _timingGroup = timing.gameObject.AddComponent<CanvasGroup>();
            _timing = new ResultTimingView(timing);
            // Both are stretched, so where they rest is not zero; the drift is added to it.
            _summaryHome = _summaryPage.anchoredPosition;
            _timingHome = timing.anchoredPosition;

            _pageTabs = new HomePageTabs(actions, _pageNames, page => ShowPage(page, true), 150f, 56f, 22f);
            Vector2 left = new Vector2(0f, 0.5f);
            LibraryWidgets.Place(_pageTabs.Root, left, left, Vector2.zero, _pageTabs.Root.sizeDelta);
            if (_onPractice == null) return;

            RectTransform mistakes = LibraryUi.CreateRect("Mistakes", results);
            LibraryWidgets.Inset(mistakes, 0f, BUTTON_HEIGHT + GAP, 0f, 0f);
            _mistakesGroup = mistakes.gameObject.AddComponent<CanvasGroup>();
            _mistakesHome = mistakes.anchoredPosition;
            _mistakes = new ResultMistakeView(mistakes, section => _onPractice(_current, section),
                _onRelatedPractice == null ? null : section => _onRelatedPractice(_current, section));
            _practiceTabs = new HomePageTabs(actions, _practicePageNames, page => ShowPage(page, true), 150f, 56f, 22f);
            LibraryWidgets.Place(_practiceTabs.Root, left, left, Vector2.zero, _practiceTabs.Root.sizeDelta);
            mistakes.SetAsFirstSibling();
            _ghostResults = results;
            _ghostActions = actions;
        }

        private void BuildGhostReport()
        {
            RectTransform ghost = LibraryUi.CreateRect("GhostReport", _ghostResults);
            LibraryWidgets.Inset(ghost, 0f, BUTTON_HEIGHT + GAP, 0f, 0f);
            _ghostGroup = ghost.gameObject.AddComponent<CanvasGroup>();
            _ghostHome = ghost.anchoredPosition;
            _ghostView = new ResultGhostView(ghost, plan => _onPractice(_current, plan));
            _ghostTabs = new HomePageTabs(_ghostActions, _ghostPageNames, page => ShowPage(page, true), 116f, 56f, 22f);
            _practiceGhostTabs = new HomePageTabs(_ghostActions, _practiceGhostPageNames, page => ShowPage(page, true), 116f, 56f, 22f);
            Vector2 left = new Vector2(0f, 0.5f);
            LibraryWidgets.Place(_ghostTabs.Root, left, left, Vector2.zero, _ghostTabs.Root.sizeDelta);
            LibraryWidgets.Place(_practiceGhostTabs.Root, left, left, Vector2.zero, _practiceGhostTabs.Root.sizeDelta);
            ghost.SetAsFirstSibling();
        }

        /// <summary>A new run starts on 总评, with the timing page bound and its bars down.</summary>
        private void BindPages(PlayResult result)
        {
            bool hasMistakes = _mistakes != null && result.Mistakes != null && !string.IsNullOrEmpty(result.MistakeChartHash);
            bool hasGhost = _ghostResults != null && result.GhostOpponent is { } opponent &&
                result.GhostReplay?.Matches(opponent.ChartKey, opponent.RulesVersion) == true;
            _lastPage = hasMistakes ? MISTAKES_PAGE : result.HasScore && !result.IsAuto ? TIMING_PAGE : SUMMARY_PAGE;
            _ghostPage = hasGhost ? ++_lastPage : -1;
            if (hasGhost && _ghostView == null) BuildGhostReport();
            _paged = _lastPage > SUMMARY_PAGE;
            _pageTabs.Root.gameObject.SetActive(_lastPage == TIMING_PAGE);
            _practiceTabs?.Root.gameObject.SetActive(hasMistakes && !hasGhost);
            _ghostTabs?.Root.gameObject.SetActive(hasGhost && !hasMistakes);
            _practiceGhostTabs?.Root.gameObject.SetActive(hasGhost && hasMistakes);
            _timing.Bind(result);
            if (hasMistakes) _mistakes.Bind(result);
            if (hasGhost) _ghostView.Bind(result);
            EndSwipe();
            _pageMotion.Stop();
            _page = result.LastMistakePractice switch
            {
                { GhostSectionIndex: not null } when hasGhost => _ghostPage,
                not null when hasMistakes => MISTAKES_PAGE,
                _ => SUMMARY_PAGE
            };
            _pageProgress = -1f;
            ApplyPage(_page);
        }

        /// <param name="progress">0 on 总评, 1 on 延迟统计, in between mid-turn.</param>
        private void ApplyPage(float progress)
        {
            if (progress == _pageProgress) return;
            _pageProgress = progress;
            float shown = Mathf.Clamp(progress, SUMMARY_PAGE, _lastPage);
            PlacePage(_summaryGroup, _summaryHome, SUMMARY_PAGE, progress, shown);
            PlacePage(_timingGroup, _timingHome, TIMING_PAGE, progress, shown);
            if (_mistakesGroup != null)
            {
                if (_ghostPage == MISTAKES_PAGE) _mistakesGroup.gameObject.SetActive(false);
                else PlacePage(_mistakesGroup, _mistakesHome, MISTAKES_PAGE, progress, shown);
            }
            if (_ghostPage >= 0)
            {
                PlacePage(_ghostGroup, _ghostHome, _ghostPage, progress, shown);
                (_ghostPage == MISTAKES_PAGE ? _ghostTabs : _practiceGhostTabs).Apply(progress);
            }
            else _ghostGroup?.gameObject.SetActive(false);
            _pageTabs.Apply(progress);
            if (_lastPage == MISTAKES_PAGE && _ghostPage < 0) _practiceTabs.Apply(progress);
            if (Mathf.Abs(shown - TIMING_PAGE) < 0.6f) _timing.Reveal();
        }

        private static void PlacePage(CanvasGroup group, Vector2 home, int page, float progress, float shown)
        {
            float distance = Mathf.Abs(shown - page);
            group.gameObject.SetActive(distance < 1f);
            ((RectTransform)group.transform).anchoredPosition = home + new Vector2(PAGE_DRIFT * (page - progress), 0f);
            group.alpha = Mathf.Clamp01(1f - distance * 1.6f);
            group.blocksRaycasts = distance < 0.5f;
        }

        // ---------------------------------------------------------------- swiping

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (!_paged || _swipePointer != NO_POINTER) return;
            _swipePointer = eventData.pointerId;
            _swiping = false;
            _swipeStartX = Local(eventData.pressPosition, eventData).x;
            _swipeLastX = Local(eventData.position, eventData).x;
            _swipeLastTime = Time.unscaledTime;
            _swipeVelocity = 0f;
            OnDrag(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _swipePointer) return;
            Vector2 position = Local(eventData.position, eventData);
            float dx = position.x - _swipeStartX;
            if (!_swiping)
            {
                float dy = position.y - Local(eventData.pressPosition, eventData).y;
                if (Mathf.Abs(dx) < HomeTheme.Motion.SWIPE_SLOP || Mathf.Abs(dx) < Mathf.Abs(dy)) return;

                // From here the finger has the pages: an opening still running ends, a turn in flight stops where it is.
                _swiping = true;
                Skip();
                _pageMotion.Stop();
                _swipeOrigin = _pageProgress;
                _swipeStartX = position.x;
                dx = 0f;
            }

            float width = Mathf.Max(1f, ((RectTransform)_summaryPage.parent).rect.width);
            ApplyPage(Rubber(_swipeOrigin - dx / width));
            float now = Time.unscaledTime;
            float elapsed = now - _swipeLastTime;
            if (elapsed > 0.0001f) _swipeVelocity = Mathf.Lerp(_swipeVelocity, (position.x - _swipeLastX) / elapsed, 0.6f);
            _swipeLastX = position.x;
            _swipeLastTime = now;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _swipePointer) return;
            bool swiping = _swiping;
            EndSwipe();
            if (!swiping) return;

            // A finger that stopped before lifting is not a flick.
            float velocity = Time.unscaledTime - _swipeLastTime > 0.1f ? 0f : _swipeVelocity;
            int from = Mathf.Clamp(Mathf.RoundToInt(_swipeOrigin), SUMMARY_PAGE, _lastPage);
            float moved = _pageProgress - from;
            bool far = Mathf.Abs(moved) > HomeTheme.Motion.PAGE_TURN_DISTANCE;
            bool flicked = Mathf.Abs(velocity) > HomeTheme.Motion.PAGE_FLICK_SPEED && Mathf.Sign(-velocity) == Mathf.Sign(moved);
            int target = far || flicked ? Mathf.Clamp(from + (moved > 0f ? 1 : -1), SUMMARY_PAGE, _lastPage) : from;
            ShowPage(target, true);
        }

        private void EndSwipe()
        {
            _swipePointer = NO_POINTER;
            _swiping = false;
        }

        private float Rubber(float progress)
        {
            if (progress < 0f) return progress * RUBBER;
            if (progress > _lastPage) return _lastPage + (progress - _lastPage) * RUBBER;
            return progress;
        }

        private Vector2 Local(Vector2 screen, PointerEventData eventData)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, screen, eventData.pressEventCamera,
                out Vector2 local);
            return local;
        }
    }
}
