using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Community
{
    // Rebuild independent native decisions from the bounded admitted observations.
    // Predicting consumes no new evidence and cannot accidentally train the observer.
    internal sealed class CommunityInference
    {
        private static readonly KLEPKeyDefinition Board = new(new KLEPKeyId(KLEPCommunitySituation.Cue), "public cues");
        private static readonly KLEPKeyDefinition Receipt = new(new KLEPKeyId(KLEPCommunitySituation.Receipt), "observed settlement");
        private readonly KLEPCommunityOption[] options;
        private readonly Dictionary<string, string> ids;
        private readonly Dictionary<string, string> optionNames;
        private readonly KLEPExecutableDefinition[] neutral, forced;

        internal CommunityInference(IEnumerable<KLEPCommunityOption> options, IEnumerable<string> priority = null)
        {
            this.options = (options ?? throw new ArgumentNullException(nameof(options))).Take(65).ToArray();
            if (this.options.Length == 0 || this.options.Length > 64 || this.options.Any(o => o == null) ||
                this.options.Select(o => o.Id).Distinct(StringComparer.Ordinal).Count() != this.options.Length)
                throw new ArgumentException("Invalid observation menu.");
            var order = priority?.Take(65).ToArray() ?? this.options.Select(o => o.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            if (order.Length != this.options.Length || !new HashSet<string>(order, StringComparer.Ordinal).SetEquals(this.options.Select(o => o.Id)))
                throw new ArgumentException("Priority must list all group options exactly once.");
            ids = order.Select((id, index) => (id, index)).ToDictionary(p => p.id,
                p => FormattableString.Invariant($"observation.{p.index:D2}"), StringComparer.Ordinal);
            optionNames = ids.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
            // Only definition data are shared. Every registration still has its own
            // native executable lifetime and every replay starts with a fresh learner.
            neutral = this.options.Select(o => Definition(ids[o.Id], o, 0)).ToArray();
            forced = this.options.Select(o => Definition(ids[o.Id], o, 10)).ToArray();
        }

        internal string[] Priority => ids.OrderBy(p => p.Value, StringComparer.Ordinal).Select(p => p.Key).ToArray();
        internal bool Learnable(KLEPCommunityObservation fact) => fact.Stage == KLEPCommunityStage.Settled &&
            fact.Satisfaction.HasValue && options.Any(o => o.Id == fact.Option && o.Locks.All(l => l.Evaluate(fact.Situation).IsSatisfied));

        private static float? Appraise(KLEPOutcome outcome)
        {
            foreach (var field in outcome.Fields())
                if (field.key == Receipt.Id && field.field.Name == "satisfaction" && field.field.Value.TryGetNumber(out double value))
                    return (float)value;
            return null;
        }

        private sealed class ObservationAction : KLEPExecutableBase
        {
            internal ObservationAction(KLEPExecutableDefinition definition) : base(definition) { }
            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) => KLEPExecutableTickStatus.Succeeded;
        }

        private static KLEPExecutableDefinition Definition(string id, KLEPCommunityOption option, float attraction) =>
            new KLEPExecutableDefinition(id, option.Id, KLEPExecutableKind.Action,
                executionLocks: option.Locks, baseAttractiveness: attraction);

        // A single bounded entry on its owning history. Input observations and cues
        // are immutable. Admission, policy, role and clock checks remain outside the
        // memo; the caller supplies only currently allowed records on every read.
        internal sealed class ForecastMemo
        {
            private KLEPCommunityObservation[] facts;
            private KLEPCommunitySituation situation;
            private KLEPCommunityMemberForecast result;

            internal void Clear()
            {
                facts = null;
                situation = null;
                result = null;
            }

            private static bool SameSituation(KLEPCommunitySituation left, KLEPCommunitySituation right)
            {
                if (ReferenceEquals(left, right)) return true;
                if (left.Board.Count != right.Board.Count || left.AvailableKeys.Count != right.AvailableKeys.Count)
                    return false;
                for (int i = 0; i < left.Board.Count; i++)
                {
                    var a = left.Board.Fields[i]; var b = right.Board.Fields[i];
                    if (a.Name != b.Name || !a.Value.Equals(b.Value)) return false;
                    if (a.Value.Kind == KLEPKeyValueKind.Number)
                    {
                        a.Value.TryGetNumber(out double x); b.Value.TryGetNumber(out double y);
                        if (BitConverter.DoubleToInt64Bits(x) != BitConverter.DoubleToInt64Bits(y)) return false;
                    }
                }
                for (int i = 0; i < left.AvailableKeys.Count; i++)
                    if (left.AvailableKeys[i] != right.AvailableKeys[i]) return false;
                return true;
            }

            internal KLEPCommunityMemberForecast Find(KLEPCommunityObservation[] allowed, KLEPCommunitySituation current, long tick)
            {
                if (result == null || facts.Length != allowed.Length || !SameSituation(situation, current)) return null;
                for (int i = 0; i < facts.Length; i++)
                    if (!ReferenceEquals(facts[i], allowed[i])) return null;
                // Native replay uses only the number/order of observed decisions, not
                // the host's clock. Give each returned forecast its requested tick.
                var candidates = result.Candidates.Select(c => new KLEPCommunityCandidate(c.Option, c.Eligible, c.Score)).ToArray();
                return new KLEPCommunityMemberForecast(result.Selected, result.EvidenceCount, tick, candidates);
            }

            internal void Remember(KLEPCommunityObservation[] allowed, KLEPCommunitySituation current, KLEPCommunityMemberForecast estimate)
            {
                facts = allowed;
                situation = current;
                result = estimate;
            }
        }

        internal KLEPCommunityMemberForecast Forecast(IEnumerable<KLEPCommunityObservation> facts, KLEPCommunitySituation current, long tick,
            ForecastMemo memo = null)
        {
            var allowed = facts.ToArray();
            var cached = memo?.Find(allowed, current, tick);
            if (cached != null) return cached;
            memo?.Clear();
            var records = allowed.Where(Learnable).ToArray();
            var preference = new KLEPPreference("public-material", 2,
                _ => new KLEPDesireAssessment(.5f, 1, "observed return"), Appraise);
            var learner = new KLEPCharacter("community.observer", memory: new KLEPMemory(ringSize: 128) { PartialRecallEnabled = true },
                preferences: new[] { preference }, enableExploration: true);
            foreach (var id in ids.Values) learner.RegisterDelayedConsequence(id, Receipt, 2);
            bool installed = false;
            KLEPCommunityMemberForecast Observe(KLEPCommunitySituation situation, KLEPCommunityObservation fact)
            {
                var brain = learner.Neuron;
                if (installed) foreach (var id in ids.Values) brain.RemoveExecutable(id);
                brain.AddKey(Board, situation.Board);
                foreach (var key in situation.AvailableKeys) brain.AddKey(new KLEPKeyDefinition(new KLEPKeyId(key), key));
                for (int i = 0; i < options.Length; i++)
                    brain.RegisterExecutable(new ObservationAction(fact?.Option == options[i].Id ? forced[i] : neutral[i]));
                installed = true;
                var trace = learner.Tick();
                if (trace.Decision.Fault != null || trace.WasObserverConsulted || trace.Decision.Candidates.Count != options.Length)
                    throw new InvalidOperationException("Invalid native observation decision.");
                string Name(string id) => id == null ? null : optionNames[id];
                string selected = Name(trace.Decision.SelectedExecutableId);
                if (fact != null && selected != fact.Option) throw new InvalidOperationException("Invalid observed category.");
                if (selected != null)
                {
                    var pending = learner.Memory.PendingConsequences.Single();
                    bool closed = fact == null ? learner.TryCloseConsequence(pending.Id) : learner.TryResolveConsequence(pending.Id,
                        new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> {
                            ["satisfaction"] = fact.Satisfaction.Value, ["category"] = fact.Option, ["result"] = fact.Completed ?? "" }));
                    if (!closed) throw new InvalidOperationException("Invalid native observation settlement.");
                }
                // Replayed decisions need no public result object or candidate copy.
                if (fact != null) return null;
                return new KLEPCommunityMemberForecast(selected, records.Length, tick, trace.Decision.Candidates
                    .Select(c => new KLEPCommunityCandidate(Name(c.StableId), c.IsEligible, c.Score)).ToArray());
            }
            foreach (var fact in records) Observe(fact.Situation, fact);
            var estimate = Observe(current, null);
            memo?.Remember(allowed, current, estimate);
            return estimate;
        }
    }
}
