using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using OpenSekai.NextSekai;

namespace OpenSekai.Tests.Core
{
    /// <summary>
    /// Runtime-function semantics the upstream levels never reach (division by zero, rounding ties, the
    /// Sonolus naming of increments, Break), checked on a one-archetype engine built in the test. The allocation
    /// budget of a frame is checked in EditMode (SonolusPlayRuntimeAllocationTests), where Unity can measure it.
    /// </summary>
    public class SonolusPlayRuntimeTests
    {
        // The tiny engine's preprocess stores result i in LevelMemory[i].
        private static double[] Run(params string[] expressions)
        {
            var nodes = new List<string>();
            var results = new List<int>();
            for (int i = 0; i < expressions.Length; i++)
            {
                int value = new ExpressionParser(expressions[i], nodes).Parse();
                int block = Constant(nodes, SonolusPlayRuntime.LEVEL_MEMORY);
                int index = Constant(nodes, i);
                results.Add(Function(nodes, "Set", block, index, value));
            }

            int root = Function(nodes, "Execute", results.ToArray());
            string play = "{\"archetypes\":[{\"name\":\"A\",\"hasInput\":false,\"imports\":[],\"exports\":[],"
                + "\"preprocess\":{\"index\":" + root + ",\"order\":0}}],\"nodes\":[" + string.Join(",", nodes)
                + "],\"entityDataLength\":1,\"entityMemoryLength\":1,\"entitySharedMemoryLength\":1}";
            var engine = SonolusEngine.Load(new MemoryStream(Encoding.UTF8.GetBytes(play)), null, Array.Empty<byte>());
            var level = new SonolusLevel(0, new[] { new SonolusLevelEntity("A", null, null) });
            var runtime = new SonolusPlayRuntime(engine, level, new NullSonolusPlayHost(), 16.0 / 9.0);
            runtime.Prepare();
            var values = new double[expressions.Length];
            for (int i = 0; i < values.Length; i++) values[i] = runtime.ReadGlobal(SonolusPlayRuntime.LEVEL_MEMORY, i);
            return values;
        }

        [Test]
        public void DivisionByZeroFollowsIeee()
        {
            var values = Run("Divide(1, 0)", "Divide(-1, 0)", "Divide(0, 0)");

            Assert.That(values[0], Is.EqualTo(double.PositiveInfinity));
            Assert.That(values[1], Is.EqualTo(double.NegativeInfinity));
            Assert.That(double.IsNaN(values[2]), Is.True);
        }

        [Test]
        public void ModTakesTheDivisorsSignAndRemTheDividends()
        {
            var values = Run("Mod(-1, 3)", "Mod(1, -3)", "Rem(-1, 3)", "Frac(-0.25)");

            Assert.That(values, Is.EqualTo(new[] { 2.0, -2.0, -1.0, 0.75 }));
        }

        [Test]
        public void RoundSendsHalvesToEven()
        {
            Assert.That(Run("Round(2.5)", "Round(3.5)", "Round(-2.5)"), Is.EqualTo(new[] { 2.0, 4.0, -2.0 }));
        }

        [Test]
        public void IncrementPostReturnsTheNewValueAndPreTheOld()
        {
            // TemporaryMemory starts at 0 in every callback.
            var values = Run("IncrementPost(10000, 0)", "IncrementPre(10000, 0)", "Get(10000, 0)");

            Assert.That(values, Is.EqualTo(new[] { 1.0, 1.0, 2.0 }));
        }

        [Test]
        public void AndAndOrReturnTheLastValueTheyEvaluated()
        {
            Assert.That(Run("And(2, 3)", "And(2, 0, 5)", "Or(0, 4)", "Or(0, 0)"), Is.EqualTo(new[] { 3.0, 0.0, 4.0, 0.0 }));
        }

        [Test]
        public void BreakLeavesTheBlockWithItsValue()
        {
            var values = Run("Block(Execute(Set(10000, 0, 1), Break(1, 7), Set(10000, 0, 2)))", "Get(10000, 0)",
                "Block(Execute(Block(Break(2, 9)), 5))");

            // The Set before the Break ran, the one after it did not.
            Assert.That(values, Is.EqualTo(new[] { 7.0, 1.0, 9.0 }));
        }

        [Test]
        public void JumpLoopFollowsReturnedIndices()
        {
            // 0 -> 2 -> 1 -> 3 (the last branch's value is the result).
            Assert.That(Run("JumpLoop(2, 3, 1, 42)"), Is.EqualTo(new[] { 42.0 }));
        }

        [TestCase("While(1, 0)")]
        [TestCase("DoWhile(0, 1)")]
        [TestCase("JumpLoop(0, 42)")]
        public void EndlessLoopsFailInsteadOfHanging(string expression)
        {
            // A level whose references form a cycle can send upstream's chain walks round forever.
            Assert.Throws<InvalidDataException>(() => Run(expression));
        }

