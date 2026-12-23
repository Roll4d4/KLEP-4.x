using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Memory
{
    /// <summary>Observed outcomes in one learned context. A pass carries no outcome.</summary>
    public readonly struct KLEPTrialSummary
    {
        private readonly double estimate;
        public long LastTick { get; }
        public int Trials { get; }
        public int Successes { get; }
        public int Failures => Trials - Successes;
        public int Passes { get; }
        public int Skipped { get; }
        public bool LastSuccess { get; }
        public int RepeatPairs { get; }
        public int RepeatWins { get; }
        public double ExpectedSuccess => Trials == 0 ? .5 : estimate;
        public double RepeatProbability => (1d + RepeatWins) / (2d + RepeatPairs);

        private KLEPTrialSummary(long tick, int trials, int successes, int passes, int skipped,
            bool lastSuccess, int pairs, int wins, double expected)
        {
            LastTick = tick;
            Trials = trials;
            Successes = successes;
            Passes = passes;
            Skipped = skipped;
            LastSuccess = lastSuccess;
            RepeatPairs = pairs;
            RepeatWins = wins;
            estimate = expected;
        }

        internal KLEPTrialSummary Observe(long tick, bool? success)
        {
            if (!success.HasValue)
                return new KLEPTrialSummary(tick, Trials, Successes, Passes + 1, Skipped + 1,
                    false, RepeatPairs, RepeatWins, ExpectedSuccess);
            int won = success.Value ? 1 : 0;
            return new KLEPTrialSummary(tick, Trials + 1, Successes + won, Passes, 0,
                success.Value, RepeatPairs + (LastSuccess ? 1 : 0),
                RepeatWins + (LastSuccess ? won : 0), (ExpectedSuccess + won) / 2);
        }

        internal void Write(BinaryWriter w)
        {
            w.Write(LastTick);
            w.Write(Trials);
            w.Write(Successes);
            w.Write(Passes);
            w.Write(Skipped);
            w.Write(LastSuccess);
            w.Write(RepeatPairs);
            w.Write(RepeatWins);
            w.Write(ExpectedSuccess);
        }

        internal static KLEPTrialSummary Read(BinaryReader r)
        {
            var s = new KLEPTrialSummary(r.ReadInt64(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(),
                r.ReadInt32(), MemoryCodec.ReadFlag(r), r.ReadInt32(), r.ReadInt32(), r.ReadDouble());
            long count = (long)s.Trials + s.Passes;
            if (s.Trials < 0 || s.Passes < 0 || count < 1 || count > s.LastTick ||
                s.Successes < 0 || s.Successes > s.Trials || s.Skipped < 0 || s.Skipped > s.Passes ||
                s.RepeatWins < 0 || s.RepeatWins > s.RepeatPairs || s.RepeatPairs > s.Successes ||
                s.RepeatPairs - s.RepeatWins > s.Failures ||
                s.Successes - s.RepeatPairs > (long)s.Passes + (s.LastSuccess ? 1 : 0) ||
                (s.Successes > 0 && s.RepeatWins >= s.Successes) ||
                !(s.estimate >= 0 && s.estimate <= 1) ||
                (s.Trials == 0 && (s.Skipped != s.Passes || s.estimate != .5)) ||
                (s.Trials > 0 && ((s.Successes == 0 && s.estimate > .25) ||
                    (s.Failures == 0 && s.estimate < .75))) ||
                (s.LastSuccess && (s.Skipped != 0 || s.Successes <= s.RepeatPairs || s.estimate < .5)) ||
                (!s.LastSuccess && s.Skipped == 0 && (s.Failures == 0 || s.estimate > .5)))
                throw new InvalidDataException("Invalid trial summary.");
            return s;
        }
    }

    /// <summary>One person's earned cue grouping and bounded observations for one host scope.
    /// The host reports settled outcomes and decides whether to use or retire the grouping.</summary>
    public sealed class KLEPRetainedAssociation
    {
        public const int MaxContexts = 256;
        private const int MaxCues = 4; // Native search selects at most five fields including the trial flag.
        private const byte Format = 3;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly KLEPCharacter owner;
        private readonly List<(KLEPKeyPayload context, KLEPTrialSummary summary)> entries = new();
        public string OwnerId => owner.Neuron.StableId;
        public string Scope { get; }
        public string TrialField { get; }
        public IReadOnlyList<string> Cues { get; }
        public long EarnedAt { get; }
        public int Support { get; }
        public int Capacity { get; }
        public int Count => entries.Count;
        public long LastTick { get; private set; }
        public bool Active { get; private set; } = true;

        private KLEPRetainedAssociation(KLEPCharacter owner, string scope, string trialField,
            string[] cues, long earnedAt, int support, int capacity)
        {
            this.owner = owner;
            Scope = scope;
            TrialField = trialField;
            Cues = Array.AsReadOnly(cues);
            EarnedAt = earnedAt;
            Support = support;
            Capacity = capacity;
        }

        private static bool ValidText(string text)
        {
            if (text == null || text.Length > 256) return false;
            try { Utf8.GetByteCount(text); return true; }
            catch (EncoderFallbackException) { return false; }
        }

        internal static bool Name(string name) => BookFormat.Valid(name) && ValidText(name);

        private static bool ValidCue(string name) => Name(name) &&
            name != "source" && name != "event" && name != "location" && name != "via";

        /// <summary>Retain the current personal lag-one fit. Equivalent location alignments
        /// must agree on both fields and observations. No trials are imputed from predictions.</summary>
        public static bool TryCreate(KLEPCharacter owner, string scope, KLEPAssociationForecast forecast,
            string trialField, out KLEPRetainedAssociation result, int capacity = 32)
        {
            result = null;
            if (owner == null || owner.IsStepping || owner.Agent.IsEvaluatingDecision ||
                !Name(owner.Neuron.StableId) || !Name(scope) || !ValidCue(trialField) ||
                capacity < 1 || capacity > MaxContexts || forecast?.Status != KLEPAssociationStatus.Supported ||
                !ReferenceEquals(owner.AssociationForecast, forecast)) return false;
            owner.Neuron.EnsureActive();
            var fit = forecast.Rules.FirstOrDefault(r => r.Lag == 1);
            if (fit == null || !fit.Fields.Contains(trialField) || fit.Fields.Count > MaxCues + 1 ||
                !fit.Fields.All(ValidCue) || fit.Evidence.Count < 4 ||
                fit.Evidence.Count != forecast.ComparedConsequences) return false;
            foreach (var rule in forecast.Rules)
            {
                if (!fit.Fields.SequenceEqual(rule.Fields) || fit.Evidence.Count != rule.Evidence.Count) return false;
                for (int i = 0; i < fit.Evidence.Count; ++i)
                {
                    var a = fit.Evidence[i];
                    var b = rule.Evidence[i];
                    if (a.EarlierTick != b.EarlierTick || a.LaterTick != b.LaterTick ||
                        a.EarlierEvent != b.EarlierEvent || a.LaterEvent != b.LaterEvent) return false;
                }
            }
            var cues = fit.Fields.Where(f => f != trialField).ToArray();
            var candidate = new KLEPRetainedAssociation(owner, scope, trialField, cues,
                owner.Memory.Tick, fit.Evidence.Count, capacity);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            long previous = 0;
            int attempted = 0;
            foreach (var e in fit.Evidence)
            {
                if (e.Source != candidate.OwnerId || e.EarlierVia != null || e.LaterVia != null ||
                    !ids.Add(e.EarlierEvent) || !ids.Add(e.LaterEvent) ||
                    e.EarlierTick <= previous || e.EarlierObservedAt >= e.LaterTick ||
                    e.LaterObservedAt > candidate.EarnedAt || !candidate.ValidContext(e.EarlierFields) ||
                    !e.EarlierFields.TryGetBoolean(trialField, out bool trial)) return false;
                previous = e.LaterTick;
                if (trial) ++attempted;
            }
            if (attempted < 2 || fit.Evidence.Count - attempted < 2) return false;
            result = candidate;
            return true;
        }

        private bool ValidContext(KLEPKeyPayload fields)
        {
            if (fields == null || fields.TryGetValue("via", out _) ||
                (fields.TryGetValue(TrialField, out var marker) && marker.Kind != KLEPKeyValueKind.Boolean) ||
                (fields.TryGetValue("source", out var source) &&
                    (!source.TryGetText(out string id) || id != OwnerId))) return false;
            for (int i = 0; i < Cues.Count; i++)
                if (!fields.TryGetValue(Cues[i], out var value) ||
                    (value.TryGetText(out string text) && !ValidText(text))) return false;
            return true;
        }

        private int Find(KLEPKeyPayload fields)
        {
            for (int i = 0; i < entries.Count; ++i)
            {
                var context = entries[i].context;
                int j = 0;
                for (; j < context.Count; ++j)
                {
                    var field = context.Fields[j];
                    if (!fields.TryGetValue(field.Name, out var value) || !field.Value.Equals(value)) break;
                }
                if (j == context.Count) return i;
            }
            return -1;
        }

        /// <summary>Return neutral estimates for an unseen but recordable context.
        /// Reading never reserves a slot or changes a score.</summary>
        public bool TryRead(KLEPCharacter owner, KLEPKeyPayload fields, out KLEPTrialSummary summary)
        {
            summary = default;
            if (!Active || !ReferenceEquals(this.owner, owner) || !ValidContext(fields)) return false;
            owner.Neuron.EnsureActive();
            int i = Find(fields);
            if (i < 0) return Count < Capacity;
            summary = entries[i].summary;
            return true;
        }

        /// <summary>Supply the original opportunity tick once, in order. True and false
        /// are observed trial results. Null means the opportunity was passed.</summary>
        public bool TryObserve(KLEPCharacter owner, long tick, KLEPKeyPayload fields, bool? success)
        {
            if (!Active || !ReferenceEquals(this.owner, owner) || owner.IsStepping ||
                owner.Agent.IsEvaluatingDecision || tick <= LastTick ||
                tick > owner.Memory.Tick || !ValidContext(fields) ||
                !fields.TryGetBoolean(TrialField, out bool tried) || tried != success.HasValue) return false;
            owner.Neuron.EnsureActive();
            int i = Find(fields);
            if (i < 0)
            {
                if (Count >= Capacity) return false;
                var values = new Dictionary<string, KLEPKeyValue>(StringComparer.Ordinal);
                foreach (string cue in Cues)
                {
                    fields.TryGetValue(cue, out var value);
                    values.Add(cue, value);
                }
                entries.Add((new KLEPKeyPayload(values), default(KLEPTrialSummary).Observe(tick, success)));
            }
            else
            {
                var entry = entries[i];
                var s = entry.summary;
                if (success.HasValue ? s.Trials == int.MaxValue : s.Passes == int.MaxValue) return false;
                entries[i] = (entry.context, s.Observe(tick, success));
            }
            LastTick = tick;
            return true;
        }

        /// <summary>Retire this grouping. A new fit starts with independent summaries.</summary>
        public void Deactivate()
        {
            owner.Neuron.EnsureActive();
            if (owner.IsStepping || owner.Agent.IsEvaluatingDecision)
                throw new InvalidOperationException("Retire an association between decisions.");
            Active = false;
        }

        internal static byte[] Checkpoint(KLEPCharacter owner)
        {
            owner.Neuron.EnsureActive();
            using var hash = SHA256.Create();
            return hash.ComputeHash(owner.SaveLearning());
        }

        /// <summary>Save separately alongside the matching character learning checkpoint.</summary>
        public byte[] Save() => BookFormat.Save(Format, w =>
        {
            w.Write(OwnerId);
            w.Write(Scope);
            w.Write(Checkpoint(owner));
            w.Write(TrialField);
            w.Write(Cues.Count);
            foreach (string cue in Cues) w.Write(cue);
            w.Write(EarnedAt);
            w.Write(Support);
            w.Write(Capacity);
            w.Write(Active);
            w.Write(Count);
            foreach (var entry in entries)
            {
                MemoryCodec.WritePayload(w, entry.context);
                entry.summary.Write(w);
            }
        });

        public static KLEPRetainedAssociation Load(KLEPCharacter owner, string scope, byte[] data) =>
            BookFormat.Load(data, Format, r =>
            {
                if (owner == null || !Name(owner.Neuron.StableId) || !Name(scope) ||
                    r.ReadString() != owner.Neuron.StableId || r.ReadString() != scope ||
                    !r.ReadBytes(32).SequenceEqual(Checkpoint(owner)))
                    throw new InvalidDataException("Mismatched association owner, scope or checkpoint.");
                string trial = r.ReadString();
                int n = r.ReadInt32();
                if (!ValidCue(trial) || n < 0 || n > MaxCues) throw new InvalidDataException("Invalid cue count.");
                var cues = new string[n];
                for (int i = 0; i < n; ++i)
                {
                    string cue = r.ReadString();
                    if (!ValidCue(cue) || cue == trial || (i > 0 && string.CompareOrdinal(cues[i - 1], cue) >= 0))
                        throw new InvalidDataException("Invalid retained cue.");
                    cues[i] = cue;
                }
                long earnedAt = r.ReadInt64();
                int support = r.ReadInt32(), capacity = r.ReadInt32();
                bool active = MemoryCodec.ReadFlag(r);
                int count = r.ReadInt32();
                if (support < 4 || support > KLEPAssociationLearning.MaxHistory / 2 ||
                    earnedAt < 2L * support || earnedAt > owner.Memory.Tick ||
                    capacity < 1 || capacity > MaxContexts || count < 0 || count > capacity)
                    throw new InvalidDataException("Invalid association bounds.");
                var result = new KLEPRetainedAssociation(owner, scope, trial, cues, earnedAt, support, capacity)
                    { Active = active };
                var ticks = new HashSet<long>();
                for (int i = 0; i < count; ++i)
                {
                    // Check the width before the general payload reader allocates any fields.
                    if (r.ReadInt32() != n) throw new InvalidDataException("Invalid context width.");
                    r.BaseStream.Position -= sizeof(int);
                    var context = MemoryCodec.ReadPayload(r);
                    var s = KLEPTrialSummary.Read(r);
                    if (!result.ValidContext(context) || result.Find(context) >= 0 ||
                        s.LastTick > owner.Memory.Tick || !ticks.Add(s.LastTick))
                        throw new InvalidDataException("Invalid association context.");
                    result.entries.Add((context, s));
                    result.LastTick = Math.Max(result.LastTick, s.LastTick);
                }
                long total = 0;
                foreach (var entry in result.entries.OrderBy(e => e.summary.LastTick))
                {
                    total += (long)entry.summary.Trials + entry.summary.Passes;
                    if (total > entry.summary.LastTick) throw new InvalidDataException("Invalid observation count.");
                }
                return result;
            });
    }
}
