using System;
using UnityEngine;

namespace OpenSekai.App.UI
{
    internal sealed class DjMixer : IDisposable
    {
        private readonly GameObject _root;
        private readonly AudioSource _keys;
        private readonly AudioSource _deck;
        private readonly AudioClip _tap;
        private readonly AudioClip _forward;
        private readonly AudioClip _reverse;
        private double _lastStroke = double.NegativeInfinity;
        private int _lastTapFrame = -1;

        internal DjMixer(Transform parent, DjSamples sounds, float volume)
        {
            // Keep these off the music source's GameObject so the deck filter only processes music.
            _root = new GameObject("DjEffects");
            _root.transform.SetParent(parent, false);
            _keys = _root.AddComponent<AudioSource>();
            _deck = _root.AddComponent<AudioSource>();
            _keys.playOnAwake = _deck.playOnAwake = false;
            _keys.volume = Mathf.Clamp01(volume * .28f);
            _deck.volume = Mathf.Clamp01(volume * .49f);
            _tap = Clip("Tap", sounds.Tap);
            _forward = Clip("Forward", sounds.Forward);
            _reverse = Clip("Reverse", sounds.Reverse);
        }

        private static AudioClip Clip(string name, DjSamples.Sound sound)
        {
            var clip = AudioClip.Create(name, sound.Pcm.Length / sound.Channels, sound.Channels, sound.Rate, false);
            clip.SetData(sound.Pcm, 0);
            return clip;
        }

        internal void Tap()
        {
            if (_lastTapFrame == Time.frameCount) return;
            _lastTapFrame = Time.frameCount;
            _keys.PlayOneShot(_tap);
        }

        internal void Stroke(float direction, double time)
        {
            double interval = time - _lastStroke;
            if (interval < .075) return;
            _lastStroke = time;
            _deck.pitch = Mathf.Lerp(1.19f, .95f, Mathf.InverseLerp(.08f, .32f, (float)interval));
            _deck.PlayOneShot(direction > 0 ? _forward : _reverse);
        }

        internal void Stop()
        {
            _keys.Stop();
            _deck.Stop();
        }

        public void Dispose()
        {
            Stop();
            UnityEngine.Object.Destroy(_root);
            UnityEngine.Object.Destroy(_tap);
            UnityEngine.Object.Destroy(_forward);
            UnityEngine.Object.Destroy(_reverse);
        }
    }
}
