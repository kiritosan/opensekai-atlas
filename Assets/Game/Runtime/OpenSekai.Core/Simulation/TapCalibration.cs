using System;

namespace OpenSekai.Shared.Live.Simulation
{
	/// <summary>
	/// Taps of the settings' timing preview against its notes, one on every beat from time zero. A tap
	/// matches the nearest note inside the tap note's Bad window, like a live; the last few errors give
	/// an average that the audio latency can be moved by.
	/// </summary>
	public sealed class TapCalibration
	{
		/// <summary>Seconds either side of a note that a tap still reaches it: the tap note's Bad window.</summary>
		public const double MATCH_WINDOW_SECONDS = 0.125d;

		/// <summary>Errors the average is taken over.</summary>
		public const int CAPACITY = 16;

		/// <summary>Taps the average needs before it is worth applying.</summary>
		public const int MIN_SAMPLES = 4;

		private readonly double[] _errors = new double[CAPACITY];
		private int _next;
		private int _count;

		/// <summary>Errors held, up to <see cref="CAPACITY"/>.</summary>
		public int Count => _count;

		/// <summary>Average error in milliseconds; positive means late. Zero without taps.</summary>
		public double MeanMs
		{
			get
			{
				if (_count == 0) return 0d;
				double sum = 0d;
				for (int i = 0; i < _count; i++) sum += _errors[i];
				return sum / _count;
			}
		}

		/// <summary>Standard deviation of the errors in milliseconds. Zero under two taps.</summary>
		public double SpreadMs
		{
			get
			{
				if (_count < 2) return 0d;
				double mean = MeanMs;
				double sum = 0d;
				for (int i = 0; i < _count; i++) sum += (_errors[i] - mean) * (_errors[i] - mean);
				return Math.Sqrt(sum / (_count - 1));
			}
		}

		/// <summary>True once enough taps were made for <see cref="SuggestAudioLatency"/> to be offered.</summary>
		public bool CanSuggest => _count >= MIN_SAMPLES;

		/// <summary>
		/// The closest note to a tap at <paramref name="logicTime"/>, with notes every
		/// <paramref name="interval"/> seconds from zero. The matching window cannot overlap adjacent notes.
		/// </summary>
		/// <param name="logicTime">The tap on the judge clock, judge offset applied (<see cref="TimingCompensation.LogicTime"/>).</param>
		/// <param name="errorSeconds">Tap minus note; positive means late.</param>
		public static bool TryMatch(double logicTime, double interval, out long noteIndex, out double errorSeconds,
			double windowSeconds = MATCH_WINDOW_SECONDS)
		{
			noteIndex = -1;
			errorSeconds = 0d;
			if (!(interval > 0d) || double.IsNaN(logicTime) || double.IsInfinity(logicTime)) return false;

			long index = (long)Math.Round(logicTime / interval, MidpointRounding.AwayFromZero);
			if (index < 0) return false;
			double error = logicTime - index * interval;
			if (Math.Abs(error) > windowSeconds || Math.Abs(error) >= interval * 0.5d) return false;

			noteIndex = index;
			errorSeconds = error;
			return true;
		}

		/// <summary>
		/// The grade a tap note gives an error: 0 Perfect, 1 Great, 2 Good, 3 Bad (windows of 2.5, 5, 6.5 and
		/// 7.5 frames at 60 fps, as docs/reference/judging.md lists for <c>Normal</c>).
		/// </summary>
		public static int GradeOf(double errorSeconds)
		{
			double frames = Math.Abs(errorSeconds) * 60d;
			return frames <= 2.5d + 1e-9d ? 0 : frames <= 5d + 1e-9d ? 1 : frames <= 6.5d + 1e-9d ? 2 : 3;
		}

		/// <summary>Keeps one error, dropping the oldest once full.</summary>
		public void Add(double errorMs)
		{
			if (double.IsNaN(errorMs) || double.IsInfinity(errorMs)) return;
			_errors[_next] = errorMs;
			_next = (_next + 1) % CAPACITY;
			if (_count < CAPACITY) _count++;
		}

		public void Clear()
		{
			_next = 0;
			_count = 0;
		}

		/// <summary>
		/// The audio latency that centres the taps so far: taps follow the click they hear, and a larger
		/// latency plays the track earlier and moves the chart's clock back by as much, so the average error is
		/// added to it. Whole milliseconds, clamped like the setting.
		/// </summary>
		public float SuggestAudioLatency(float currentMs) =>
			TimingCompensation.ClampAudioLatency((float)Math.Round(currentMs + MeanMs, MidpointRounding.AwayFromZero));
	}
}
