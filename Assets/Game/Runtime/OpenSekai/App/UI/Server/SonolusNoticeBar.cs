using System;
using System.Collections.Generic;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// The strip at the top of a server's home page; tapping it opens the 公告 page. It is there before anything about the
    /// server is read, since entering the server does not ask for its card (<c>/info</c>). Once this visit has read the
    /// card (公告 or 服务器设置 did), it shows the first two lines of what the server says about itself, as the Sonolus app
    /// does on a server's home.
    /// </summary>
    internal sealed class SonolusNoticeBar
    {
        internal const float HEIGHT = 116f;
        internal const int LINES = 2;
        internal static string NoDescription => L.T("这个服务器没有写简介，点这里查看公告。");
        internal static string Unread => L.T("点这里查看服务器简介和公告。");
        internal static string Nothing => L.T("这个服务器没有写简介。");

        private readonly RectTransform _root;
        private readonly TextMeshProUGUI _text;

        internal SonolusNoticeBar(Transform content, Action open)
        {
            _root = ServerWidgets.ListItem(content, "Notice", HEIGHT);
            Image background = LibraryWidgets.Panel("Background", _root, LibraryTheme.Radius.ROW, LibraryTheme.Colors.Control);
            LibraryUi.Stretch(background.rectTransform);
            background.raycastTarget = true;
            LibraryWidgets.Outline(background, LibraryTheme.Radius.ROW);

            Image icon = LibraryWidgets.Icon(_root, LibraryIcon.Info, HomeTheme.Colors.Periwinkle, 30f);
            LibraryWidgets.Place(icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(28f, 0f), new Vector2(30f, 30f));
            TextMeshProUGUI caption = LibraryWidgets.Label("Caption", _root, L.T("公告"), LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary,
                FontStyles.Bold);
            float captionWidth = Mathf.Ceil(caption.GetPreferredValues(caption.text).x) + 2f;
            LibraryWidgets.Place(caption.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(70f, 0f), new Vector2(captionWidth, 44f));
            float ruleX = 70f + captionWidth + 18f;
            Image rule = LibraryUi.CreateImage("Rule", _root, HomeTheme.Colors.Periwinkle);
            rule.raycastTarget = false;
            LibraryWidgets.Place(rule.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(ruleX, 0f), new Vector2(2f, HEIGHT - 48f));
            float textLeft = ruleX + 2f + 20f;
            Image chevron = LibraryWidgets.Icon(_root, LibraryIcon.ChevronRight, LibraryTheme.Colors.TextMuted, 24f);
            LibraryWidgets.Place(chevron.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-28f, 0f), new Vector2(24f, 24f));

            _text = ServerWidgets.ServerLabel("Text", _root, string.Empty, LibraryTheme.FontSize.BODY, LibraryTheme.Colors.TextPrimary);
            _text.textWrappingMode = TextWrappingModes.Normal;
            _text.overflowMode = TextOverflowModes.Ellipsis;
            _text.maxVisibleLines = LINES;
            _text.alignment = TextAlignmentOptions.MidlineLeft;
            LibraryWidgets.Inset(_text.rectTransform, textLeft, 14f, 72f, 14f);

            Button button = _root.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = background;
            button.onClick.AddListener(() => open?.Invoke());
            _text.text = Unread;
        }

        internal RectTransform Root => _root;

        internal bool IsShown => _root.gameObject.activeSelf;

        /// <summary>The text on the strip, as laid out (at most <see cref="LINES"/> lines show).</summary>
        internal string Text => _text.text;

        /// <summary>Shows the server's card; null (not read on this visit, or unreadable) shows the plain entry.</summary>
        internal void Set(SonolusServerInfo info, SonolusServerAddress address)
        {
            string text = info == null ? Unread : TextOf(SonolusText.Localize(info.Description, address)) ?? (info.HasPosts ? NoDescription : Nothing);
            _text.text = text;
            _root.gameObject.SetActive(true);
            _root.SetAsFirstSibling();
        }

        /// <summary>
        /// The description's first <see cref="LINES"/> lines, blank ones dropped. The rest is left out rather than cut
        /// with an ellipsis: a line shown whole is not unfinished, and the chevron already says there is more. Only a line
        /// too long for the strip ends in an ellipsis.
        /// </summary>
        internal static string TextOf(string description)
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                return null;
            }

            // Line by line, stopping at the second: a description may run to 8192 characters.
            var lines = new List<string>(LINES);
            int start = 0;
            while (start < description.Length && lines.Count < LINES)
            {
                int end = description.IndexOf('\n', start);
                if (end < 0) end = description.Length;
                string trimmed = description.Substring(start, end - start).Replace("\r", string.Empty).Trim();
                if (trimmed.Length > 0)
                {
                    lines.Add(trimmed);
                }

                start = end + 1;
            }

            return lines.Count == 0 ? null : string.Join("\n", lines);
        }
    }
}
