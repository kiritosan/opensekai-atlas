using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace OpenSekai.Tests.EditMode.Live
{
	/// <summary>
	/// Two bugs in a row came from reading a value that was not the clock: a cached
	/// <c>OffsetJudgeTime</c> that had never been refreshed, and <c>Time.frameCount</c> which counts
	/// engine frames instead of seconds. This test is a ratchet: it forbids the patterns from coming
	/// back, so the next person cannot reintroduce them by accident.
	/// </summary>
	[TestFixture]
	public class SingleTimeSourceTests
	{
		private static readonly string[] _offsetJudgeTimeReaders =
		{
			// The declaration, the refresh in Excute, the pool reset, and the pair note helper that
			// keeps the cache for the view. Nothing on the judging path may read it.
			"NoteBase.cs",
			"LiveUtility.cs",
		};

		// Not a file allowlist: each entry is one source line (trimmed) allowed to read the frame counter,
		// listed once per occurrence. Any other line in the same file that reads it fails the test, and an
		// entry whose line is gone fails it too, so the list never allows more than the code needs.
		// Comment lines are not code and are not checked.
		private static readonly Dictionary<string, string[]> _frameCountLines = new Dictionary<string, string[]>
		{
			// Autoplay samples its DSP clock once per rendered frame: only the cache check and its stamp.
			["BaseLiveController.cs"] = new[]
			{
				"if (_noteClockFrame != Time.frameCount)",
				"_noteClockFrame = Time.frameCount;",
			},
			// The two views only use the frame number to dedupe feedback inside a single displayed frame,
			// which is a rendering concern.
			["JudgmentView.cs"] = new[]
			{
				"if (Time.frameCount != _frame)",
				"_frame = Time.frameCount;",
			},
			["TapEffectView.cs"] = new[]
			{
				"if (_lastFrame < Time.frameCount - 1)",
				"_lastFrame = Time.frameCount;",
				"_lastFrame = Time.frameCount;",
				"_lastFrame = Time.frameCount;",
			},
			// The capture exports the frame as a correlation key. Durations use realtime seconds.
			["LatencyCapture.cs"] = new[]
			{
				"Frame = Time.frameCount, Touch = touch, Finger = finger, Phase = phase,",
			},
			// BeginFrame only skips a second anchor update in the same rendered frame; the anchor is
			// computed from the audio clock and the engine time it is given, not from the frame count.
			["NextSekaiSoundOutput.cs"] = new[]
			{
				"if (_anchorFrame == UnityEngine.Time.frameCount) return;",
				"_anchorFrame = UnityEngine.Time.frameCount;",
			},
		};

		private static IEnumerable<FileInfo> RuntimeSources()
		{
			string root = Path.Combine(Application_dataPath(), "Game", "Runtime");
			foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
			{
				yield return new FileInfo(path);
			}
		}

		private static string Application_dataPath()
		{
			return UnityEngine.Application.dataPath;
		}

		[Test]
		public void OnlyTheOwnerRefreshesTheCachedJudgeOffset()
		{
			var offenders = new List<string>();
			foreach (FileInfo file in RuntimeSources())
			{
				if (Array.IndexOf(_offsetJudgeTimeReaders, file.Name) >= 0)
				{
					continue;
				}

				string text = File.ReadAllText(file.FullName);
				if (text.Contains(".OffsetJudgeTime"))
				{
					offenders.Add(file.Name);
				}
			}

			Assert.That(offenders, Is.Empty,
				"Judge against the clock (NoteBase.JudgeOffsetAt / MusicScoreInfo.time), not the cached OffsetJudgeTime: " +
				string.Join(", ", offenders));
		}

		[Test]
		public void JudgingNeverCountsEngineFrames()
		{
			var offenders = new List<string>();
			var unused = new Dictionary<string, List<string>>();
			foreach (KeyValuePair<string, string[]> entry in _frameCountLines)
			{
				unused[entry.Key] = new List<string>(entry.Value);
			}

			string interfaceRoot = Path.GetFullPath(Path.Combine(Application_dataPath(), "Game", "Runtime", "OpenSekai", "App", "UI"))
				+ Path.DirectorySeparatorChar;
			foreach (FileInfo file in RuntimeSources())
			{
				// Interface pages spread their building over rendered frames on purpose (one step per
				// frame, so a tap stays under budget). They judge nothing, so the frame is the right unit.
				if (Path.GetFullPath(file.FullName).StartsWith(interfaceRoot, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				string[] lines = File.ReadAllLines(file.FullName);
				unused.TryGetValue(file.Name, out List<string> allowed);
				for (int i = 0; i < lines.Length; i++)
				{
					string line = lines[i].Trim();
					if (!line.Contains("Time.frameCount") || line.StartsWith("//", StringComparison.Ordinal))
					{
						continue;
					}

					// Each allowed line is used up by one occurrence, so a copy of it elsewhere in the file fails.
					if (allowed == null || !allowed.Remove(line))
					{
						offenders.Add(file.Name + ":" + (i + 1) + ": " + line);
					}
				}
			}

			var stale = new List<string>();
			foreach (KeyValuePair<string, List<string>> entry in unused)
			{
				foreach (string line in entry.Value)
				{
					stale.Add(entry.Key + ": " + line);
				}
			}

			Assert.That(offenders, Is.Empty,
				"Engine frames are not a time base (1 frame is 6 ms at 165 Hz and 17 ms at 60). Use ReferenceFrame, or, for a "
				+ "rendering-only dedupe, add the exact line to _frameCountLines with the reason:\n  " + string.Join("\n  ", offenders));
			Assert.That(stale, Is.Empty,
				"These allowed frame-counter lines are gone; remove them from _frameCountLines:\n  " + string.Join("\n  ", stale));
		}
	}
}
