using System;
using System.Collections.Generic;
using OpenSekai.Shared.Localization;

namespace Sekai
{
	/// <summary>
	/// The text behind the wording keys that the ported dialogs and prefabs still name (the live pause
	/// dialogs, the shared one- and two-button dialogs, the header). Each key reads its text through
	/// <see cref="L"/> when asked, so it follows the interface language. The original game's wording tables
	/// are gone; a key not listed here reads as empty, as a missing key always did.
	/// </summary>
	public static class WordingManager
	{
		private static readonly Dictionary<string, Func<string>> _texts = new Dictionary<string, Func<string>>(StringComparer.Ordinal)
		{
			["WORD_OK"] = () => L.TC("button", "确定"),
			["WORD_CANCEL"] = () => L.TC("button", "取消"),
			["WORD_RETRY"] = () => L.TC("button", "重试"),
			["WORD_ABORT"] = () => L.TC("button", "退出"),
			["WORD_HOME"] = () => L.TC("button", "主页"),
			["WORD_RETURN_LIVE"] = () => L.TC("button", "返回打歌"),
			["WORD_PLAYER_ID"] = () => L.T("玩家 ID"),
			["MSG_PAUSE_LIVE"] = () => L.T("已暂停。\n要继续打歌吗？"),
			["MSG_PAUSE_LIVE_RETRY"] = () => L.T("要从头重新开始这一局吗？"),
			["MSG_PAUSE_LIVE_ABORT"] = () => L.T("将中断这一局并返回。\n确定吗？"),
			// An instrumental track's vocal line shows a dash.
			["WORD_INSTRUMENTLE_VERSION_NAMES"] = () => L.Keep("-"),
		};

		public static string Get(string key) =>
			key != null && _texts.TryGetValue(key, out Func<string> text) ? text() : string.Empty;

		public static string GetFormat(string key, params object[] args)
		{
			string format = Get(key);
			return args != null && args.Length > 0 ? string.Format(format, args) : format;
		}
	}
}
