using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Memory
{
    public sealed class KLEPPendingConsequence
    {
        internal readonly MemoryEpisode Delivery;
        internal KLEPPendingConsequence(Guid id, MemoryEpisode delivery, KLEPKeyDefinition result, long expiresAt)
        {
            Id = id;
            Delivery = delivery;
            Result = result;
            ExpiresAt = expiresAt;
        }

        public Guid Id { get; }
        public string Action => Delivery.Action;
        public KLEPKeySnapshot Inputs => Delivery.Inputs;
        public KLEPKeyDefinition Result { get; }
        public long IssuedAt => Delivery.Tick;
        public long ExpiresAt { get; }
    }

    public sealed partial class KLEPMemory
    {
        private readonly Dictionary<string, (KLEPKeyDefinition result, int wait)> delayed =
            new Dictionary<string, (KLEPKeyDefinition, int)>(StringComparer.Ordinal);
        private readonly List<KLEPPendingConsequence> pending = new List<KLEPPendingConsequence>();
        public IReadOnlyList<KLEPPendingConsequence> PendingConsequences => pending.AsReadOnly();

        internal void RegisterDelay(string action, KLEPKeyDefinition result, int waitTicks)
        {
            if (string.IsNullOrWhiteSpace(action)) throw new ArgumentException("Missing action ID.", nameof(action));
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (waitTicks < 1) throw new ArgumentOutOfRangeException(nameof(waitTicks));
            delayed.Add(action, (result, waitTicks));
        }

        // The Agent still learns delivery success on its normal clock.
        // Hold the episode outside recall until a receipt or expiry settles it.
        private bool Defer(MemoryEpisode episode)
        {
            if (episode.State != KLEPExecutableState.Succeeded ||
                !delayed.TryGetValue(episode.Action, out var rule)) return false;
            pending.Add(new KLEPPendingConsequence(Guid.NewGuid(), episode, rule.result,
                checked(episode.Tick + rule.wait)));
            return true;
        }

        internal KLEPPendingConsequence FindPending(Guid id) => pending.Find(p => p.Id == id);

        private void ExpireConsequences()
        {
            for (int i = pending.Count - 1; i >= 0; --i)
                if (pending[i].ExpiresAt <= Tick) Settle(pending[i], null, null, prune: false);
        }

        internal void Settle(KLEPPendingConsequence receipt, KLEPExecutableOutput observation,
            KLEPEmotionSnapshot reaction, bool prune = true)
        {
            var original = receipt.Delivery;
            var outputs = observation == null ? original.Outputs :
                Array.AsReadOnly(original.Outputs.Append(observation).ToArray());
            bool intense = original.Intense || (reaction != null &&
                reaction.PositionBefore.DistanceTo(reaction.Position) >= swingThreshold);
            var episode = new MemoryEpisode(original.Tick, Tick, original.Action, original.State,
                original.Inputs, outputs, reaction ?? original.Emotion, intense);
            pending.Remove(receipt);
            Record(episode);
            if (prune) Prune();
        }
    }
}

namespace Roll4d4.Klep
{
    public sealed partial class KLEPCharacter
    {
        public void RegisterDelayedConsequence(string action, KLEPKeyDefinition result, int waitTicks)
        {
            if (stepping) throw new InvalidOperationException("Register consequences between decisions.");
            Memory.RegisterDelay(action, result, waitTicks);
        }

        // Resolve between decisions. Appraise just the new observation. This
        // moves Emotion once without executing the action or emitting a Key.
        public bool TryResolveConsequence(Guid id, KLEPKeyPayload payload)
        {
            if (stepping) throw new InvalidOperationException("Resolve consequences between decisions.");
            var pending = Memory.FindPending(id);
            if (pending == null) return false;
            if (payload == null || payload.Fields.Count == 0)
                throw new ArgumentException("Close an unanswered decision without a response.", nameof(payload));
            stepping = true;
            try
            {
                var observed = KLEPExecutableOutput.Add(pending.Result, payload).BindSource(pending.Action);
                var outcome = new KLEPOutcome(pending.Action, KLEPExecutableState.Succeeded,
                    pending.Inputs, Array.AsReadOnly(new[] { observed }));
                var appraisal = Appraise(outcome, Memory.Tick, ReceiptPhase(pending.IssuedAt));
                var reaction = Advance(body, appraisal.Influence);
                Memory.Settle(pending, observed, reaction);
                LastOutcomeAppraisal = appraisal;
                return true;
            }
            finally { stepping = false; }
        }

        public bool TryCloseConsequence(Guid id)
        {
            if (stepping) throw new InvalidOperationException("Close consequences between decisions.");
            var pending = Memory.FindPending(id);
            if (pending == null) return false;
            Memory.Settle(pending, null, null);
            return true;
        }
    }
}