        [Test]
        public void UnsupportedFunctionsAreRejectedAtLoad()
        {
            string play = "{\"archetypes\":[],\"nodes\":[{\"value\":0},{\"func\":\"StackPush\",\"args\":[0]}],"
                + "\"entityDataLength\":1,\"entityMemoryLength\":1,\"entitySharedMemoryLength\":1}";

            var error = Assert.Throws<NotSupportedException>(() =>
                SonolusEngine.Load(new MemoryStream(Encoding.UTF8.GetBytes(play)), null, Array.Empty<byte>()));
            Assert.That(error.Message, Does.Contain("StackPush"));
        }

        // The time-scale segment functions have no implementation here (the runtime scales beats to time as a whole)
        // and the pinned engine calls none of them: an engine that does is refused at load, not run with a constant.
        [TestCase("TimeToScaledTime")]
        [TestCase("TimeToStartingTime")]
        [TestCase("TimeToStartingScaledTime")]
        [TestCase("TimeToTimeScale")]
        public void UnimplementedTimeScaleFunctionsAreRejectedAtLoad(string function)
        {
            string play = "{\"archetypes\":[],\"nodes\":[{\"value\":0},{\"func\":\"" + function + "\",\"args\":[0]}],"
                + "\"entityDataLength\":1,\"entityMemoryLength\":1,\"entitySharedMemoryLength\":1}";

            var error = Assert.Throws<NotSupportedException>(() =>
                SonolusEngine.Load(new MemoryStream(Encoding.UTF8.GetBytes(play)), null, Array.Empty<byte>()));
            Assert.That(error.Message, Does.Contain(function));
        }

        [Test]
        public void ReferencesThatNameNoEntityReadAsZero()
        {
            // The Next SEKAI editor writes display names as references to nothing: {"name":"editorName","ref":"Default"}.
            string play = "{\"archetypes\":[{\"name\":\"A\",\"hasInput\":false,\"imports\":[{\"name\":\"target\",\"index\":0}],"
                + "\"exports\":[]}],\"nodes\":[{\"value\":0}],\"entityDataLength\":1,\"entityMemoryLength\":1,\"entitySharedMemoryLength\":1}";
            var engine = SonolusEngine.Load(new MemoryStream(Encoding.UTF8.GetBytes(play)), null, Array.Empty<byte>());
            var level = new SonolusLevel(0, new[]
            {
                new SonolusLevelEntity("A", "first", new[] { new SonolusLevelValue("target", 0, "second") }),
                new SonolusLevelEntity("A", "second", new[] { new SonolusLevelValue("target", 0, "Default") }),
            });

            var runtime = new SonolusPlayRuntime(engine, level, new NullSonolusPlayHost(), 16.0 / 9.0);

            Assert.That(runtime.EntityData(0, 0), Is.EqualTo(1.0));
            Assert.That(runtime.EntityData(1, 0), Is.EqualTo(0.0));
        }

        private static int Constant(List<string> nodes, double value)
        {
            nodes.Add("{\"value\":" + value.ToString("R", CultureInfo.InvariantCulture) + "}");
            return nodes.Count - 1;
        }

        private static int Function(List<string> nodes, string name, params int[] arguments)
        {
            nodes.Add("{\"func\":\"" + name + "\",\"args\":[" + string.Join(",", arguments) + "]}");
            return nodes.Count - 1;
        }

        /// <summary>Parses <c>Name(arg, ...)</c> and numbers into compiled-engine nodes, children first.</summary>
        private sealed class ExpressionParser
        {
            private readonly string _text;
            private readonly List<string> _nodes;
            private int _position;

            public ExpressionParser(string text, List<string> nodes)
            {
                _text = text;
                _nodes = nodes;
            }

            public int Parse()
            {
                SkipSpaces();
                int start = _position;
                if (char.IsLetter(_text[_position]))
                {
                    while (char.IsLetterOrDigit(_text[_position])) _position++;
                    string name = _text.Substring(start, _position - start);
                    Expect('(');
                    var arguments = new List<int>();
                    SkipSpaces();
                    while (_text[_position] != ')')
                    {
                        arguments.Add(Parse());
                        SkipSpaces();
                        if (_text[_position] == ',') _position++;
                    }

                    _position++;
                    return Function(_nodes, name, arguments.ToArray());
                }

                while (_position < _text.Length && "+-.0123456789".IndexOf(_text[_position]) >= 0) _position++;
                return Constant(_nodes, double.Parse(_text.Substring(start, _position - start), CultureInfo.InvariantCulture));
            }

            private void Expect(char c)
            {
                SkipSpaces();
                if (_text[_position] != c) throw new FormatException($"Expected '{c}' at {_position} in {_text}");
                _position++;
            }

            private void SkipSpaces()
            {
                while (_position < _text.Length && _text[_position] == ' ') _position++;
            }
        }
    }
}
