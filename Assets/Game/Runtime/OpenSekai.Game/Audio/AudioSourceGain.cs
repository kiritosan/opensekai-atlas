using UnityEngine;

namespace Sekai
{
    /// <summary>
    /// Volume past an <see cref="AudioSource"/>'s ceiling of 1: the sources on this object play at the setting divided
    /// by the boost, and this filter scales their samples back up. At or under 100% it stays enabled and passes the
    /// samples through untouched. Objects reused in a live (the audio runtime's playback pool, made outside the run)
    /// carry it from the start (<see cref="Attach"/>); elsewhere it is added the first time a setting goes above 100%.
    /// </summary>
    /// <remarks>
    /// Never switch the component off to bypass it. A script filter disabled before the mixer has run it breaks the
    /// whole mix, not only its own source (1.1.4): the output turns into a steady buzz and every other sound,
    /// the music included, drops out of it until the filter is enabled again.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class AudioSourceGain : MonoBehaviour
    {
        /// <summary>Highest volume the settings offer: 200%.</summary>
        public const float MAX_VOLUME = 2f;

        /// <summary>
        /// The filter's own ceiling: a 200% setting on top of a fixed make-up gain of 2 for quietly mastered clips
        /// (<see cref="ApplyAmplitude"/>). A setting alone never asks for more than <see cref="MAX_VOLUME"/>.
        /// </summary>
        public const float MAX_BOOST = 4f;

        private volatile float _boost = 1f;

        /// <summary>The factor the filter applies now: 1 while it is idle.</summary>
        public float Boost => _boost;

        /// <summary>
        /// Plays <paramref name="source"/> at <paramref name="volume"/> (a setting, up to <see cref="MAX_VOLUME"/>)
        /// times <paramref name="fade"/>. The boost follows the setting alone, so a fade stays a smooth ramp on the source.
        /// </summary>
        public static void Apply(AudioSource source, float volume, float fade = 1f)
        {
            if (source == null)
            {
                return;
            }

            float boost = SetBoost(source.gameObject, volume);
            source.volume = Mathf.Max(0f, volume) * Mathf.Max(0f, fade) / boost;
        }

        /// <summary>
        /// Plays <paramref name="source"/> at a linear <paramref name="amplitude"/> that may pass the settings' 200%: a
        /// setting times a fixed make-up gain, up to <see cref="MAX_BOOST"/>. The source takes the part up to 1 and the
        /// filter the rest, so neither its volume nor a one-shot's volume scale ever goes above 1.
        /// </summary>
        public static void ApplyAmplitude(AudioSource source, float amplitude)
        {
            if (source == null)
            {
                return;
            }

            float level = Mathf.Clamp(amplitude, 0f, MAX_BOOST);
            float boost = 1f;
            if (source.TryGetComponent(out AudioSourceGain gain))
            {
                boost = gain.FollowBoost(level);
            }
            else if (level > 1f)
            {
                boost = source.gameObject.AddComponent<AudioSourceGain>().FollowBoost(level);
            }

            source.volume = level / boost;
        }

        /// <summary>
        /// Sets the boost on <paramref name="target"/> for this setting and returns it; divide the sources' volume by
        /// it. Adds the filter when the setting first goes above 100% and the object has none.
        /// </summary>
        public static float SetBoost(GameObject target, float volume)
        {
            if (target == null)
            {
                return 1f;
            }

            if (target.TryGetComponent(out AudioSourceGain gain))
            {
                return gain.Follow(volume);
            }

            float boost = BoostFor(volume);
            if (boost > 1f)
            {
                target.AddComponent<AudioSourceGain>().Follow(volume);
            }

            return boost;
        }

        /// <summary>
        /// The filter on <paramref name="target"/>, added now if it has none and left idle (boost 1, passing the
        /// samples through), for an object whose later plays must not add components: call it where the object is made.
        /// </summary>
        public static AudioSourceGain Attach(GameObject target)
        {
            if (target == null)
            {
                return null;
            }

            if (!target.TryGetComponent(out AudioSourceGain gain))
            {
                gain = target.AddComponent<AudioSourceGain>();
            }

            gain.Follow(1f);
            return gain;
        }

        /// <summary>Sets this object's boost for <paramref name="volume"/> and returns it; allocates nothing.</summary>
        public float Follow(float volume) => FollowBoost(BoostFor(volume));

        // Only the factor changes: see the remarks on why the component is never switched off.
        private float FollowBoost(float level)
        {
            float boost = Mathf.Clamp(level, 1f, MAX_BOOST);
            _boost = boost;
            return boost;
        }

        private static float BoostFor(float volume) => Mathf.Clamp(volume, 1f, MAX_VOLUME);

        private void OnAudioFilterRead(float[] data, int channels)
        {
            float boost = _boost;
            if (boost == 1f)
            {
                return;
            }

            for (int i = 0; i < data.Length; i++)
            {
                data[i] *= boost;
            }
        }
    }
}
