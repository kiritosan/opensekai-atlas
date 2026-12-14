using System;
using System.IO;
using System.Runtime.CompilerServices;
using OpenSekai.Shared.Localization;

namespace OpenSekai.NextSekai
{
    // The node evaluator and memory blocks. Semantics follow sonolus.py's reference interpreter
    // (sonolus/backend/interpret.py, sonolus-py 1.3.0): arguments are evaluated left to right, comparisons return
    // 1 or 0, And/Or return the last value they evaluated, IncrementPost returns the new value and IncrementPre the
    // old one. A Break sets _breakLevels; SonolusGraphCheck guarantees it only unwinds through control-flow
    // functions, so only those check it.
    public sealed partial class SonolusPlayRuntime
    {
        private readonly SonolusOp[] _ops;
        private readonly double[] _values;
        private readonly int[] _argumentStarts;
        private readonly int[] _argumentCounts;
        private readonly int[] _arguments;
        private readonly SonolusFastOp[] _fastOps;
        private readonly int[] _fastA;
        private readonly int[] _fastB;
        private int _breakLevels;
        private double _breakValue;
        private double[] _copyScratch = new double[64];

        private void SpendLoopIteration()
        {
            if (--_loopBudget < 0)
                throw new InvalidDataException(L.T("谱面数据让引擎陷入循环，无法游玩（引用可能成环）。"));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private double EvalArg(int node) => _fastOps[node] == SonolusFastOp.Value ? _values[node] : Evaluate(node);

        private double Evaluate(int node)
        {
            switch (_fastOps[node])
            {
                case SonolusFastOp.Value:
                    return _values[node];
                case SonolusFastOp.GetTemp:
                {
                    int i = _fastA[node];
                    return i < _temporaryBlock.Length ? _temporaryBlock[i] : 0.0;
                }
                case SonolusFastOp.GetEntityMemory:
                    return _memory[_currentMemoryBase + _fastA[node]];
                case SonolusFastOp.GetEntityData:
                    return _data[_currentDataBase + _fastA[node]];
                case SonolusFastOp.GetEntityShared:
                    return _shared[_currentSharedBase + _fastA[node]];
                case SonolusFastOp.GetLevelMemory:
                {
                    int i = _fastA[node];
                    return i < _levelMemoryBlock.Length ? _levelMemoryBlock[i] : 0.0;
                }
                case SonolusFastOp.GetLevelData:
                {
                    int i = _fastA[node];
                    return i < _levelDataBlock.Length ? _levelDataBlock[i] : 0.0;
                }
                case SonolusFastOp.GetRuntimeUpdate:
                {
                    int i = _fastA[node];
                    return i < _runtimeUpdateBlock.Length ? _runtimeUpdateBlock[i] : 0.0;
                }
                case SonolusFastOp.GetGlobalBlock:
                {
                    var blk = _blocks[_fastA[node]];
                    int i = _fastB[node];
                    return i < blk.Length ? blk[i] : 0.0;
                }
                case SonolusFastOp.SetTemp:
                {
                    int i = _fastA[node];
                    double val = EvalArg(_fastB[node]);
                    if (i >= _temporaryBlock.Length)
                    {
                        int tempSlot = Slot(TEMPORARY_MEMORY);
                        Array.Resize(ref _blocks[tempSlot], Math.Max(i + 1, _temporaryBlock.Length * 2));
                        _temporaryBlock = _blocks[tempSlot];
                    }

                    _temporaryBlock[i] = val;
                    if (i >= _temporaryUsed) _temporaryUsed = i + 1;
                    return val;
                }
                case SonolusFastOp.SetEntityMemory:
                    return _memory[_currentMemoryBase + _fastA[node]] = EvalArg(_fastB[node]);
                case SonolusFastOp.SetEntityData:
                    return _data[_currentDataBase + _fastA[node]] = EvalArg(_fastB[node]);
                case SonolusFastOp.SetEntityShared:
                    return _shared[_currentSharedBase + _fastA[node]] = EvalArg(_fastB[node]);
                case SonolusFastOp.SetLevelMemory:
                {
                    int i = _fastA[node];
                    double val = EvalArg(_fastB[node]);
                    if (i >= _levelMemoryBlock.Length)
                    {
                        int levelSlot = Slot(LEVEL_MEMORY);
                        Array.Resize(ref _blocks[levelSlot], Math.Max(i + 1, _levelMemoryBlock.Length * 2));
                        _levelMemoryBlock = _blocks[levelSlot];
                    }

                    _levelMemoryBlock[i] = val;
                    return val;
                }
                case SonolusFastOp.Add2:
                    return EvalArg(_fastA[node]) + EvalArg(_fastB[node]);
                case SonolusFastOp.Sub2:
                    return EvalArg(_fastA[node]) - EvalArg(_fastB[node]);
                case SonolusFastOp.Mul2:
                    return EvalArg(_fastA[node]) * EvalArg(_fastB[node]);
                case SonolusFastOp.Div2:
                    return EvalArg(_fastA[node]) / EvalArg(_fastB[node]);
                case SonolusFastOp.Equal2:
                    return EvalArg(_fastA[node]) == EvalArg(_fastB[node]) ? 1.0 : 0.0;
                case SonolusFastOp.NotEqual2:
                    return EvalArg(_fastA[node]) != EvalArg(_fastB[node]) ? 1.0 : 0.0;
                case SonolusFastOp.Greater2:
                    return EvalArg(_fastA[node]) > EvalArg(_fastB[node]) ? 1.0 : 0.0;
                case SonolusFastOp.GreaterOr2:
                    return EvalArg(_fastA[node]) >= EvalArg(_fastB[node]) ? 1.0 : 0.0;
                case SonolusFastOp.Less2:
                    return EvalArg(_fastA[node]) < EvalArg(_fastB[node]) ? 1.0 : 0.0;
                case SonolusFastOp.LessOr2:
                    return EvalArg(_fastA[node]) <= EvalArg(_fastB[node]) ? 1.0 : 0.0;
                default:
                    return EvaluateGeneric(node);
            }
        }

        private double EvaluateGeneric(int node)
        {
            var op = _ops[node];
            if (op == SonolusOp.Value) return _values[node];
            int s = _argumentStarts[node];
            int n = _argumentCounts[node];
            var a = _arguments;
            switch (op)
            {
                // Control flow --------------------------------------------------------------------------------------
                case SonolusOp.Execute:
                {
                    double result = 0.0;
                    for (int i = 0; i < n; i++)
                    {
                        result = Evaluate(a[s + i]);
                        if (_breakLevels != 0) return 0.0;
                    }

                    return result;
                }
                case SonolusOp.Execute0:
                    for (int i = 0; i < n; i++)
                    {
                        Evaluate(a[s + i]);
                        if (_breakLevels != 0) return 0.0;
                    }

                    return 0.0;
                case SonolusOp.If:
                {
                    double test = Evaluate(a[s]);
                    if (_breakLevels != 0) return 0.0;
                    return Evaluate(test != 0.0 ? a[s + 1] : a[s + 2]);
                }
                case SonolusOp.Switch:
                case SonolusOp.SwitchWithDefault:
                {
                    double test = Evaluate(a[s]);
                    if (_breakLevels != 0) return 0.0;
                    int end = op == SonolusOp.SwitchWithDefault ? n - 1 : n;
                    for (int i = 1; i + 1 < end; i += 2)
                    {
                        double value = Evaluate(a[s + i]);
                        if (_breakLevels != 0) return 0.0;
                        if (test == value) return Evaluate(a[s + i + 1]);
                    }

                    return op == SonolusOp.SwitchWithDefault ? Evaluate(a[s + n - 1]) : 0.0;
                }
                case SonolusOp.SwitchInteger:
                case SonolusOp.SwitchIntegerWithDefault:
                {
                    double test = Evaluate(a[s]);
                    if (_breakLevels != 0) return 0.0;
                    int branches = op == SonolusOp.SwitchIntegerWithDefault ? n - 2 : n - 1;
                    if (test >= 0 && test < branches && (int)test == test) return Evaluate(a[s + 1 + (int)test]);
                    return op == SonolusOp.SwitchIntegerWithDefault ? Evaluate(a[s + n - 1]) : 0.0;
                }
                case SonolusOp.While:
                    while (true)
                    {
                        SpendLoopIteration();
                        double test = Evaluate(a[s]);
                        if (_breakLevels != 0 || test == 0.0) return 0.0;
                        Evaluate(a[s + 1]);
                        if (_breakLevels != 0) return 0.0;
                    }
                case SonolusOp.DoWhile:
                    while (true)
                    {
                        SpendLoopIteration();
                        Evaluate(a[s]);
                        if (_breakLevels != 0) return 0.0;
                        double test = Evaluate(a[s + 1]);
                        if (_breakLevels != 0 || test == 0.0) return 0.0;
                    }
                case SonolusOp.And:
                {
                    double result = 0.0;
                    for (int i = 0; i < n; i++)
                    {
                        result = Evaluate(a[s + i]);
                        if (_breakLevels != 0) return 0.0;
                        if (result == 0.0) break;
                    }

                    return result;
                }
                case SonolusOp.Or:
                {
                    double result = 0.0;
                    for (int i = 0; i < n; i++)
                    {
                        result = Evaluate(a[s + i]);
                        if (_breakLevels != 0) return 0.0;
                        if (result != 0.0) break;
                    }

                    return result;
                }
                case SonolusOp.JumpLoop:
                {
                    int index = 0;
                    while (index >= 0 && index < n)
                    {
                        SpendLoopIteration();
                        if (index == n - 1) return Evaluate(a[s + index]);
                        double next = Evaluate(a[s + index]);
                        if (_breakLevels != 0) return 0.0;
                        if (!(next >= 0 && next < n && (int)next == next)) return 0.0;
                        index = (int)next;
                    }

                    return 0.0;
                }
                case SonolusOp.Block:
                {
                    double result = Evaluate(a[s]);
                    if (_breakLevels == 0) return result;
                    if (--_breakLevels > 0) return 0.0;
                    return _breakValue;
                }
                case SonolusOp.Break:
                {
                    int levels = (int)Evaluate(a[s]);
                    double value = Evaluate(a[s + 1]);
                    _breakValue = value;
                    _breakLevels = Math.Max(1, levels);
                    return 0.0;
                }

                // Arithmetic ----------------------------------------------------------------------------------------
                case SonolusOp.Add:
                {
                    if (n == 0) return 0.0;
                    double result = Evaluate(a[s]);
                    for (int i = 1; i < n; i++) result += Evaluate(a[s + i]);
                    return result;
                }
                case SonolusOp.Subtract:
                {
                    if (n == 0) return 0.0;
                    double result = Evaluate(a[s]);
                    for (int i = 1; i < n; i++) result -= Evaluate(a[s + i]);
                    return result;
                }
                case SonolusOp.Multiply:
                {
                    if (n == 0) return 0.0;
                    double result = Evaluate(a[s]);
                    for (int i = 1; i < n; i++) result *= Evaluate(a[s + i]);
                    return result;
                }
                case SonolusOp.Divide:
                {
                    if (n == 0) return 0.0;
                    double result = Evaluate(a[s]);
                    for (int i = 1; i < n; i++) result /= Evaluate(a[s + i]);
                    return result;
                }
                case SonolusOp.Mod:
                {
                    if (n == 0) return 0.0;
                    double result = Evaluate(a[s]);
                    for (int i = 1; i < n; i++) result = SonolusMath.Mod(result, Evaluate(a[s + i]));
                    return result;
                }
                case SonolusOp.Rem:
                {
                    if (n == 0) return 0.0;
                    double result = Evaluate(a[s]);
                    for (int i = 1; i < n; i++) result = SonolusMath.Rem(result, Evaluate(a[s + i]));
                    return result;
                }
                case SonolusOp.Power:
                {
                    if (n == 0) return 0.0;
                    double result = Evaluate(a[s]);
                    for (int i = 1; i < n; i++) result = Math.Pow(result, Evaluate(a[s + i]));
                    return result;
                }
                case SonolusOp.Negate: return -Evaluate(a[s]);
                case SonolusOp.Abs: return Math.Abs(Evaluate(a[s]));
                case SonolusOp.Sign: return SonolusMath.Sign(Evaluate(a[s]));
                case SonolusOp.Floor: return SonolusMath.Floor(Evaluate(a[s]));
                case SonolusOp.Ceil: return SonolusMath.Ceil(Evaluate(a[s]));
                case SonolusOp.Trunc: return SonolusMath.Trunc(Evaluate(a[s]));
                case SonolusOp.Round: return SonolusMath.Round(Evaluate(a[s]));
                case SonolusOp.Frac: return SonolusMath.Frac(Evaluate(a[s]));
                case SonolusOp.Log: return Math.Log(Evaluate(a[s]));
                case SonolusOp.Sin: return Math.Sin(Evaluate(a[s]));
                case SonolusOp.Cos: return Math.Cos(Evaluate(a[s]));
                case SonolusOp.Tan: return Math.Tan(Evaluate(a[s]));
                case SonolusOp.Sinh: return Math.Sinh(Evaluate(a[s]));
                case SonolusOp.Cosh: return Math.Cosh(Evaluate(a[s]));
                case SonolusOp.Tanh: return Math.Tanh(Evaluate(a[s]));
                case SonolusOp.Arcsin: return Math.Asin(Evaluate(a[s]));
                case SonolusOp.Arccos: return Math.Acos(Evaluate(a[s]));
                case SonolusOp.Arctan: return Math.Atan(Evaluate(a[s]));
                case SonolusOp.Arctan2:
                {
                    double y = Evaluate(a[s]);
                    return Math.Atan2(y, Evaluate(a[s + 1]));
                }
                case SonolusOp.Degree: return SonolusMath.Degrees(Evaluate(a[s]));
                case SonolusOp.Radian: return SonolusMath.Radians(Evaluate(a[s]));
                case SonolusOp.Max:
                {
                    double x = Evaluate(a[s]);
                    return SonolusMath.Max(x, Evaluate(a[s + 1]));
                }
                case SonolusOp.Min:
                {
                    double x = Evaluate(a[s]);
                    return SonolusMath.Min(x, Evaluate(a[s + 1]));
                }
                case SonolusOp.Clamp:
                {
                    double x = Evaluate(a[s]);
                    double lo = Evaluate(a[s + 1]);
                    return SonolusMath.Clamp(x, lo, Evaluate(a[s + 2]));
                }
                case SonolusOp.Lerp:
                {
                    double x = Evaluate(a[s]);
                    double y = Evaluate(a[s + 1]);
                    double t = Evaluate(a[s + 2]);
                    return x + (y - x) * t;
                }
                case SonolusOp.LerpClamped:
                {
                    double x = Evaluate(a[s]);
                    double y = Evaluate(a[s + 1]);
                    double t = Evaluate(a[s + 2]);
                    return x + (y - x) * SonolusMath.Clamp01(t);
                }
                case SonolusOp.Unlerp:
                {
                    double lo = Evaluate(a[s]);
                    double hi = Evaluate(a[s + 1]);
                    double value = Evaluate(a[s + 2]);
                    return (value - lo) / (hi - lo);
                }
                case SonolusOp.UnlerpClamped:
                {
                    double lo = Evaluate(a[s]);
                    double hi = Evaluate(a[s + 1]);
                    double value = Evaluate(a[s + 2]);
                    return SonolusMath.Clamp01((value - lo) / (hi - lo));
                }
                case SonolusOp.Remap:
                case SonolusOp.RemapClamped:
                {
                    double fromMin = Evaluate(a[s]);
                    double fromMax = Evaluate(a[s + 1]);
                    double toMin = Evaluate(a[s + 2]);
                    double toMax = Evaluate(a[s + 3]);
                    double value = Evaluate(a[s + 4]);
                    if (op == SonolusOp.Remap) return toMin + (toMax - toMin) * (value - fromMin) / (fromMax - fromMin);
                    return toMin + (toMax - toMin) * SonolusMath.Clamp01((value - fromMin) / (fromMax - fromMin));
                }

                // Comparison and logic ------------------------------------------------------------------------------
                case SonolusOp.Equal:
                {
                    double x = Evaluate(a[s]);
                    return x == Evaluate(a[s + 1]) ? 1.0 : 0.0;
                }
                case SonolusOp.NotEqual:
                {
                    double x = Evaluate(a[s]);
                    return x != Evaluate(a[s + 1]) ? 1.0 : 0.0;
                }
                case SonolusOp.Greater:
                {
                    double x = Evaluate(a[s]);
                    return x > Evaluate(a[s + 1]) ? 1.0 : 0.0;
                }
                case SonolusOp.GreaterOr:
                {
                    double x = Evaluate(a[s]);
                    return x >= Evaluate(a[s + 1]) ? 1.0 : 0.0;
                }
                case SonolusOp.Less:
                {
                    double x = Evaluate(a[s]);
                    return x < Evaluate(a[s + 1]) ? 1.0 : 0.0;
                }
                case SonolusOp.LessOr:
                {
                    double x = Evaluate(a[s]);
                    return x <= Evaluate(a[s + 1]) ? 1.0 : 0.0;
                }
                case SonolusOp.Not: return Evaluate(a[s]) == 0.0 ? 1.0 : 0.0;

                // Memory --------------------------------------------------------------------------------------------
                case SonolusOp.Get:
                {
                    int block = (int)Evaluate(a[s]);
                    return Read(block, (int)Evaluate(a[s + 1]));
                }
                case SonolusOp.GetShifted:
                {
                    int block = (int)Evaluate(a[s]);
                    int offset = (int)Evaluate(a[s + 1]);
                    int index = (int)Evaluate(a[s + 2]);
                    int stride = (int)Evaluate(a[s + 3]);
                    return Read(block, offset + index * stride);
                }
                case SonolusOp.GetPointed:
                {
                    int block = (int)Evaluate(a[s]);
                    int index = (int)Evaluate(a[s + 1]);
                    int offset = (int)Evaluate(a[s + 2]);
                    return Read((int)Read(block, index), (int)(Read(block, index + 1) + offset));
                }
                case SonolusOp.Set:
                {
                    int block = (int)Evaluate(a[s]);
                    int index = (int)Evaluate(a[s + 1]);
                    return Write(block, index, Evaluate(a[s + 2]));
                }
                case SonolusOp.SetShifted:
                {
                    int block = (int)Evaluate(a[s]);
                    int offset = (int)Evaluate(a[s + 1]);
                    int index = (int)Evaluate(a[s + 2]);
                    int stride = (int)Evaluate(a[s + 3]);
                    return Write(block, offset + index * stride, Evaluate(a[s + 4]));
                }
                case SonolusOp.SetPointed:
                {
                    int block = (int)Evaluate(a[s]);
                    int index = (int)Evaluate(a[s + 1]);
                    int offset = (int)Evaluate(a[s + 2]);
                    double value = Evaluate(a[s + 3]);
                    return Write((int)Read(block, index), (int)(Read(block, index + 1) + offset), value);
                }
                case SonolusOp.SetAdd:
                case SonolusOp.SetSubtract:
                case SonolusOp.SetMultiply:
                case SonolusOp.SetDivide:
                case SonolusOp.SetMod:
                case SonolusOp.SetRem:
                case SonolusOp.SetPower:
                {
                    int block = (int)Evaluate(a[s]);
                    int index = (int)Evaluate(a[s + 1]);
                    double value = Evaluate(a[s + 2]);
                    return Write(block, index, Combine(op, Read(block, index), value));
                }
                case SonolusOp.SetAddShifted:
                case SonolusOp.SetSubtractShifted:
                case SonolusOp.SetMultiplyShifted:
                case SonolusOp.SetDivideShifted:
                case SonolusOp.SetModShifted:
                case SonolusOp.SetRemShifted:
                case SonolusOp.SetPowerShifted:
                {
                    int block = (int)Evaluate(a[s]);
                    int offset = (int)Evaluate(a[s + 1]);
                    int index = (int)Evaluate(a[s + 2]);
                    int stride = (int)Evaluate(a[s + 3]);
                    double value = Evaluate(a[s + 4]);
                    int address = offset + index * stride;
                    return Write(block, address, Combine(op, Read(block, address), value));
                }
                case SonolusOp.SetAddPointed:
                case SonolusOp.SetSubtractPointed:
                case SonolusOp.SetMultiplyPointed:
                case SonolusOp.SetDividePointed:
                case SonolusOp.SetModPointed:
                case SonolusOp.SetRemPointed:
                case SonolusOp.SetPowerPointed:
                {
                    int block = (int)Evaluate(a[s]);
                    int index = (int)Evaluate(a[s + 1]);
                    int offset = (int)Evaluate(a[s + 2]);
                    double value = Evaluate(a[s + 3]);
                    int target = (int)Read(block, index);
                    int address = (int)(Read(block, index + 1) + offset);
                    return Write(target, address, Combine(op, Read(target, address), value));
                }
                case SonolusOp.IncrementPost:
                case SonolusOp.IncrementPre:
                case SonolusOp.DecrementPost:
                case SonolusOp.DecrementPre:
                {
                    int block = (int)Evaluate(a[s]);
                    int index = (int)Evaluate(a[s + 1]);
                    return StepInPlace(op, block, index);
                }
                case SonolusOp.IncrementPostShifted:
                case SonolusOp.IncrementPreShifted:
                case SonolusOp.DecrementPostShifted:
                case SonolusOp.DecrementPreShifted:
                {
                    int block = (int)Evaluate(a[s]);
                    int offset = (int)Evaluate(a[s + 1]);
                    int index = (int)Evaluate(a[s + 2]);
                    int stride = (int)Evaluate(a[s + 3]);
                    return StepInPlace(op, block, offset + index * stride);
                }
                case SonolusOp.IncrementPostPointed:
                case SonolusOp.IncrementPrePointed:
                case SonolusOp.DecrementPostPointed:
                case SonolusOp.DecrementPrePointed:
                {
                    int block = (int)Evaluate(a[s]);
                    int index = (int)Evaluate(a[s + 1]);
                    int offset = (int)Evaluate(a[s + 2]);
                    return StepInPlace(op, (int)Read(block, index), (int)(Read(block, index + 1) + offset));
                }
                case SonolusOp.Copy: return Copy(s);

                // Timing and judgment -------------------------------------------------------------------------------
                case SonolusOp.Judge:
                {
                    double source = Evaluate(a[s]);
                    double target = Evaluate(a[s + 1]);
                    double perfectMin = Evaluate(a[s + 2]);
                    double perfectMax = Evaluate(a[s + 3]);
                    double greatMin = Evaluate(a[s + 4]);
                    double greatMax = Evaluate(a[s + 5]);
                    double goodMin = Evaluate(a[s + 6]);
                    double goodMax = Evaluate(a[s + 7]);
                    return SonolusMath.Judge(source - target, perfectMin, perfectMax, greatMin, greatMax, goodMin, goodMax);
                }
                case SonolusOp.JudgeSimple:
                {
                    double source = Evaluate(a[s]);
                    double target = Evaluate(a[s + 1]);
                    double perfect = Evaluate(a[s + 2]);
                    double great = Evaluate(a[s + 3]);
                    double good = Evaluate(a[s + 4]);
                    return SonolusMath.Judge(source - target, -perfect, perfect, -great, great, -good, good);
                }
                case SonolusOp.BeatToBPM:
                case SonolusOp.BeatToStartingBeat:
                case SonolusOp.BeatToStartingTime:
                case SonolusOp.BeatToTime:
                    return BeatFunction(op, Evaluate(a[s]));
                // TimeToScaledTime, TimeToStartingTime, TimeToStartingScaledTime and TimeToTimeScale are refused at
                // load (SonolusGraphCheck.IsSupported) and reach the default case.
                case SonolusOp.Random:
                {
                    double lo = Evaluate(a[s]);
                    double hi = Evaluate(a[s + 1]);
                    return lo + (hi - lo) * _random.NextDouble();
                }
                case SonolusOp.RandomInteger:
                {
                    int lo = (int)Evaluate(a[s]);
                    return _random.Next(lo, (int)Evaluate(a[s + 1]));
                }

                // Host functions ------------------------------------------------------------------------------------
                case SonolusOp.HasSkinSprite: return _activeHost.HasSprite((int)Evaluate(a[s])) ? 1.0 : 0.0;
                case SonolusOp.HasEffectClip: return _activeHost.HasEffectClip((int)Evaluate(a[s])) ? 1.0 : 0.0;
                case SonolusOp.HasParticleEffect: return _activeHost.HasParticleEffect((int)Evaluate(a[s])) ? 1.0 : 0.0;
                case SonolusOp.Draw: return Draw(s);
                case SonolusOp.Spawn: return Spawn(s, n);
                case SonolusOp.Play:
                {
                    int clip = (int)Evaluate(a[s]);
                    _activeHost.PlayEffect(clip, double.NaN, Evaluate(a[s + 1]));
                    return 0.0;
                }
                case SonolusOp.PlayScheduled:
                {
                    int clip = (int)Evaluate(a[s]);
                    double time = Evaluate(a[s + 1]);
                    _activeHost.PlayEffect(clip, time, Evaluate(a[s + 2]));
                    return 0.0;
                }
                case SonolusOp.PlayLooped: return _activeHost.PlayLoopedEffect((int)Evaluate(a[s]), double.NaN);
                case SonolusOp.PlayLoopedScheduled:
                {
                    int clip = (int)Evaluate(a[s]);
                    return _activeHost.PlayLoopedEffect(clip, Evaluate(a[s + 1]));
                }
                case SonolusOp.StopLooped:
                    _activeHost.StopLoopedEffect((int)Evaluate(a[s]), double.NaN);
                    return 0.0;
                case SonolusOp.StopLoopedScheduled:
                {
                    int handle = (int)Evaluate(a[s]);
                    _activeHost.StopLoopedEffect(handle, Evaluate(a[s + 1]));
                    return 0.0;
                }
                case SonolusOp.SpawnParticleEffect: return SpawnParticle(s);
                case SonolusOp.MoveParticleEffect: return MoveParticle(s);
                case SonolusOp.DestroyParticleEffect:
                    _activeHost.DestroyParticleEffect((int)Evaluate(a[s]));
                    return 0.0;
                case SonolusOp.StreamSet:
                case SonolusOp.ExportValue:
                case SonolusOp.DebugLog:
                case SonolusOp.DebugPause:
                    // Replay streams, exported values and debug output have no consumer here.
                    for (int i = 0; i < n; i++) Evaluate(a[s + i]);
                    return 0.0;
                default:
                    if (SonolusMath.IsEase(op)) return SonolusMath.Ease(op, Evaluate(a[s]));
                    throw new NotSupportedException($"Runtime function {op} is not implemented.");
            }
        }

        private static double Combine(SonolusOp op, double current, double value)
        {
            switch (op)
            {
                case SonolusOp.SetAdd:
                case SonolusOp.SetAddShifted:
                case SonolusOp.SetAddPointed:
                    return current + value;
                case SonolusOp.SetSubtract:
                case SonolusOp.SetSubtractShifted:
                case SonolusOp.SetSubtractPointed:
                    return current - value;
                case SonolusOp.SetMultiply:
                case SonolusOp.SetMultiplyShifted:
                case SonolusOp.SetMultiplyPointed:
                    return current * value;
                case SonolusOp.SetDivide:
                case SonolusOp.SetDivideShifted:
                case SonolusOp.SetDividePointed:
                    return current / value;
                case SonolusOp.SetMod:
                case SonolusOp.SetModShifted:
                case SonolusOp.SetModPointed:
                    return SonolusMath.Mod(current, value);
                case SonolusOp.SetRem:
                case SonolusOp.SetRemShifted:
                case SonolusOp.SetRemPointed:
                    return SonolusMath.Rem(current, value);
                default:
                    return Math.Pow(current, value);
            }
        }

        /// <summary>Increment or decrement in place; Post returns the new value and Pre the old one.</summary>
        private double StepInPlace(SonolusOp op, int block, int index)
        {
            double old = Read(block, index);
            bool increment = op == SonolusOp.IncrementPost || op == SonolusOp.IncrementPre
                || op == SonolusOp.IncrementPostShifted || op == SonolusOp.IncrementPreShifted
                || op == SonolusOp.IncrementPostPointed || op == SonolusOp.IncrementPrePointed;
            bool post = op == SonolusOp.IncrementPost || op == SonolusOp.DecrementPost
                || op == SonolusOp.IncrementPostShifted || op == SonolusOp.DecrementPostShifted
                || op == SonolusOp.IncrementPostPointed || op == SonolusOp.DecrementPostPointed;
            double updated = increment ? old + 1 : old - 1;
            Write(block, index, updated);
            return post ? updated : old;
        }

        private double Copy(int s)
        {
            var a = _arguments;
            int sourceBlock = (int)Evaluate(a[s]);
            int sourceIndex = (int)Evaluate(a[s + 1]);
            int targetBlock = (int)Evaluate(a[s + 2]);
            int targetIndex = (int)Evaluate(a[s + 3]);
            int count = (int)Evaluate(a[s + 4]);
            if (count < 0) throw new InvalidOperationException("Copy count must be non-negative.");
            if (_copyScratch.Length < count) _copyScratch = new double[Math.Max(count, _copyScratch.Length * 2)];
            // Read everything first so overlapping ranges copy like the reference interpreter.
            for (int i = 0; i < count; i++) _copyScratch[i] = Read(sourceBlock, sourceIndex + i);
            for (int i = 0; i < count; i++) Write(targetBlock, targetIndex + i, _copyScratch[i]);
            return 0.0;
        }

        private double BeatFunction(SonolusOp op, double beat)
        {
            // The section is the last marker at or before the beat; the first also covers earlier beats.
            double startBeat = _bpmBeats[0];
            double bpm = _bpmValues[0];
            double startTime = 0.0;
            for (int i = 1; i < _bpmBeats.Length; i++)
            {
                if (_bpmBeats[i] > beat) break;
                startTime += (_bpmBeats[i] - startBeat) * 60.0 / bpm;
                startBeat = _bpmBeats[i];
                bpm = _bpmValues[i];
            }

            switch (op)
            {
                case SonolusOp.BeatToBPM: return bpm * _timeScale;
                case SonolusOp.BeatToStartingBeat: return startBeat;
                case SonolusOp.BeatToStartingTime: return startTime / _timeScale;
                default: return (startTime + (beat - startBeat) * 60.0 / bpm) / _timeScale;
            }
        }

        private double Draw(int s)
        {
            var a = _arguments;
            int sprite = (int)Evaluate(a[s]);
            double x1 = Evaluate(a[s + 1]);
            double y1 = Evaluate(a[s + 2]);
            double x2 = Evaluate(a[s + 3]);
            double y2 = Evaluate(a[s + 4]);
            double x3 = Evaluate(a[s + 5]);
            double y3 = Evaluate(a[s + 6]);
            double x4 = Evaluate(a[s + 7]);
            double y4 = Evaluate(a[s + 8]);
            double z = Evaluate(a[s + 9]);
            double alpha = Evaluate(a[s + 10]);
            // Engines draw sprite -1 when the skin lacks every fallback; Sonolus draws nothing.
            if (sprite >= 0) _activeHost.Draw(sprite, x1, y1, x2, y2, x3, y3, x4, y4, z, alpha);
            return 0.0;
        }

        private double SpawnParticle(int s)
        {
            var a = _arguments;
            int effect = (int)Evaluate(a[s]);
            double x1 = Evaluate(a[s + 1]);
            double y1 = Evaluate(a[s + 2]);
            double x2 = Evaluate(a[s + 3]);
            double y2 = Evaluate(a[s + 4]);
            double x3 = Evaluate(a[s + 5]);
            double y3 = Evaluate(a[s + 6]);
            double x4 = Evaluate(a[s + 7]);
            double y4 = Evaluate(a[s + 8]);
            double duration = Evaluate(a[s + 9]);
            bool loop = Evaluate(a[s + 10]) != 0.0;
            return _activeHost.SpawnParticleEffect(effect, x1, y1, x2, y2, x3, y3, x4, y4, duration, loop);
        }

        private double MoveParticle(int s)
        {
            var a = _arguments;
            int handle = (int)Evaluate(a[s]);
            double x1 = Evaluate(a[s + 1]);
            double y1 = Evaluate(a[s + 2]);
            double x2 = Evaluate(a[s + 3]);
            double y2 = Evaluate(a[s + 4]);
            double x3 = Evaluate(a[s + 5]);
            double y3 = Evaluate(a[s + 6]);
            double x4 = Evaluate(a[s + 7]);
            double y4 = Evaluate(a[s + 8]);
            _activeHost.MoveParticleEffect(handle, x1, y1, x2, y2, x3, y3, x4, y4);
            return 0.0;
        }

        /// <summary>Queues a new entity; it becomes active, and initializes, at the start of the next step.</summary>
        private double Spawn(int s, int n)
        {
            var a = _arguments;
            int archetype = (int)Evaluate(a[s]);
            if (archetype < 0 || archetype >= _engine.Archetypes.Count)
            {
                throw new InvalidOperationException($"Spawn of unknown archetype {archetype}.");
            }

            if (n - 1 > _memoryLength) throw new InvalidOperationException("Spawn passes more values than entity memory holds.");
            Span<double> memory = stackalloc double[n - 1];
            for (int i = 1; i < n; i++) memory[i - 1] = Evaluate(a[s + i]);
            int entity = AddEntity(archetype);
            memory.CopyTo(new Span<double>(_memory, entity * _memoryLength, _memoryLength));
            _functionSpawns.Add(entity);
            return 0.0;
        }

        // Memory ----------------------------------------------------------------------------------------------------

        internal static int GlobalBlockSlot(int block) => Slot(block);

        private static int Slot(int block)
        {
            switch (block)
            {
                case RUNTIME_ENVIRONMENT: return 0;
                case RUNTIME_UPDATE: return 1;
                case RUNTIME_TOUCH_ARRAY: return 2;
                case RUNTIME_SKIN_TRANSFORM: return 3;
                case RUNTIME_PARTICLE_TRANSFORM: return 4;
                case RUNTIME_BACKGROUND: return 5;
                case RUNTIME_UI: return 6;
                case RUNTIME_UI_CONFIGURATION: return 7;
                case LEVEL_MEMORY: return 8;
                case LEVEL_DATA: return 9;
                case LEVEL_OPTION: return 10;
                case LEVEL_BUCKET: return 11;
                case LEVEL_SCORE: return 12;
                case LEVEL_LIFE: return 13;
                case ENGINE_ROM: return 14;
                case ARCHETYPE_LIFE: return 15;
                case ARCHETYPE_SCORE: return 16;
                case TEMPORARY_MEMORY: return 17;
                default: return -1;
            }
        }

        private double Read(int block, int index)
        {
            if (index < 0) throw new InvalidOperationException($"Read of block {block} at negative index {index}.");
            switch (block)
            {
                case TEMPORARY_MEMORY: return index < _temporaryBlock.Length ? _temporaryBlock[index] : 0.0;
                case ENTITY_MEMORY: return index < _memoryLength ? _memory[_currentMemoryBase + index] : 0.0;
                case ENTITY_DATA: return index < _dataLength ? _data[_currentDataBase + index] : 0.0;
                case ENTITY_SHARED_MEMORY: return index < _sharedLength ? _shared[_currentSharedBase + index] : 0.0;
                case LEVEL_MEMORY: return index < _levelMemoryBlock.Length ? _levelMemoryBlock[index] : 0.0;
                case LEVEL_DATA: return index < _levelDataBlock.Length ? _levelDataBlock[index] : 0.0;
                case RUNTIME_UPDATE: return index < _runtimeUpdateBlock.Length ? _runtimeUpdateBlock[index] : 0.0;
                case ENTITY_INFO: return Info(_current, index);
                case ENTITY_DESPAWN: return index == 0 ? _despawn[_current] : 0.0;
                case ENTITY_INPUT: return index < ENTITY_INPUT_LENGTH ? _input[_currentInputBase + index] : 0.0;
                case ENTITY_DATA_ARRAY:
                    CheckEntity(index / _dataLength, block);
                    return _data[index];
                case ENTITY_SHARED_MEMORY_ARRAY:
                    CheckEntity(index / _sharedLength, block);
                    return _shared[index];
                case ENTITY_INFO_ARRAY:
                    CheckEntity(index / 3, block);
                    return Info(index / 3, index % 3);
            }

            int slot = Slot(block);
            if (slot < 0) throw new NotSupportedException($"Memory block {block} is not supported.");
            var values = _blocks[slot];
            return index < values.Length ? values[index] : 0.0;
        }

        private double Write(int block, int index, double value)
        {
            if (index < 0) throw new InvalidOperationException($"Write to block {block} at negative index {index}.");
            switch (block)
            {
                case TEMPORARY_MEMORY:
                {
                    if (index >= _temporaryBlock.Length)
                    {
                        int tempSlot = Slot(TEMPORARY_MEMORY);
                        Array.Resize(ref _blocks[tempSlot], Math.Max(index + 1, _temporaryBlock.Length * 2));
                        _temporaryBlock = _blocks[tempSlot];
                    }

                    _temporaryBlock[index] = value;
                    if (index >= _temporaryUsed) _temporaryUsed = index + 1;
                    return value;
                }
                case ENTITY_MEMORY:
                    _memory[_currentMemoryBase + CheckIndex(index, _memoryLength, block)] = value;
                    return value;
                case ENTITY_DATA:
                    _data[_currentDataBase + CheckIndex(index, _dataLength, block)] = value;
                    return value;
                case ENTITY_SHARED_MEMORY:
                    _shared[_currentSharedBase + CheckIndex(index, _sharedLength, block)] = value;
                    return value;
                case ENTITY_INFO:
                case ENTITY_INFO_ARRAY:
                    // The reference runtime writes these into a throwaway copy.
                    return value;
                case ENTITY_DESPAWN:
                    _despawn[_current] = CheckIndex(index, 1, block) == 0 ? value : 0.0;
                    return value;
                case ENTITY_INPUT:
                    _input[_currentInputBase + CheckIndex(index, ENTITY_INPUT_LENGTH, block)] = value;
                    return value;
                case ENTITY_DATA_ARRAY:
                    CheckEntity(index / _dataLength, block);
                    _data[index] = value;
                    return value;
                case ENTITY_SHARED_MEMORY_ARRAY:
                    CheckEntity(index / _sharedLength, block);
                    _shared[index] = value;
                    return value;
            }

            int slot = Slot(block);
            if (slot < 0) throw new NotSupportedException($"Memory block {block} is not supported.");
            var values = _blocks[slot];
            if (index >= values.Length)
            {
                Array.Resize(ref _blocks[slot], Math.Max(index + 1, values.Length * 2));
                values = _blocks[slot];
                if (block == LEVEL_MEMORY) _levelMemoryBlock = values;
                else if (block == LEVEL_DATA) _levelDataBlock = values;
                else if (block == RUNTIME_UPDATE) _runtimeUpdateBlock = values;
            }

            values[index] = value;
            return value;
        }

        private double Info(int entity, int index)
        {
            switch (index)
            {
                case 0: return entity;
                case 1: return _archetypes[entity];
                case 2: return _states[entity];
                default: return 0.0;
            }
        }

        private void CheckEntity(int entity, int block)
        {
            if (entity >= _entityCount) throw new InvalidOperationException($"Block {block} names entity {entity}, past the last one.");
        }

        private static int CheckIndex(int index, int length, int block)
        {
            if (index >= length) throw new InvalidOperationException($"Write past the end of block {block} at {index}.");
            return index;
        }
    }
}
