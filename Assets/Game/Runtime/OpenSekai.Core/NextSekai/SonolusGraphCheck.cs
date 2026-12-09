using System;
using System.Collections.Generic;

namespace OpenSekai.NextSekai
{
    /// <summary>
    /// Load-time checks that let the evaluator stay simple: every function is one it implements, and a Break only
    /// unwinds through control-flow functions, so only those need to watch for it.
    /// </summary>
    internal static class SonolusGraphCheck
    {
        public static bool IsSupported(SonolusOp op)
        {
            switch (op)
            {
                case SonolusOp.AddLifeScheduled:
                case SonolusOp.DrawCurvedB:
                case SonolusOp.DrawCurvedBT:
                case SonolusOp.DrawCurvedL:
                case SonolusOp.DrawCurvedLR:
                case SonolusOp.DrawCurvedR:
                case SonolusOp.DrawCurvedT:
                case SonolusOp.Paint:
                case SonolusOp.Print:
                case SonolusOp.StreamGetNextKey:
                case SonolusOp.StreamGetPreviousKey:
                case SonolusOp.StreamGetValue:
                case SonolusOp.StreamHas:
                // Need the time-scale segments, which this player does not model (it scales beats to time as a whole);
                // the pinned engine never calls them, and a constant stand-in would judge and draw wrongly unnoticed.
                case SonolusOp.TimeToScaledTime:
                case SonolusOp.TimeToStartingScaledTime:
                case SonolusOp.TimeToStartingTime:
                case SonolusOp.TimeToTimeScale:
                    return false;
                default:
                    return op < SonolusOp.StackEnter || op > SonolusOp.StackSetPointer;
            }
        }

        /// <summary>Functions that evaluate their arguments one at a time and stop when a Break is unwinding.</summary>
        public static bool IsControlFlow(SonolusOp op)
        {
            switch (op)
            {
                case SonolusOp.Execute:
                case SonolusOp.Execute0:
                case SonolusOp.If:
                case SonolusOp.Switch:
                case SonolusOp.SwitchWithDefault:
                case SonolusOp.SwitchInteger:
                case SonolusOp.SwitchIntegerWithDefault:
                case SonolusOp.While:
                case SonolusOp.DoWhile:
                case SonolusOp.And:
                case SonolusOp.Or:
                case SonolusOp.JumpLoop:
                case SonolusOp.Block:
                    return true;
                default:
                    return false;
            }
        }

        public static void Verify(SonolusEngine engine)
        {
            var ops = engine.Ops;
            var unsupported = new SortedSet<string>(StringComparer.Ordinal);
            // How many Blocks a Break inside this node can still leave; 0 means none escapes it.
            var escaping = new int[ops.Length];
            for (int node = 0; node < ops.Length; node++)
            {
                var op = ops[node];
                if (op == SonolusOp.Value) continue;
                if (!IsSupported(op)) unsupported.Add(op.ToString());
                int start = engine.ArgumentStarts[node];
                int count = engine.ArgumentCounts[node];
                if (op == SonolusOp.Break)
                {
                    int levels = engine.Ops[engine.Arguments[start]] == SonolusOp.Value
                        ? Math.Max(1, (int)engine.Values[engine.Arguments[start]])
                        : int.MaxValue;
                    if (levels == int.MaxValue || escaping[engine.Arguments[start + 1]] != 0)
                    {
                        throw new NotSupportedException($"Break at node {node} has a computed level or value.");
                    }

                    escaping[node] = levels;
                    continue;
                }

                int inner = 0;
                for (int i = 0; i < count; i++) inner = Math.Max(inner, escaping[engine.Arguments[start + i]]);
                if (inner == 0) continue;
                if (!IsControlFlow(op))
                {
                    throw new NotSupportedException($"A Break unwinds through {op} at node {node}.");
                }

                escaping[node] = op == SonolusOp.Block ? inner - 1 : inner;
            }

            if (unsupported.Count > 0)
            {
                throw new NotSupportedException("The engine uses runtime functions this player does not implement: "
                    + string.Join(", ", unsupported));
            }

            foreach (var archetype in engine.Archetypes)
            {
                for (int i = 0; i < SonolusArchetype.CALLBACK_COUNT; i++)
                {
                    int root = archetype.Root((SonolusCallback)i);
                    if (root >= ops.Length) throw new InvalidOperationException($"{archetype.Name} has a callback past the last node.");
                    if (root >= 0 && escaping[root] != 0)
                    {
                        throw new NotSupportedException($"A Break escapes {archetype.Name}.{(SonolusCallback)i}.");
                    }
                }
            }
        }
    }
}
