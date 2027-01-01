using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CaelithasEngine.Rendering.Tests.Devices;

/// <summary>Finds wrong device addresses in AMD's machine code (RDNA 1 and 2), which its shader compiler is known to make (docs/design/gpu-workarounds.md).</summary>
/// <remarks>
/// It asks one question of every load, store and atomic through an address, scalar loads included, and of every sum that makes one: do both halves come from the same 64-bit
/// address, on every path that leads there? What it can't follow counts as a finding too.
/// <para>
/// It follows <b>one thread</b> through the code. AMD's GPUs run 32 or 64 threads in step and switch some off by a mask (<c>exec</c>), so both sides of an
/// <c>if</c> run one after the other, and a write reaches only the threads that are on. The state is therefore this thread's bit in <c>exec</c> and in every
/// saved mask, which are kept apart, and for each register where its value may come from, which is joined where paths meet.
/// </para>
/// <para>
/// One form is right without a whole address: the driver hands in only the low half of where its own tables lie, the push constants and the descriptor
/// sets, as they share their upper 32 bits with the code, and the shader takes those from the program counter. A multisampled image has a second descriptor
/// at the same place of a window of its own, whose upper 32 bits the driver writes into the shader as a number (PAL's <c>VaRange::ShadowDescriptorTable</c>).
/// </para>
/// <para>
/// Where registers run out, the compiler keeps scalars in single lanes of a vector register, which are followed too, and other values in the thread's own
/// memory (<c>scratch_</c>). What comes back from there is a number to this reader, so an address that was kept there is a finding where it is used.
/// </para>
/// Nothing found is no proof that a shader is right: it doesn't look at indices, offsets or descriptors, and so not at what goes through one either
/// (<c>s_buffer_load</c>, <c>buffer_</c>, <c>image_</c>), whose range the GPU checks. A way to memory that it doesn't know is a finding.
/// </remarks>
internal static partial class AmdMachineCode
{
    // Where a register's value may come from. A Word is a definition's line and the number of the 32-bit word it wrote: an address is two that follow each other.
    private const long Constant = 0;
    private const long Number = 1;
    private const long NotZero = 2;
    private const long FirstWord = 1 << 16;

    private const int Vcc = 106;
    private const int M0 = 124;
    private const int Scc = 125;
    private const int Exec = 126;
    private const int Scalars = 128;
    private const int Vectors = 256;
    private const int Registers = Vectors + 256;

    // More combinations of masks than this at one place, and the reader gives up on the shader. The proof's largest needs far fewer.
    private const int MostStates = 4096;

    private static readonly bool[] BothWays = [true, false];

    /// <summary>The faults in one stage's machine code, each with the line it is on.</summary>
    public static List<string> Faults(string text) => new Reader(text).Read();

    private enum Reason
    {
        NeverReached,
        UnknownWay,
        Unknown,
        Half,
        SometimesZero,
        Zero,
        HalfAdded,
    }

    // Registers First to Last, or none for a constant or anything else.
    private readonly record struct Operand(string Text, int First, int Last)
    {
        public bool IsRegister => First >= 0;

        public bool IsVector => First >= Vectors;

        public bool IsConstant => First < 0 && ConstantText().IsMatch(Text);
    }

    private sealed record Instruction(string Text, string Name, Operand[] Operands);

    private sealed class State
    {
        public required int[] Values { get; init; }

        // This thread's bit in each scalar register that holds a mask, or null: not known, or no mask. 64 threads take two registers, and the thread is in the first.
        public required bool?[] Bits { get; init; }

        public State Copy() => new() { Values = [.. Values], Bits = [.. Bits] };
    }

    private sealed class Reader
    {
        private readonly Instruction?[] _lines;
        private readonly Dictionary<string, int> _labels = new(StringComparer.Ordinal);
        private readonly int[] _blockOf;
        private readonly List<int> _starts = [];
        private readonly HashSet<int>[] _live;
        private readonly Dictionary<string, State>[] _states;
        private readonly Queue<(int Block, string Key)> _work = new();

        // Sets of sources by number, so that a register is one int. 0 is the empty one: nothing known to have been written.
        private readonly List<long[]> _sets = [[]];
        private readonly Dictionary<string, int> _setNumbers = new(StringComparer.Ordinal) { [""] = 0 };
        private readonly Dictionary<(int, int), int> _unions = [];

