using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Community
{
    /// <summary>Explicitly enabled native chooser for a Community's own public activities.
    /// The host owns the public account and performs its physical commitments.</summary>
    public sealed class KLEPCommunityActivityChooser
    {
        private const int AuditCapacity = 128, EnvironmentLimit = 128;
        private const byte ArchiveKind = 21;
        private const string DeniedKey = "community.activity.denied";
        private static readonly KLEPKeyDefinition Board = new(new KLEPKeyId(KLEPCommunitySituation.Cue), "public activity cues");
        private static readonly KLEPKeyDefinition Receipt = new(new KLEPKeyId(KLEPCommunitySituation.Receipt), "own public activity result");
        private readonly KLEPCommunityOption[] menu;
        private readonly string[] priority;
        private readonly Dictionary<string, string> ids, names;
        private readonly Func<string, KLEPCommunitySituation, long, bool> canExecute;
        private readonly Func<KLEPCommunityActivityRecord, KLEPCommunityActivityOutcome, long, bool> canObserve;
        private readonly List<KLEPCommunityActivityRecord> journal = new();
        private readonly HashSet<string> fields = new(StringComparer.Ordinal);
        private readonly HashSet<string> environments = new(StringComparer.Ordinal);
        private KLEPCharacter learner;
        private long lastDecision = -1, lastSettlement = -1;
        private bool installed, busy;
        public string Id { get; }

        public KLEPCommunityActivityChooser(string communityId, IEnumerable<KLEPCommunityOption> options,
            Func<string, KLEPCommunitySituation, long, bool> executionPolicy,
            Func<KLEPCommunityActivityRecord, KLEPCommunityActivityOutcome, long, bool> observationPolicy,
            IEnumerable<string> tiePriority = null)
        {
            if (!BookFormat.Valid(communityId)) throw new ArgumentException("Invalid activity owner.");
            Id = communityId;
            menu = (options ?? throw new ArgumentNullException(nameof(options))).Take(65).ToArray();
            if (menu.Length == 0 || menu.Length > 64 || menu.Any(o => o == null) ||
                menu.Select(o => o.Id).Distinct(StringComparer.Ordinal).Count() != menu.Length)
                throw new ArgumentException("Invalid community activity menu.");
            priority = tiePriority?.Take(65).ToArray() ?? menu.Select(o => o.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (priority.Length != menu.Length || !new HashSet<string>(priority, StringComparer.Ordinal).SetEquals(menu.Select(o => o.Id)))
                throw new ArgumentException("Invalid activity priority.");
            ids = priority.Select((option, index) => (option, native: FormattableString.Invariant($"community.activity.{index:D2}")))
                .ToDictionary(x => x.option, x => x.native, StringComparer.Ordinal);
            names = ids.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
            canExecute = executionPolicy ?? throw new ArgumentNullException(nameof(executionPolicy));
            canObserve = observationPolicy ?? throw new ArgumentNullException(nameof(observationPolicy));
            learner = Fresh();
        }

        private KLEPCharacter Fresh()
        {
            var preference = new KLEPPreference("public-material", 2,
                _ => new KLEPDesireAssessment(.5f, 1, "own public material"), outcome =>
                {
                    foreach (var field in outcome.Fields())
                        if (field.key == Receipt.Id && field.field.Name == "satisfaction" &&
                            field.field.Value.TryGetNumber(out double value)) return (float)value;
                    return null;
                });
            var actor = new KLEPCharacter(Id, memory: new KLEPMemory(ringSize: 128, target: 8) { PartialRecallEnabled = true },
                preferences: new[] { preference }, enableExploration: true);
            foreach (string id in ids.Values) actor.RegisterDelayedConsequence(id, Receipt, 2);
            return actor;
        }

        private void BetweenDecisions()
        {
            if (busy) throw new InvalidOperationException("Reentrant community activity operation.");
        }

        // Fixed public-layer vocabulary and bounded context sizes keep the native
        // environment table, learned fields and saved archives bounded over time.
        private KLEPKeySnapshot Snapshot(KLEPCommunitySituation situation)
        {
            if (situation == null) throw new ArgumentNullException(nameof(situation));
            if (situation.Contains(DeniedKey)) throw new ArgumentException("Reserved activity Key.");
            int size = situation.AvailableKeys.Sum(k => k.Length * 3 + 32) +
                situation.Board.Fields.Sum(f => f.Name.Length * 3 + (f.Value.TryGetText(out string text) ? text.Length * 3 : 16));
            if (size > 2048) throw new ArgumentException("Activity context exceeds its size bound.");
            long tick = checked(learner.Memory.Tick + 1);
            var owner = new object();
            var facts = new List<KLEPKeyFact>();
            void Add(KLEPKeyDefinition definition, KLEPKeyPayload payload) =>
                facts.Add(new KLEPKeyFact(owner, new KLEPKeyOccurrenceId("activity-view", facts.Count + 1),
                    definition, payload, KLEPKeyLifetime.OneCycle, tick - 1, "", tick));
            Add(Board, situation.Board);
            foreach (string key in situation.AvailableKeys) Add(new KLEPKeyDefinition(new KLEPKeyId(key), key), null);
            return new KLEPKeySnapshot(tick, 0, facts);
        }

        private sealed class ActivityAction : KLEPExecutableBase
        {
            private Func<KLEPCommunityCommitment> perform;
            internal ActivityAction(string id, KLEPCommunityOption option, bool permitted, float attraction,
                Func<KLEPCommunityCommitment> perform) : base(new KLEPExecutableDefinition(id, option.Id, KLEPExecutableKind.Action,
                    executionLocks: permitted ? option.Locks : option.Locks.Concat(new[] {
                        new KLEPLock("community.activity.permission", "explicit execution permission", new KLEPKeyPresent(DeniedKey))
                    }), baseAttractiveness: attraction))
            { this.perform = perform; }
            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
                perform().Executed ? KLEPExecutableTickStatus.Succeeded : KLEPExecutableTickStatus.Failed;
            internal void Release() => perform = null;
        }

        /// <summary>One native selection and at most one actual public commitment. The host callback
        /// must be atomic and idempotent by Community/event ID and return its actual debit.</summary>
        public KLEPCommunityActivityDecision ChooseAndExecute(string eventId, long tick, KLEPCommunitySituation situation,
            Func<string, string, KLEPCommunityCommitment> execute,
            Func<string, float> postedAttractiveness = null)
        {
            BetweenDecisions();
            if (!BookFormat.Valid(eventId) || tick < 0 || tick <= lastDecision || tick <= lastSettlement ||
                journal.Any(row => row.EventId == eventId) || Pending != null)
                throw new InvalidOperationException("An unsettled, duplicate or retrospective activity cannot execute.");
            if (execute == null) throw new ArgumentNullException(nameof(execute));
            var snapshot = Snapshot(situation);
            var incomingFields = situation.Board.Fields.Select(f => f.Name).ToArray();
            string environment = KLEPKeyEnvironmentSignature.FromSnapshot(snapshot).CanonicalId;
            if (fields.Union(incomingFields).Count() > 32 || (!environments.Contains(environment) && environments.Count >= EnvironmentLimit))
                throw new InvalidOperationException("Activity context vocabulary is full.");
            var actions = new List<ActivityAction>();
            var commitment = new KLEPCommunityCommitment(false);
            string invoked = null;
            Exception hostFailure = null;
            busy = true;
            try
            {
                foreach (var option in menu)
                {
                    bool allowed = canExecute(option.Id, situation, tick);
                    float attraction = postedAttractiveness?.Invoke(option.Id) ?? 0f;
                    if (float.IsNaN(attraction) || float.IsInfinity(attraction)) throw new ArgumentException("Invalid posted attraction.");
                    actions.Add(new ActivityAction(ids[option.Id], option, allowed, attraction, () =>
                    {
                        if (invoked != null) throw new InvalidOperationException("Multiple public commitments in one decision.");
                        invoked = option.Id;
                        try
                        {
                            if (canExecute(option.Id, situation, tick))
                                commitment = execute(eventId, option.Id) ?? throw new InvalidOperationException("Missing actual commitment result.");
                        }
                        catch (Exception failure)
                        {
                            // The native decision still finishes once, with a failed
                            // execution. Surface the host fault after recording the
                            // attempt. The host's atomic/idempotent callback contract
                            // governs reconciliation of an uncertain external effect.
                            hostFailure = failure;
                        }
                        return commitment;
                    }));
                }
                if (installed) foreach (string id in ids.Values) learner.Neuron.RemoveExecutable(id);
                learner.Neuron.AddKey(Board, situation.Board);
                foreach (string key in situation.AvailableKeys) learner.Neuron.AddKey(new KLEPKeyDefinition(new KLEPKeyId(key), key));
                foreach (var action in actions) learner.Neuron.RegisterExecutable(action);
                installed = true;
                fields.UnionWith(incomingFields); environments.Add(environment);
                lastDecision = tick;
                var trace = learner.Tick();
                string selected = trace.Decision.SelectedExecutableId == null ? null : names[trace.Decision.SelectedExecutableId];
                var record = new KLEPCommunityActivityRecord(eventId, tick, selected, commitment);
                if (journal.Count == AuditCapacity) journal.RemoveAt(0);
                journal.Add(record);
                if (trace.Decision.Fault != null || trace.WasObserverConsulted || selected != invoked ||
                    learner.Memory.PendingConsequences.Count != (commitment.Executed ? 1 : 0))
                    throw new InvalidOperationException("Activity execution fault; reconcile the host's event before advancing.");
                if (hostFailure != null)
                    throw new InvalidOperationException("Host activity callback failed; reconcile its event before advancing.", hostFailure);
                var recall = selected == null ? null : learner.Forecasts.Single(f => f.Action == ids[selected]).Recall;
                return new KLEPCommunityActivityDecision(record, trace.Decision.Candidates.Select(c =>
                    new KLEPCommunityCandidate(names[c.StableId], c.IsEligible, c.Score)).ToArray(),
                    selected == null ? null : new KLEPCommunityParticipationEstimate(selected, tick, recall, Receipt.Id));
            }
            finally
            {
                foreach (var action in actions) action.Release();
                busy = false;
            }
        }

        public IReadOnlyList<KLEPCommunityActivityRecord> Activities()
        {
            BetweenDecisions();
            return Array.AsReadOnly(journal.ToArray());
        }

        public KLEPCommunityActivityRecord Pending
        {
            get
            {
                BetweenDecisions();
                var last = journal.LastOrDefault();
                return last != null && last.Commitment.Executed && !last.SettledAt.HasValue ? last : null;
            }
        }

        /// <summary>Close an executed activity once, crediting only actually disclosed own results.
        /// Passing null, or a denied observation, closes without a receipt.</summary>
        public bool Settle(string eventId, long tick, KLEPCommunityActivityOutcome outcome)
        {
            BetweenDecisions();
            var pending = Pending;
            if (pending == null || pending.EventId != eventId || tick < pending.Tick) return false;
            busy = true;
            try
            {
                var observed = outcome != null && canObserve(pending, outcome, tick) && outcome.Payload().Count != 0 ? outcome : null;
                var ticket = learner.Memory.PendingConsequences.Single();
                bool closed = observed == null ? learner.TryCloseConsequence(ticket.Id) : learner.TryResolveConsequence(ticket.Id, observed.Payload());
                if (!closed) throw new InvalidOperationException("Missing native activity settlement.");
                journal[journal.Count - 1] = pending.Settle(tick, observed);
                lastSettlement = tick;
                return true;
            }
            finally { busy = false; }
        }

        /// <summary>Pure conditional recall for an eligible public activity before settlement.
        /// A reading need not authorize the host to execute the activity.</summary>
        public KLEPCommunityParticipationEstimate EstimateParticipation(string activity, KLEPCommunitySituation situation, long tick)
        {
            BetweenDecisions();
            if (tick < 0 || tick < lastDecision || tick <= lastSettlement)
                throw new InvalidOperationException("Participation estimates must precede observed activity outcomes.");
            var option = menu.SingleOrDefault(o => o.Id == activity) ?? throw new ArgumentException("Unknown activity.");
            var snapshot = Snapshot(situation);
            var recall = option.Locks.All(l => l.Evaluate(situation).IsSatisfied)
                ? learner.Memory.Recall(ids[activity], snapshot) : null;
            return new KLEPCommunityParticipationEstimate(activity, tick, recall, Receipt.Id);
        }

        public byte[] Save()
        {
            BetweenDecisions();
            return BookFormat.Save(ArchiveKind, w =>
            {
                w.Write(Id); w.Write(lastDecision); w.Write(lastSettlement);
                w.Write(priority.Length); foreach (string option in priority) w.Write(option);
                w.Write(fields.Count); foreach (string field in fields.OrderBy(x => x, StringComparer.Ordinal)) w.Write(field);
                w.Write(environments.Count); foreach (string environment in environments.OrderBy(x => x, StringComparer.Ordinal)) w.Write(environment);
                w.Write(journal.Count); foreach (var row in journal) row.Write(w);
                byte[] learning = learner.SaveLearning();
                w.Write(learning.Length); w.Write(learning);
            });
        }

        public static KLEPCommunityActivityChooser Load(byte[] data, string communityId, IEnumerable<KLEPCommunityOption> options,
            Func<string, KLEPCommunitySituation, long, bool> executionPolicy,
            Func<KLEPCommunityActivityRecord, KLEPCommunityActivityOutcome, long, bool> observationPolicy,
            IEnumerable<string> tiePriority = null) => BookFormat.Load(data, ArchiveKind, r =>
        {
            if (BookFormat.Name(r) != communityId) throw new InvalidDataException("Wrong activity owner.");
            var result = new KLEPCommunityActivityChooser(communityId, options, executionPolicy, observationPolicy, tiePriority);
            result.lastDecision = r.ReadInt64(); result.lastSettlement = r.ReadInt64();
            if (result.lastDecision < -1 || result.lastSettlement < -1) throw new InvalidDataException("Invalid activity clock.");
            var savedPriority = new string[CommunityHistory.Count(r, 64)];
            for (int i = 0; i < savedPriority.Length; i++) savedPriority[i] = BookFormat.Name(r);
            if (!savedPriority.SequenceEqual(result.priority)) throw new InvalidDataException("Changed activity vocabulary.");
            for (int n = CommunityHistory.Count(r, 32); n > 0; n--)
                if (!result.fields.Add(BookFormat.Name(r))) throw new InvalidDataException("Duplicate activity field.");
            for (int n = CommunityHistory.Count(r, EnvironmentLimit); n > 0; n--)
            {
                string environment = r.ReadString();
                if (environment.Length == 0 || environment.Length > 4096 || !result.environments.Add(environment))
                    throw new InvalidDataException("Invalid activity environment.");
            }
            long previous = -1, previousSettlement = -1;
            var events = new HashSet<string>(StringComparer.Ordinal);
            int count = CommunityHistory.Count(r, AuditCapacity);
            for (int i = 0; i < count; i++)
            {
                var row = KLEPCommunityActivityRecord.Read(r);
                if (!events.Add(row.EventId) || row.Tick <= previous || row.Tick <= previousSettlement ||
                    row.Tick > result.lastDecision || (row.Selected != null && !result.ids.ContainsKey(row.Selected)) ||
                    (row.Commitment.Executed && row.Selected == null) || (!row.Commitment.Executed && row.SettledAt.HasValue) ||
                    (row.Outcome != null && !row.SettledAt.HasValue) ||
                    (row.SettledAt.HasValue && (row.SettledAt < row.Tick || row.SettledAt > result.lastSettlement)) ||
                    (row.Commitment.Executed && !row.SettledAt.HasValue && i != count - 1))
                    throw new InvalidDataException("Invalid activity audit history.");
                previous = row.Tick;
                if (row.SettledAt.HasValue) previousSettlement = row.SettledAt.Value;
                result.journal.Add(row);
            }
            var learning = r.ReadBytes(CommunityHistory.Count(r, BookFormat.Limit));
            result.learner = KLEPCharacter.LoadLearning(learning, result.Fresh);
            var pending = result.Pending;
            if (previous != result.lastDecision || (previousSettlement >= 0 && previousSettlement != result.lastSettlement) ||
                result.learner.Memory.Tick < count || result.learner.Memory.PendingConsequences.Count != (pending == null ? 0 : 1) ||
                (pending != null && result.learner.Memory.PendingConsequences.Single().Action != result.ids[pending.Selected]))
                throw new InvalidDataException("Inconsistent activity checkpoint.");
            return result;
        });
    }
}
