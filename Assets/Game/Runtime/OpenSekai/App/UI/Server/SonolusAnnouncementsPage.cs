using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// 公告: what a Sonolus server says about itself. The left column lists the server's own card (服务器简介, its
    /// <c>/info</c> description) and the posts it leads with (<see cref="SonolusClient.GetAnnouncementsAsync"/>); the
    /// right panel shows the one picked, as plain text. Addresses in the text are listed under it as links, and a link
    /// opens only through <see cref="SonolusLinkPanel"/>, which shows it whole first. Nothing is requested until the
    /// page is opened; what was read stays on the session (the card, the list, each post's text), so opening the page
    /// again or going back to a post asks nothing. Refresh (the button, or pulling the list down past its top) reads the
    /// post list again and nothing else: the post texts read on this visit and the server's card are kept.
    /// </summary>
    internal sealed class SonolusAnnouncementsPage : ServerPage
    {
        private const float LIST_WIDTH = 500f;
        private const float COLUMN_GAP = 36f;
        private const float ENTRY_HEIGHT = 104f;
        private const float LINK_HEIGHT = 64f;
        private const string POSTS_LIST = "posts";

        private readonly SonolusSession _session;
        private readonly Func<CancellationToken, UniTask<SonolusAnnouncements>> _getAnnouncements;
        private readonly Func<string, CancellationToken, UniTask<SonolusPostDetails>> _getPost;
        private readonly RectTransform _listContent;
        private readonly RectTransform _articleContent;
        private readonly ScrollRect _articleScroll;
        private readonly ServerStatusView _status;
        private readonly ServerStatusView _articleStatus;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<string> _links = new List<string>();
        private SonolusAnnouncements _announcements;
        private SonolusLinkPanel _linkPanel;
        private CancellationTokenSource _load;
        private CancellationTokenSource _postLoad;
        private int _selected = -1;

        /// <summary>The first read failed: only 重试 or a refresh asks again, not coming back to the page.</summary>
        private bool _failed;

        internal SonolusAnnouncementsPage(ServerScreen screen, SonolusSession session,
            Func<CancellationToken, UniTask<SonolusAnnouncements>> getAnnouncements = null,
            Func<string, CancellationToken, UniTask<SonolusPostDetails>> getPost = null)
            : base(screen, "SonolusAnnouncements")
        {
            _session = session;
            // The server's card is read once a visit, whoever asks first (this page or 服务器设置).
            _getAnnouncements = getAnnouncements ?? (async token => await session.Client.GetAnnouncementsAsync(await session.ReadInfoAsync(token), token));
            _getPost = getPost ?? session.Client.GetPostAsync;
            RectTransform bar = ServerWidgets.TopBar(Root, L.T("公告"), screen.Back, screen.OpenSettings, out _, out TextMeshProUGUI subtitle, out float rightInset);
            subtitle.richText = false;
            subtitle.text = session.Title;
            float height = LibraryTheme.Layout.CONTROL_HEIGHT;
            Button refresh = ServerWidgets.IconButton(bar, "Refresh", LibraryIcon.Refresh, Refresh);
            LibraryWidgets.Place((RectTransform)refresh.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-rightInset, 0f), new Vector2(height, height));

            float margin = LibraryTheme.Spacing.PAGE_MARGIN;
            RectTransform body = LibraryUi.CreateRect("Body", Root);
            LibraryWidgets.Inset(body, margin, margin - 16f, margin, LibraryTheme.Layout.TOP_BAR_HEIGHT + 8f);

            RectTransform list = LibraryUi.CreateRect("List", body);
            list.anchorMin = Vector2.zero;
            list.anchorMax = new Vector2(0f, 1f);
            list.pivot = new Vector2(0f, 1f);
            list.offsetMin = new Vector2(-12f, 0f);
            list.offsetMax = new Vector2(LIST_WIDTH, 0f);
            _listContent = ServerWidgets.VerticalList(list, out ScrollRect listScroll, 10f, new RectOffset(12, 12, 4, 24));
            PullToRefresh.Attach(listScroll, Refresh);

            Image panel = LibraryWidgets.Panel("Article", body, LibraryTheme.Radius.PANEL, LibraryTheme.Colors.CardGlass);
            LibraryWidgets.Inset(panel.rectTransform, LIST_WIDTH + COLUMN_GAP, 0f, 0f, 0f);
            LibraryWidgets.Outline(panel, LibraryTheme.Radius.PANEL);
            RectTransform inner = LibraryUi.CreateRect("Inner", panel.transform);
            LibraryWidgets.Inset(inner, 40f, 12f, 24f, 12f);
            _articleContent = ServerWidgets.VerticalList(inner, out _articleScroll, 14f, new RectOffset(0, 16, 24, 32));
            _articleStatus = new ServerStatusView(inner);

            _status = new ServerStatusView(body);
        }

        // ---------------------------------------------------------------- tools (screenshots, tests)

        internal bool IsLoaded => _announcements != null && _load == null && _postLoad == null;

        internal int EntryCount => _entries.Count;

        internal string ArticleText => _articleContent.GetComponentsInChildren<TextMeshProUGUI>() is { } texts
            ? string.Join("\n", Array.ConvertAll(texts, text => text.text))
            : string.Empty;

        internal void Select(int index) => Select(index, false);

        /// <summary>Taps the article's <paramref name="index"/>th link.</summary>
        internal void TapLink(int index) => OpenLink(_links[index]);

        internal SonolusLinkPanel LinkPanel => _linkPanel;

        internal override void OnShown()
        {
            if (_announcements != null || _load != null || _failed)
            {
                return;
            }

            if (_session.Announcements != null)
            {
                Show(_session.Announcements);
            }
            else
            {
                Load();
            }
        }

        internal override bool TryHandleBack()
        {
            if (_linkPanel != null && _linkPanel.IsOpen)
            {
                _linkPanel.Close();
                UiSound.Play(UiCue.Close);
                return true;
            }

            return false;
        }

        protected override void OnDispose()
        {
            Cancel(ref _load);
            Cancel(ref _postLoad);
            _status.Dispose();
            _articleStatus.Dispose();
            _linkPanel?.Dispose();
        }

        // ---------------------------------------------------------------- loading

        /// <summary>The refresh button or a pull; waits out <see cref="SonolusSession.CanRefresh"/>.</summary>
        private void Refresh()
        {
            if (_load == null && MayRefresh(_session, POSTS_LIST))
            {
                Load();
            }
        }

        /// <summary>
        /// Asks for the list. One already on screen stays until the new one comes, and for good when that fails. The post
        /// texts read on this visit are kept either way.
        /// </summary>
        private void Load()
        {
            // While the list is still loading, this would only send the same request again.
            if (_load != null)
            {
                return;
            }

            _failed = false;
            if (_announcements == null)
            {
                _status.ShowLoading();
            }
            else
            {
                ShowRefreshing();
            }

            _session.MarkAsked(POSTS_LIST);
            _load = new CancellationTokenSource();
            LoadAsync(_load.Token).Forget();
        }

        private async UniTaskVoid LoadAsync(CancellationToken cancellationToken)
        {
            try
            {
                SonolusAnnouncements announcements = await _getAnnouncements(cancellationToken);
                if (cancellationToken.IsCancellationRequested) return;
                Release(ref _load);
                // Posts that could not be read come as an answer that says why: for a refresh, a failure like any other.
                if (announcements.PostsError != null && _announcements != null)
                {
                    _session.KeepPostsSource(announcements);
                    ShowRefreshFailed(announcements.PostsError);
                    return;
                }

                _session.KeepAnnouncements(announcements);
                Show(announcements);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested) return;
                Release(ref _load);
                string message = SonolusException.MessageOf(exception);
                if (_announcements != null)
                {
                    ShowRefreshFailed(message);
                    return;
                }

                _failed = true;
                _status.ShowError(message, Load);
            }
        }

        private void Show(SonolusAnnouncements announcements)
        {
            // The post being read stays on screen, unless showing it would ask for its text.
            string reading = _selected >= 0 ? _entries[_selected].Post?.Name : null;
            if (reading != null && !_session.HasPost(reading)) reading = null;
            _announcements = announcements;
            _status.Hide();
            Clear(_listContent);
            _entries.Clear();
            string serverTitle = SonolusText.Localize(announcements.Info.Title, _session.Address);
            AddEntry(string.IsNullOrWhiteSpace(serverTitle) ? _session.Title : serverTitle, L.T("服务器简介"), null);
            foreach (SonolusPost post in announcements.Posts)
            {
                AddEntry(post.Title, MetaOf(post), post);
            }

            if (announcements.PostsError != null)
            {
                ServerWidgets.Paragraph(_listContent, "PostsError", L.T("公告列表没能读取：{0}", announcements.PostsError),
                    LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            }
            else if (announcements.Info.HasPosts && announcements.Posts.Count == 0)
            {
                ServerWidgets.Paragraph(_listContent, "NoPosts", L.T("这个服务器还没有公告。"), LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            }

            _selected = -1;
            int index = reading != null ? _entries.FindIndex(entry => entry.Post?.Name == reading) : 0;
            Select(Mathf.Max(0, index), false);
        }

        private void AddEntry(string title, string meta, SonolusPost post)
        {
            int index = _entries.Count;
            RectTransform item = ServerWidgets.ListItem(_listContent, "Entry", ENTRY_HEIGHT);
            Image background = LibraryWidgets.Panel("Background", item, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            LibraryUi.Stretch(background.rectTransform);
            background.raycastTarget = true;
            Image mark = LibraryWidgets.Panel("Mark", item, 3f, LibraryTheme.Colors.DefaultAccent);
            mark.raycastTarget = false;
            LibraryWidgets.Place(mark.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(6f, ENTRY_HEIGHT - 44f));
            mark.enabled = false;

            TextMeshProUGUI name = ServerWidgets.ServerLabel("Title", item, title, LibraryTheme.FontSize.BODY + 2f, LibraryTheme.Colors.TextPrimary, FontStyles.Bold);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = TextOverflowModes.Ellipsis;
            LibraryWidgets.TopStrip(name.rectTransform, 32f, 20f, 18f, 36f);
            TextMeshProUGUI caption = ServerWidgets.ServerLabel("Meta", item, meta, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            caption.textWrappingMode = TextWrappingModes.NoWrap;
            caption.overflowMode = TextOverflowModes.Ellipsis;
            LibraryWidgets.TopStrip(caption.rectTransform, 32f, 20f, 58f, 28f);

            Button button = item.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = background;
            button.onClick.AddListener(() => Select(index, true));
            _entries.Add(new Entry(background, mark, post));
        }

        private void Select(int index, bool sound)
        {
            if (_announcements == null || index < 0 || index >= _entries.Count || index == _selected)
            {
                return;
            }

            if (sound)
            {
                UiSound.Play(UiCue.Select);
            }

            _selected = index;
            for (int i = 0; i < _entries.Count; i++)
            {
                _entries[i].Set(i == index);
            }

            // Stops waiting for the post shown before, not its request: that finishes into the session's cache.
            Cancel(ref _postLoad);
            _articleStatus.Hide();
            SonolusPost post = _entries[index].Post;
            if (post == null)
            {
                SonolusServerInfo info = _announcements.Info;
                string title = SonolusText.Localize(info.Title, _session.Address);
                ShowArticle(string.IsNullOrWhiteSpace(title) ? _session.Title : title, _session.Address.Host + _session.Address.Prefix, info.Description,
                    L.T("服务器没有写简介。"));
                return;
            }

            SonolusPostDetails details = _session.KeptPost(post.Name);
            if (details != null)
            {
                ShowPost(post, details.Description);
                return;
            }

            ShowArticle(post.Title, MetaOf(post), null, null);
            _articleStatus.ShowLoading();
            _postLoad = new CancellationTokenSource();
            LoadPostAsync(post, _postLoad.Token).Forget();
        }

        private async UniTaskVoid LoadPostAsync(SonolusPost post, CancellationToken cancellationToken)
        {
            try
            {
                SonolusPostDetails details = await _session.ReadPostAsync(post.Name, _getPost, cancellationToken);
                if (cancellationToken.IsCancellationRequested) return;
                Release(ref _postLoad);
                _articleStatus.Hide();
                // The heading is the list's: what the post's own page calls itself is not checked against it.
                ShowPost(post, details.Description);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                if (cancellationToken.IsCancellationRequested) return;
                Release(ref _postLoad);
                int index = _selected;
                _articleStatus.ShowError(SonolusException.MessageOf(exception), () =>
                {
                    _selected = -1;
                    Select(index, false);
                });
            }
        }

        // ---------------------------------------------------------------- article

        private void ShowPost(SonolusPost post, string description) =>
            ShowArticle(post.Title, MetaOf(post), description, L.T("这条公告没有正文。"));

        /// <param name="description">As the server sent it; null shows only the heading (while the text loads).</param>
        private void ShowArticle(string title, string meta, string description, string empty)
        {
            Clear(_articleContent);
            _links.Clear();
            TextMeshProUGUI heading = ServerWidgets.Paragraph(_articleContent, "Title", title, 34f, LibraryTheme.Colors.TextPrimary);
            heading.fontStyle = FontStyles.Bold;
            heading.lineSpacing = 4f;
            if (!string.IsNullOrEmpty(meta))
            {
                ServerWidgets.Paragraph(_articleContent, "Meta", meta, LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
            }

            RectTransform divider = ServerWidgets.ListItem(_articleContent, "Divider", 1f);
            Image line = LibraryUi.CreateImage("Line", divider, LibraryTheme.Colors.Hairline);
            line.raycastTarget = false;
            LibraryUi.Stretch(line.rectTransform);

            if (empty != null)
            {
                string text = string.IsNullOrWhiteSpace(description) ? null : SonolusText.Localize(description.Trim(), _session.Address);
                TextMeshProUGUI body = ServerWidgets.Paragraph(_articleContent, "Body", text ?? empty, 22f,
                    text == null ? LibraryTheme.Colors.TextMuted : LibraryTheme.Colors.TextSecondary);
                body.lineSpacing = 18f;
                IReadOnlyList<string> links = SonolusAnnouncements.LinksIn(text);
                if (links.Count > 0)
                {
                    ServerWidgets.ListItem(_articleContent, "Gap", 6f);
                    ServerWidgets.Paragraph(_articleContent, "LinksCaption", L.T("链接"), LibraryTheme.FontSize.CAPTION, LibraryTheme.Colors.TextMuted);
                    foreach (string link in links)
                    {
                        AddLink(link);
                    }
                }
            }

            _articleScroll.StopMovement();
            _articleScroll.verticalNormalizedPosition = 1f;
        }

        private void AddLink(string link)
        {
            _links.Add(link);
            RectTransform item = ServerWidgets.ListItem(_articleContent, "Link", LINK_HEIGHT);
            Image background = LibraryWidgets.Panel("Background", item, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            LibraryUi.Stretch(background.rectTransform);
            background.raycastTarget = true;
            Image glyph = LibraryWidgets.Icon(item, LibraryIcon.Globe, LibraryTheme.Colors.TextMuted, 26f);
            LibraryWidgets.Place(glyph.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(24f, 0f), new Vector2(26f, 26f));
            TextMeshProUGUI url = ServerWidgets.ServerLabel("Url", item, link, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary);
            url.textWrappingMode = TextWrappingModes.NoWrap;
            url.overflowMode = TextOverflowModes.Ellipsis;
            LibraryWidgets.Inset(url.rectTransform, 68f, 0f, 24f, 0f);
            Button button = item.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = background;
            button.onClick.AddListener(() => OpenLink(link));
        }

        private void OpenLink(string link)
        {
            _linkPanel ??= new SonolusLinkPanel(Screen);
            _linkPanel.Show(link);
        }

        private static string MetaOf(SonolusPost post)
        {
            string time = ServerWidgets.DescribeTime(post.Time);
            if (string.IsNullOrEmpty(post.Author)) return time;
            return string.IsNullOrEmpty(time) ? post.Author : post.Author + " · " + time;
        }

        private static void Clear(RectTransform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }

        /// <summary>A finished load's source, disposed without cancelling.</summary>
        private static void Release(ref CancellationTokenSource source)
        {
            source?.Dispose();
            source = null;
        }

        private static void Cancel(ref CancellationTokenSource source)
        {
            if (source == null) return;
            source.Cancel();
            source.Dispose();
            source = null;
        }

        private readonly struct Entry
        {
            private readonly Image _background;
            private readonly Image _mark;

            internal Entry(Image background, Image mark, SonolusPost post)
            {
                _background = background;
                _mark = mark;
                Post = post;
            }

            /// <summary>Null for the server's own card.</summary>
            internal SonolusPost Post { get; }

            internal void Set(bool selected)
            {
                _background.color = selected ? LibraryTheme.Colors.SurfaceSelected : LibraryTheme.Colors.Control;
                _mark.enabled = selected;
            }
        }
    }
}