        // The first words of what is known to be an address: it was used as one, or read from memory by a scalar load of two words.
        private readonly HashSet<long> _addresses = [];

        // The two low operands of each sum, until the line that adds the high ones.
        private readonly Dictionary<int, (int A, int B)> _sums = [];

        // What any thread that is on has in the vector register that this line reads for all.
        private readonly Dictionary<int, int> _firstLane = [];

        // Scalars the compiler ran out of registers for, kept in single lanes of a vector register: where each such lane stands behind the registers in a state.
        private readonly Dictionary<(int Register, string Lane), int> _lanes = [];
        private readonly HashSet<int> _programCounters = [];
        private readonly HashSet<int> _reached = [];

        // The scalar loads that read the driver's own tables.
        private readonly HashSet<int> _tables = [];
        private readonly SortedDictionary<int, Reason> _found = [];
        private bool _reports;
        private bool _gaveUp;

        public Reader(string text)
        {
            var lines = text.Split('\n').Select(line => line.Split(';')[0].Trim()).ToArray();
            _lines = new Instruction?[lines.Length];
            var starts = new SortedSet<int> { 0 };
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].EndsWith(':'))
                {
                    _labels[lines[i][..^1]] = i;
                    starts.Add(i);
                }
                else if (lines[i].Length > 0)
                {
                    _lines[i] = Parse(lines[i]);
                    if (_lines[i] is { Name: "v_writelane_b32" or "v_readlane_b32" } lane && lane.Operands[2].IsConstant)
                    {
                        _lanes.TryAdd((lane.Operands[lane.Name == "v_writelane_b32" ? 0 : 1].First, lane.Operands[2].Text), Registers + _lanes.Count);
                    }

                    if (EndsBlock(_lines[i]!) && i + 1 < lines.Length)
                    {
                        starts.Add(i + 1);
                    }
                }
            }

            _starts.AddRange(starts);
            _blockOf = new int[lines.Length];
            for (var b = 0; b < _starts.Count; b++)
            {
                Array.Fill(_blockOf, b, _starts[b], EndOf(b) - _starts[b]);
            }

            _live = LiveScalars();
            _states = [.. _starts.Select(_ => new Dictionary<string, State>(StringComparer.Ordinal))];
        }

        public List<string> Read()
        {
            // What a register holds at the start belongs to the driver: each its own word, so that an address handed in is one.
            var start = new State { Values = new int[Registers + _lanes.Count], Bits = new bool?[Scalars] };
            for (var r = 0; r < Registers; r++)
            {
                start.Values[r] = Set(Word(-1, r));
            }

            Array.Fill(start.Values, Set(Number), Registers, _lanes.Count);
            start.Bits[Exec] = true;
            Reach(0, start);
            Follow();

            // Which words are addresses is known only now, so what depends on it is said in rounds of their own.
            _reports = true;
            for (var known = -1; known != _addresses.Count + _tables.Count && !_gaveUp;)
            {
                known = _addresses.Count + _tables.Count;
                _found.Clear();
                for (var b = 0; b < _states.Length; b++)
                {
                    foreach (var state in _states[b].Values.ToArray())
                    {
                        Run(b, state.Copy());
                    }
                }

                Follow();
            }

            // What the reader never came to, it can't speak for.
            for (var i = 0; i < _lines.Length; i++)
            {
                if (_lines[i] is { } line && TakesAddress(line.Name) && !_reached.Contains(i))
                {
                    _found[i] = Reason.NeverReached;
                }
            }

            var found = _found.Select(f => $"{f.Key + 1}: {_lines[f.Key]!.Text} {Say(f.Value)}").ToList();
            if (_gaveUp)
            {
                found.Add($"1: the whole shader can't be followed: more than {MostStates} combinations of masks");
            }

            return found;
        }

        private static string Say(Reason reason) => reason switch
        {
            Reason.Zero => "reads near address 0, as the pointer was left out",
            Reason.SometimesZero => "reads near address 0 on one path, as the pointer was left out there",
            Reason.Half => "reads or writes through half of another pointer",
            Reason.HalfAdded => "adds half of another pointer",
            Reason.UnknownWay => "can't be followed: the reader doesn't know this way to memory",
            Reason.NeverReached => "can't be followed: no thread seems to come here",
            _ => "can't be followed: its address isn't one that was read or handed in",
        };

        private void Follow()
        {
            while (_work.TryDequeue(out var next) && !_gaveUp)
            {
                Run(next.Block, _states[next.Block][next.Key].Copy());
            }
        }

        private int EndOf(int block) => block + 1 < _starts.Count ? _starts[block + 1] : _lines.Length;

        // Joins a state into a block. Only masks that are read again tell states apart.
        private void Reach(int line, State state)
        {
            if (line >= _lines.Length)
            {
                return;
            }

            var block = _blockOf[line];
            var key = new StringBuilder(state.Bits[Exec] == true ? "on" : "off");
            for (var r = 0; r < Scalars; r++)
            {
                if (r != Exec && !_live[block].Contains(r))
                {
                    state.Bits[r] = null;
                }
                else if (r != Exec && state.Bits[r] is { } bit)
                {
                    key.Append(CultureInfo.InvariantCulture, $" {r}{(bit ? '+' : '-')}");
                }
            }

            var name = key.ToString();
            if (!_states[block].TryGetValue(name, out var known))
            {
                _gaveUp |= _states[block].Count >= MostStates;
                _states[block].Add(name, state.Copy());
                _work.Enqueue((block, name));
                return;
            }

            var grew = false;
            for (var r = 0; r < known.Values.Length; r++)
            {
                var both = Union(known.Values[r], state.Values[r]);
                grew |= both != known.Values[r];
                known.Values[r] = both;
            }

            if (grew)
            {
                _work.Enqueue((block, name));
            }
        }

        private void Run(int block, State state)
        {
            var end = EndOf(block);
            for (var i = _starts[block]; i < end; i++)
            {
                if (_lines[i] is not { } line)
                {
                    continue;
                }

                if (line.Name == "s_endpgm")
                {
                    return;
                }

                if (line.Name.StartsWith("s_branch", StringComparison.Ordinal) || line.Name.StartsWith("s_cbranch", StringComparison.Ordinal))
                {
                    Branch(i, line, state);
                    return;
                }

                if (WritesExec(line))
                {
                    foreach (var after in SwitchThreads(i, line, state))
                    {
                        Reach(i + 1, after);
                    }

                    return;
                }

                Step(i, line, state);
            }

            Reach(end, state);
        }

        // A thread that is on keeps the mask from being empty. One that is off can't tell.
        private void Branch(int i, Instruction line, State state)
        {
            var (on, vcc) = (state.Bits[Exec], state.Bits[Vcc]);
            var (jumps, stays) = line.Name switch
            {
                "s_branch" => (true, false),
                "s_cbranch_execz" => (on != true, true),
                "s_cbranch_execnz" => (true, on != true),
                "s_cbranch_vccz" => (vcc != true, true),
                "s_cbranch_vccnz" => (true, vcc != true),
                _ => (true, true),
            };
            if (jumps)
            {
                Reach(_labels[line.Operands[0].Text], state.Copy());
            }

            if (stays)
            {
                Reach(i + 1, state);
            }
        }

        private void Step(int i, Instruction line, State state)
        {
            var (name, o) = (line.Name, line.Operands);
            var on = state.Bits[Exec] == true;
            LoseLanes(line, state);
            if (name.StartsWith("global_", StringComparison.Ordinal))
            {
                Access(i, line, state, on);
            }
            else if (name.StartsWith("s_load_", StringComparison.Ordinal) || name.StartsWith("s_buffer_load_", StringComparison.Ordinal) || name.StartsWith("buffer_load_", StringComparison.Ordinal))
            {
                if (name.StartsWith("s_load_", StringComparison.Ordinal))
                {
                    // Whether this thread is on or off: a scalar load runs for all of them at once.
                    _reached.Add(i);
                    CheckScalar(i, state.Values[o[1].First], state.Values[o[1].First + 1], isDescriptor: name == "s_load_dwordx8");
                }

                WriteWords(i, o[0], state, on);
                if (name == "s_load_dwordx2")
                {
                    _addresses.Add(Word(i, 0));
                }
            }
            else if (TakesAddress(name))
            {
                _reached.Add(i);
                Report(i, Reason.UnknownWay);
                Copy(state, o, on, _ => Set(Number));
            }
            else if (name == "s_getpc_b64")
            {
                _programCounters.Add(i);
                WriteWords(i, o[0], state, on);
            }
            else if (name is "s_add_u32" or "v_add_co_u32" or "v_add_co_u32_e32" or "v_add_co_u32_e64")
            {
                var vector = name[0] == 'v';
                var (a, b) = (Read(state, o[vector ? 2 : 1], 0), Read(state, o[vector ? 3 : 2], 0));
                if (on || !vector)
                {
                    _sums[i] = (a, b);
                    if (Any(a, _addresses.Contains) || Any(b, _addresses.Contains))
                    {
                        _addresses.Add(Word(i, 0));
                    }

                    Write(state, o[0].First, Set(Word(i, 0)));
                    Write(state, vector ? o[1].First : Scc, Set(Carry(i)));
                }
            }
            else if (name is "s_addc_u32" or "v_add_co_ci_u32_e32" or "v_add_co_ci_u32_e64")
            {
                var vector = name[0] == 'v';
                if (on || !vector)
                {
                    var carry = Sources(vector ? Read(state, o[4], 0) : state.Values[Scc]);
                    var (c, d) = (Read(state, o[vector ? 2 : 1], 0), Read(state, o[vector ? 3 : 2], 0));
                    Write(state, o[0].First, carry.Length == 1 && carry[0] < 0 ? High(i, (int)(-carry[0] - 1), c, d) : Set(Number));
                    Write(state, vector ? o[1].First : Scc, Set(Number));
                }
            }
            else if (name.StartsWith("v_readfirstlane", StringComparison.Ordinal))
            {
                var all = _firstLane.GetValueOrDefault(i);
                if (on && Union(all, Read(state, o[1], 0)) is var grown && grown != all)
                {
                    // Threads that are off here get this value as well.
                    _firstLane[i] = all = grown;
                    foreach (var key in _states[_blockOf[i]].Keys)
                    {
                        _work.Enqueue((_blockOf[i], key));
                    }
                }

                Write(state, o[0].First, all);
            }
            else if (name == "v_writelane_b32")
            {
                // One lane, whichever threads are on.
                state.Values[o[0].First] = Set(Number);
                if (o[2].IsConstant)
                {
                    state.Values[_lanes[(o[0].First, o[2].Text)]] = Read(state, o[1], 0);
                }
            }
            else if (name == "v_readlane_b32" && o[2].IsConstant)
            {
                Write(state, o[0].First, state.Values[_lanes[(o[1].First, o[2].Text)]]);
            }
            else if (name is "v_mov_b32_e32" or "v_mov_b32_e64" or "v_mov_b32_dpp" or "s_mov_b32" or "s_mov_b64" or "s_movk_i32")
            {
                Copy(state, o, on, r => Read(state, o[1], r));
            }
            else if (name is "v_cndmask_b32_e32" or "v_cndmask_b32_e64" or "s_cselect_b32" or "s_cselect_b64")
            {
                Copy(state, o, on, r => Union(Read(state, o[1], r), Read(state, o[2], r)));
            }
            else if (name == "v_swap_b32")
            {
                if (on)
                {
                    (state.Values[o[0].First], state.Values[o[1].First]) = (state.Values[o[1].First], state.Values[o[0].First]);
                }
            }
            else if (name == "v_lshlrev_b64" && o[2].IsConstant)
            {
                Copy(state, o, on, _ => Set(Constant));
            }
            else if (!WritesNothing(name))
            {
                // A sum's carry or a comparison's mask may be the second one written.
                Copy(state, o, on, _ => Set(Number));
                if (name.StartsWith("v_sub_co", StringComparison.Ordinal) || name.StartsWith("v_subrev_co", StringComparison.Ordinal) || name.StartsWith("v_mad_u64", StringComparison.Ordinal) || name.StartsWith("v_div_scale", StringComparison.Ordinal))
                {
                    Write(state, o[1].First, Set(Number));
                }

                if (name.StartsWith("s_", StringComparison.Ordinal) && !KeepsCarry().IsMatch(name))
                {
                    state.Values[Scc] = Set(Number);
                }
            }
            else if (name.StartsWith("s_cmp", StringComparison.Ordinal) || name.StartsWith("s_bitcmp", StringComparison.Ordinal))
            {
                state.Values[Scc] = Set(Number);
            }

            KeepMask(line, state, on);
        }

        // Any other use of a vector register that holds scalars in its lanes may have changed them, by threads this reader doesn't follow.
        private void LoseLanes(Instruction line, State state)
        {
            if (_lanes.Count == 0 || (line.Name is "v_writelane_b32" or "v_readlane_b32" && line.Operands[2].IsConstant))
            {
                return;
            }

            foreach (var ((register, _), at) in _lanes)
            {
                if (line.Operands.Any(o => o.First <= register && register <= o.Last))
                {
                    state.Values[at] = Union(state.Values[at], Set(Number));
                }
            }
        }

        // Loads, stores and atomics: [what is loaded,] the address, [what is stored,] and a scalar address or "off".
        private void Access(int i, Instruction line, State state, bool on)
        {
            var (name, o) = (line.Name, line.Operands);
            var loads = name.StartsWith("global_load", StringComparison.Ordinal) || (name.StartsWith("global_atomic", StringComparison.Ordinal) && line.Text.EndsWith(" glc", StringComparison.Ordinal));
            if (!on)
            {
                return;
            }

            _reached.Add(i);
            var (address, scalar) = (o[loads ? 1 : 0], o[^1]);
            if (scalar.IsRegister)
            {
                Check(i, state.Values[scalar.First], state.Values[scalar.First + 1]);
                if (Any(Read(state, address, 0), _addresses.Contains))
                {
                    Report(i, Reason.Half);
                }
            }
            else
            {
                Check(i, state.Values[address.First], state.Values[address.First + 1]);
            }

            if (loads)
            {
                WriteWords(i, o[0], state, on);
            }
        }

        // The driver's own tables: a high half from the program counter, and a low one that was handed in or read from such a table, but is no pointer's.
        private void CheckScalar(int i, int lowSet, int highSet, bool isDescriptor)
        {
            var (low, high) = (Sources(lowSet), Sources(highSet));
            if (low.Length > 0 && high.Length > 0
                && (high.All(source => source >= FirstWord && _programCounters.Contains(LineOf(source))) || (isDescriptor && high is [NotZero]))
                && low.All(source => source >= FirstWord && !_addresses.Contains(source) && (LineOf(source) < 0 || _tables.Contains(LineOf(source)))))
            {
                _tables.Add(i);
                return;
            }

            Check(i, lowSet, highSet);
        }

        private void Check(int i, int lowSet, int highSet)
        {
            var (low, high) = (Sources(lowSet), Sources(highSet));
            if (low.Length == 0 || high.Length == 0)
            {
                return;
            }

            if (high.All(source => source == Constant))
            {
                Report(i, Reason.Zero);
                return;
            }

            foreach (var source in high)
            {
                if (source == Constant)
                {
                    Report(i, Reason.SometimesZero);
                }
                else if (source < FirstWord)
                {
                    Report(i, Reason.Unknown);
                }
                else if (low.Contains(source - 1))
                {
                    _addresses.Add(source - 1);
                }
                else if (!_programCounters.Contains(LineOf(source)))
                {
                    Report(i, Reason.Half);
                }
            }

            if (low.Any(source => source < FirstWord ? !high.Any(h => h < FirstWord) : !high.Contains(source + 1)))
            {
                Report(i, high.Contains(Constant) ? Reason.SometimesZero : Reason.Half);
            }
        }

        // The high half of a sum whose low half line `at` made: an address and a number, never halves of two.
        private int High(int i, int at, int c, int d)
        {
            var (a, b) = _sums.GetValueOrDefault(at);
            var (low, high) = (Sources(Union(a, b)), Sources(Union(c, d)));
            foreach (var source in low.Where(source => source >= FirstWord))
            {
                if (high.Contains(source + 1))
                {
                    _addresses.Add(source);
                    _addresses.Add(Word(at, 0));
                }
                else if (_addresses.Contains(source))
                {
                    Report(at, Reason.HalfAdded);
                }
            }

            if (high.Any(source => source >= FirstWord && _addresses.Contains(source - 1) && !low.Contains(source - 1))
                || (Sources(a) is { Length: > 0 } first && first.All(_addresses.Contains) && Sources(b) is { Length: > 0 } second && second.All(_addresses.Contains)))
            {
                Report(at, Reason.HalfAdded);
            }

            // A path on which both high halves are constants has no address in it.
            var none = Any(c, source => source is Constant or NotZero) && Any(d, source => source is Constant or NotZero);
            var some = high.Any(source => source >= FirstWord) ? Set(Word(at, 1)) : high.Any(source => source == Number) ? Set(Number) : 0;
            return none ? Union(some, Set(Constant)) : some;
        }

        private void Report(int line, Reason reason)
        {
            if (_reports && (!_found.TryGetValue(line, out var known) || known < reason))
            {
                _found[line] = reason;
            }
        }

        // What an instruction makes of the thread's bits, for masks kept in scalar registers.
        private static void KeepMask(Instruction line, State state, bool on)
        {
            var (name, o) = (line.Name, line.Operands);
            if (WritesNothing(name) || o.Length == 0 || !o[0].IsRegister)
            {
                return;
            }

            // A second result: a sum's carry.
            if (o.Length > 1 && name.StartsWith("v_add_co", StringComparison.Ordinal) && !o[1].IsVector)
            {
                state.Bits[o[1].First] = on ? null : false;
            }

            if (o[0].IsVector)
            {
                return;
            }

            bool? bit = name.StartsWith("v_cmp", StringComparison.Ordinal) ? (on ? null : false) : Mask(name, o, state);
            for (var r = o[0].First; r <= o[0].Last; r++)
            {
                state.Bits[r] = null;
            }

            state.Bits[o[0].First] = bit;
        }

        private static bool? Mask(string name, Operand[] o, State state)
        {
            var operation = Width().Replace(name, "");
            if (o.Length < 2 || operation == name)
            {
                return null;
            }

            var a = Bit(o[1], state);
            return operation switch
            {
                "s_mov" => a,
                "s_not" => !a,
                "s_wqm" => a == true ? true : null,
                _ when o.Length < 3 => null,
                "s_cselect" => a == Bit(o[2], state) ? a : null,
                _ => Combine(operation[2..], a, Bit(o[2], state)),
            };
        }

        private static bool? Combine(string operation, bool? a, bool? b) => operation switch
        {
            "and" => a & b,
            "or" => a | b,
            "xor" => a ^ b,
            "andn2" => a & !b,
            "orn2" => a | !b,
            "andn1" => !a & b,
            "orn1" => !a | b,
            "nand" => !(a & b),
            "nor" => !(a | b),
            "xnor" => !(a ^ b),
            _ => null,
        };

        private static bool? Bit(Operand operand, State state) => operand.Text switch
        {
            "-1" => true,
            "0" => false,
            _ => operand.IsRegister && !operand.IsVector ? state.Bits[operand.First] : null,
        };

        // An instruction that writes exec. Where the thread's new bit isn't known, both ways are followed, each with what it says of the masks it came from.
        private IEnumerable<State> SwitchThreads(int i, Instruction line, State state)
        {
            var (name, o) = (line.Name, line.Operands);
            var on = state.Bits[Exec];
            if (name.StartsWith("v_cmpx", StringComparison.Ordinal))
            {
                foreach (var way in on == true ? BothWays : [false])
                {
                    var after = state.Copy();
                    after.Bits[Exec] = way;
                    yield return after;
                }

                yield break;
            }

            var saves = name.Contains("_saveexec", StringComparison.Ordinal);
            var both = name.Contains("_wrexec", StringComparison.Ordinal);
            var operation = Width().Replace(name, "").Replace("_saveexec", "", StringComparison.Ordinal).Replace("_wrexec", "", StringComparison.Ordinal);
            var source = saves || both ? o[1] : default;
            foreach (var guess in Guesses(saves || both ? [source] : o[1..], state))
            {
                var after = state.Copy();
                foreach (var (register, value) in guess)
                {
                    after.Bits[register] = value;
                }

                var bit = saves || both ? Combine(operation[2..], Bit(source, after), on) : Mask(name, o, after);
                foreach (var way in bit is { } known ? [known] : BothWays)
                {
                    var last = after.Copy();
                    if (saves || both)
                    {
                        for (var r = o[0].First; r <= o[0].Last; r++)
                        {
                            (last.Bits[r], last.Values[r]) = (null, Set(Number));
                        }

                        last.Bits[o[0].First] = saves ? on : way;
                    }

                    last.Values[Scc] = Set(Number);
                    last.Bits[Exec] = way;
                    yield return last;
                }
            }
        }

        // Every way the masks among the operands may be for this thread that aren't known.
        private static List<List<(int Register, bool Value)>> Guesses(Operand[] operands, State state)
        {
            var all = new List<List<(int, bool)>> { new() };
            foreach (var register in operands.Where(o => o.IsRegister && !o.IsVector && o.First != Exec && state.Bits[o.First] is null).Select(o => o.First).Distinct())
            {
                all = [.. all.SelectMany(_ => BothWays, (guess, value) => (List<(int, bool)>)[.. guess, (register, value)])];
            }

            return all;
        }

        private static void Copy(State state, Operand[] o, bool on, Func<int, int> value)
        {
            if (o.Length == 0 || !o[0].IsRegister || (o[0].IsVector && !on))
            {
                return;
            }

            var written = Enumerable.Range(0, o[0].Last - o[0].First + 1).Select(value).ToArray();
            written.CopyTo(state.Values, o[0].First);
        }

        private void WriteWords(int i, Operand to, State state, bool on) => Copy(state, [to], on, r => Set(Word(i, r)));

        private static void Write(State state, int register, int set)
        {
            if (register >= 0)
            {
                state.Values[register] = set;
            }
        }

        private int Read(State state, Operand operand, int word) =>
            operand.IsConstant ? Set(word > 0 || operand.Text is "0" or "0x0" or "null" ? Constant : NotZero) : operand.IsRegister ? state.Values[Math.Min(operand.First + word, operand.Last)] : Set(Number);

        // The scalar registers that are read at or after each block's start before they are written again.
        private HashSet<int>[] LiveScalars()
        {
            var live = _starts.Select(_ => new HashSet<int>()).ToArray();
            for (var grew = true; grew;)
            {
                grew = false;
                for (var b = live.Length - 1; b >= 0; b--)
                {
                    var now = new HashSet<int>();
                    var last = Enumerable.Range(_starts[b], EndOf(b) - _starts[b]).LastOrDefault(i => _lines[i] is not null, -1);
                    var name = last < 0 ? "" : _lines[last]!.Name;
                    if (name.Contains("branch", StringComparison.Ordinal))
                    {
                        now.UnionWith(live[_blockOf[_labels[_lines[last]!.Operands[0].Text]]]);
                    }

                    if (name is not ("s_branch" or "s_endpgm") && b + 1 < live.Length)
                    {
                        now.UnionWith(live[b + 1]);
                    }

                    for (var i = EndOf(b) - 1; i >= _starts[b]; i--)
                    {
                        if (_lines[i] is not { } line)
                        {
                            continue;
                        }

                        var writes = !WritesNothing(line.Name) && line.Operands.Length > 0;
                        if (writes && line.Operands[0] is { IsRegister: true, IsVector: false } to)
                        {
                            now.ExceptWith(Enumerable.Range(to.First, to.Last - to.First + 1));
                        }

                        foreach (var operand in line.Operands.Skip(writes ? 1 : 0).Where(o => o.IsRegister && !o.IsVector))
                        {
                            now.UnionWith(Enumerable.Range(operand.First, operand.Last - operand.First + 1));
                        }

                        if (line.Name.StartsWith("s_cbranch_vcc", StringComparison.Ordinal))
                        {
                            now.Add(Vcc);
                        }
                    }

                    if (!now.SetEquals(live[b]))
                    {
                        (live[b], grew) = (now, true);
                    }
                }
            }

            return live;
        }

        private static long Word(int line, int word) => FirstWord + (((line + 1L) * 1024) + word);

        private static int LineOf(long word) => (int)((word - FirstWord) / 1024) - 1;

        private static long Carry(int line) => -line - 1L;

        private long[] Sources(int set) => _sets[set];

        private bool Any(int set, Func<long, bool> test) => _sets[set].Any(test);

        private int Set(params long[] sources)
        {
            var key = string.Join(' ', sources);
            if (!_setNumbers.TryGetValue(key, out var number))
            {
                _setNumbers.Add(key, number = _sets.Count);
                _sets.Add(sources);
            }

            return number;
        }

        private int Union(int a, int b)
        {
            if (a == b || b == 0)
            {
                return a;
            }

            if (a == 0)
            {
                return b;
            }

            var pair = (Math.Min(a, b), Math.Max(a, b));
            if (!_unions.TryGetValue(pair, out var union))
            {
                _unions.Add(pair, union = Set([.. _sets[a].Union(_sets[b]).Order()]));
            }

            return union;
        }
    }

    private static bool WritesExec(Instruction line) =>
        line.Name.StartsWith("v_cmpx", StringComparison.Ordinal) || line.Name.Contains("exec_b", StringComparison.Ordinal)
        || (line.Operands.Length > 0 && line.Operands[0].First == Exec && !WritesNothing(line.Name));

    private static bool EndsBlock(Instruction line) =>
        WritesExec(line) || line.Name is "s_endpgm" or "s_branch" || line.Name.StartsWith("s_cbranch", StringComparison.Ordinal);

    // What reads or writes memory, but not through a descriptor, nor at an offset into the thread's own memory (scratch).
    private static bool TakesAddress(string name) => Memory().IsMatch(name) && !Described().IsMatch(name);

    // Instructions whose first operand is read, or none at all.
    private static bool WritesNothing(string name) => Silent().IsMatch(name);

    private static Instruction Parse(string text)
    {
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0
            ? new Instruction(text, text, [])
            : new Instruction(text, text[..space], [.. Commas().Split(text[(space + 1)..].Trim()).Select(ParseOperand)]);
    }

    // The first word of each: what follows are modifiers, such as offset:96.
    private static Operand ParseOperand(string text)
    {
        var word = text.Trim().Split(' ')[0];
        if (RegisterText().Match(word) is { Success: true } register)
        {
            var first = int.Parse(register.Groups["first"].Value, CultureInfo.InvariantCulture);
            var last = register.Groups["last"] is { Success: true } end ? int.Parse(end.Value, CultureInfo.InvariantCulture) : first;
            var from = register.Groups["kind"].Value == "v" ? Vectors : 0;
            return new Operand(word, from + first, from + last);
        }

        return word switch
        {
            "vcc" => new Operand(word, Vcc, Vcc + 1),
            "vcc_lo" => new Operand(word, Vcc, Vcc),
            "vcc_hi" => new Operand(word, Vcc + 1, Vcc + 1),
            "exec" => new Operand(word, Exec, Exec),
            "exec_lo" => new Operand(word, Exec, Exec),
            "m0" => new Operand(word, M0, M0),
            _ => new Operand(word, -1, -1),
        };
    }

    [GeneratedRegex(@"^(?<kind>[vs])(?:\[(?<first>\d+):(?<last>\d+)\]|(?<first>\d+))$")]
    private static partial Regex RegisterText();

    [GeneratedRegex(@"^(?:-?\d+(?:\.\d+)?|0x[0-9a-f]+|null)$")]
    private static partial Regex ConstantText();

    // Not those inside brackets: an image's coordinates are one operand.
    [GeneratedRegex(@",\s*(?![^\[]*\])")]
    private static partial Regex Commas();

    [GeneratedRegex(@"^(?:global|flat|scratch|s_scratch)_|_load|_store|_atomic")]
    private static partial Regex Memory();

    [GeneratedRegex(@"^(?:s_buffer_load|buffer|tbuffer|image|scratch)_")]
    private static partial Regex Described();

    // The scalar instructions that leave the carry (SCC) alone, so they may stand between the two halves of a sum: "n" under "Sets SCC?" in the tables of AMD's "RDNA 2
    // Instruction Set Architecture", chapter 5, and in LLVM's SOPInstructions.td. Moves and selects are followed on their own above.
    [GeneratedRegex(@"^s_(?:mul|mulk|mul_hi|bfm|bitreplicate|bitset[01]|brev|cmov|cmovk|ff[01]|flbit|getreg|pack_[lh]{2}|sext)_")]
    private static partial Regex KeepsCarry();

    [GeneratedRegex(@"_[bi](?:32|64)$")]
    private static partial Regex Width();

    [GeneratedRegex(@"^(?:global_store|image_store|buffer_store|scratch_store|exp$|v_cmpx|v_illegal|v_nop|s_cmp|s_bitcmp|s_nop|s_clause|s_waitcnt|s_branch|s_cbranch|s_endpgm|s_code_end|s_inst_prefetch|s_setprio|s_sendmsg|s_version|s_denorm|s_round|s_barrier|s_setreg|s_sleep|s_ttrace|\.)")]
    private static partial Regex Silent();
}
