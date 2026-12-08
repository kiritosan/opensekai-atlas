using UnityEngine;

namespace Sekai
{
	internal sealed class VolumeService
	{
		private float _master = 1f;
		private float _bgm = 1f;
		private float _se = 1f;

		internal float Bgm => _master * _bgm;
		internal float SoundEffect => _master * _se;
		internal float Note => SoundEffect * SoundManager.NOTE_GAIN; // Applied after note limiting.
		internal float CompanionVoice(float volume) => _master * Mathf.Clamp01(volume) * .75f;

		internal void Set(float master, float bgm, float se)
		{
			_master = Mathf.Clamp01(master);
			_bgm = Mathf.Clamp(bgm, 0f, AudioSourceGain.MAX_VOLUME);
			_se = Mathf.Clamp(se, 0f, AudioSourceGain.MAX_VOLUME);
		}
	}
}
