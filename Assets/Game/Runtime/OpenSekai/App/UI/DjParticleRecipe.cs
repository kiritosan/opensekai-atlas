using System.IO;
using UnityEngine;

namespace OpenSekai.App.UI
{
    // The importer authenticates the layout and content of this compact stream before decoding.
    internal sealed class DjParticleRecipe
    {
        internal float Life { get; }
        internal Vector2 Width { get; }
        internal Vector2 Height { get; }
        internal Vector2 Speed { get; }
        internal Vector2 Angle { get; }
        internal float Radius { get; }
        internal float Damping { get; }
        internal float Delay { get; }
        internal int Count { get; }
        internal float Rate { get; }
        internal float Duration { get; }
        internal AnimationCurve X { get; }
        internal AnimationCurve Y { get; }
        internal Gradient Tint { get; }

        internal static DjParticleRecipe[] Read(byte[] data)
        {
            using var reader = new BinaryReader(new MemoryStream(data));
            var layers = new DjParticleRecipe[15];
            for (int i = 0; i < layers.Length; i++) layers[i] = new DjParticleRecipe(reader);
            if (reader.BaseStream.Position != data.Length) throw new InvalidDataException("DJ layers");
            return layers;
        }

        private DjParticleRecipe(BinaryReader reader)
        {
            float Next() => reader.ReadSingle();
            Vector2 Range() => new(Next(), Next());
            Life = Next();
            Width = Range();
            Height = Range();
            Speed = Range();
            Angle = Range();
            Radius = Next();
            Damping = Next();
            Delay = Next();
            Count = (int)Next();
            Rate = Next();
            Duration = Next();
            X = Curve(reader);
            Y = Curve(reader);
            var colors = new GradientColorKey[reader.ReadByte()];
            for (int i = 0; i < colors.Length; i++)
            {
                float time = Next();
                colors[i] = new GradientColorKey(new Color(Next(), Next(), Next()), time);
            }
            var alpha = new GradientAlphaKey[reader.ReadByte()];
            for (int i = 0; i < alpha.Length; i++)
            {
                float time = Next();
                alpha[i] = new GradientAlphaKey(Next(), time);
            }
            Tint = new Gradient();
            Tint.SetKeys(colors, alpha);
        }

        internal static AnimationCurve Curve(BinaryReader reader)
        {
            var keys = new Keyframe[reader.ReadByte()];
            float scale = reader.ReadSingle();
            for (int i = 0; i < keys.Length; i++)
                keys[i] = new Keyframe(reader.ReadSingle(), reader.ReadSingle() * scale,
                    reader.ReadSingle() * scale, reader.ReadSingle() * scale,
                    reader.ReadSingle(), reader.ReadSingle()) { weightedMode = (WeightedMode)reader.ReadByte() };
            return new AnimationCurve(keys);
        }
    }
}
