using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // A delayed field is a hypothesis about which memory is relevant.
    // Only the retained observations can supply its training examples.
    public sealed class KLEPTemporalProposal
    {
        private const int Limit = 4;
        private const string Module = "temporal";
        private const string Reading = "temporal.reading";
        private const string Input = "input";
        private const string Result = "result";
        private static string Past(int lag) => "temporal.past." + lag;
        private static string Next(int lag) => "temporal.next." + lag;

        public int Lag { get; }
        public string Summary { get; }
        public int Tried { get; }
        public KLEPAssembledProgram Program { get; }
        public int EvidenceCount { get; }

        public static void Register(KLEPKeyManager manager)
        {
            if (manager == null) throw new ArgumentNullException(nameof(manager));
            KLEPProperty Bit(string field) => new KLEPProperty(Module, field, Module, KLEPKeyValueKind.Boolean);
            var fields = new List<KLEPProperty> { Bit(Reading) };
            for (int lag = 1; lag <= Limit; lag++)
            {
                fields.Add(Bit(Past(lag)));
                fields.Add(Bit(Next(lag)));
            }
            manager.RegisterModule(Module, fields.ToArray());
        }

        public static void Observe(KLEPKeyManager manager, bool bit)
        {
            if (manager == null) throw new ArgumentNullException(nameof(manager));
            if (!manager.TryGetProperty(Reading, out _))
                throw new InvalidOperationException("Register the temporal module before recording readings.");
            var before = new Dictionary<string, KLEPKeyValue>();
            var after = new Dictionary<string, KLEPKeyValue> { [Reading] = bit };
            var history = manager.Experiences;
            int lag = 0;
            for (int i = history.Count - 1; i >= 0 && lag < Limit; i--)
            {
                var row = history[i];
                if (row.Source != Module || !row.After.TryGetBoolean(Reading, out bool older)) continue;
                before[Past(++lag)] = older;
                // Discovery fits each output on rows containing that output.
                // These aliases align the same reading with available lags.
                // The first readings have no invented or padded history.
                after[Next(lag)] = bit;
            }
            manager.Record(Module, Module, null, new KLEPKeyPayload(before), new KLEPKeyPayload(after), true);
        }

        public KLEPTemporalProposal(KLEPKeyManager manager, int maxLag = Limit)
        {
            if (manager == null) throw new ArgumentNullException(nameof(manager));
            if (maxLag < 1 || maxLag > Limit) throw new ArgumentOutOfRangeException(nameof(maxLag));
            var model = new KLEPDiscovery(manager);
            var immediate = model.Reading(Next(1));
            if (immediate == null || SingleFieldFits(immediate, Past(1)).Any())
            {
                Summary = "No conflicting outcomes for the same preceding reading.";
                return;
            }

            for (int lag = 2; lag <= maxLag; lag++)
            {
                var law = model.Reading(Next(lag));
                if (law == null) break;
                var fits = SingleFieldFits(law, Past(lag)).ToArray();
                if (fits.Length != 1) continue;
                var examples = law.Examples.GroupBy(e => Read(e.Before, Past(lag))).ToArray();
                if (examples.Length != 2 || examples.Any(g => g.Count() < 2)) continue;

                // Equivalent rows count toward induction, but a Boolean register
                // needs only one measured example for each distinct input.
                var targets = examples.ToDictionary(g => g.Key, g => Read(g.First().After, Reading));
                if (targets[false] == targets[true]) continue; // This lag carries no information.
                var starts = examples.Select(g => Field(Input, g.Key)).ToArray();
                var search = new KLEPChunkSearch(starts,
                    s => s.Merge(Field(Result, targets[Read(s, Input)])), RegisterWorld.Ports,
                    s => new RegisterWorld(s), new[] { Input }, instructionBudget: 256, probeBudget: 32);
                Tried = search.Tried;
                EvidenceCount = law.Examples.Count;
                if (search.Program == null)
                {
                    Summary = search.Reason;
                    return;
                }
                Program = search.Program;
                Lag = lag;
                Summary = $"Next = {fits[0].Describe(_ => "lag " + lag)} from {EvidenceCount} observed pairs.";
                return;
            }
            Summary = $"No unambiguous delayed rule through lag {maxLag} with repeated support.";
        }

        // The rule must work with just this slot available. Discard hypotheses
        // depending on a second field even if they happened to fit the tape.
        private static IEnumerable<KLEPHypothesis> SingleFieldFits(KLEPDiscoveryLaw law, string name)
        {
            var zero = Field(name, false);
            var one = Field(name, true);
            return law.Fits.Where(h => h.Support == law.Examples.Count &&
                h.Predict(zero).TryGetBoolean(out _) && h.Predict(one).TryGetBoolean(out _));
        }

        public bool Predict(IReadOnlyList<bool> bits)
        {
            if (Program == null) throw new InvalidOperationException("No predictor was assembled.");
            if (bits == null) throw new ArgumentNullException(nameof(bits));
            if (bits.Count < Lag) throw new ArgumentException("Insufficient history for this lag.", nameof(bits));
            var run = Program.Execute(new RegisterWorld(Field(Input, bits[bits.Count - Lag])));
            if (!run.Passed) throw new InvalidOperationException(run.Failure);
            return Read(run.Final, Result);
        }

        private static KLEPKeyPayload Field(string id, bool bit) =>
            new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { [id] = bit });

        private static bool Read(KLEPKeyPayload state, string id) =>
            state.TryGetBoolean(id, out bool bit) ? bit : throw new InvalidOperationException("Missing " + id);

        // The predictor gets a read-only bit and a blank Boolean register.
        // No target values, example table or world callback survive assembly.
        private sealed class RegisterWorld : IKLEPFragmentWorld
        {
            internal static readonly KLEPFragmentPort[] Ports =
                { new KLEPFragmentPort("copy", false), new KLEPFragmentPort("invert", false) };
            private KLEPKeyPayload state;
            internal RegisterWorld(KLEPKeyPayload start) => state = start;
            public KLEPKeyPayload Observe() => state;

            public bool Invoke(string port, int argument)
            {
                if (argument != 0) return false;
                if (port == "copy") state = state.Merge(Field(Result, Read(state, Input)));
                else if (port == "invert" && state.TryGetBoolean(Result, out bool bit))
                    state = state.Merge(Field(Result, !bit));
                else return false;
                return true;
            }
        }
    }
}
