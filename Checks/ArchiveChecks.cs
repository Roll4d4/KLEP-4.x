using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Emotion;

// Public consumer. A one-step device has two opposite responses to a visible input.
// Neither the archive nor the chooser receives the device's hidden mode.
internal static class ArchiveChecks
{
    private sealed class Option : KLEPExecutableBase
    {
        public Option(string id) : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
            baseAttractiveness: 1f)) { }
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext c) => KLEPExecutableTickStatus.Succeeded;
    }

    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Unexpected acceptance, expected " + typeof(T).Name);
    }

    private static KLEPCharacter Create(KLEPNeuronLease lease, string stream = "device.v1")
    {
        var actor = lease.CreateCharacter();
        actor.Neuron.RegisterExecutable(new Option("try"));
        actor.Neuron.RegisterExecutable(new Option("wait"));
        if (stream != null) actor.ConfigureReplyArchive(stream, 1, 8, "signal", "lamp");
        return actor;
    }

    private static KLEPKeyPayload Context(bool signal, bool lamp) => new KLEPKeyPayload(
        new Dictionary<string, KLEPKeyValue> { ["signal"] = signal, ["lamp"] = lamp });

    private static string Choose(KLEPCharacter actor, KLEPKeySnapshot[] path, KLEPKeyPayload context)
    {
        actor.SetActionValuation((_, id) =>
        {
            var q = actor.ReplyArchive.Quote(path, context);
            return id == "try" && !q.Abstained ? new KLEPActionValue(q.Position.X, "Observed device response") : null;
        });
        return actor.Tick().Decision.SelectedExecutableId;
    }

    public static void Run()
    {
        var sensor = new KLEPCharacter("sensor");
        var key = new KLEPKeyDefinition(new KLEPKeyId("input"), "Visible state");
        KLEPKeySnapshot[] Observe(bool high)
        {
            sensor.Neuron.AddKey(key, new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["high"] = high }));
            return new[] { sensor.Tick().Decision.KeySnapshot };
        }
        var low = Observe(false);
        var high = Observe(true);
        var pool = new KLEPNeuronPool(1);
        KLEPReplyArchive archive = null;
        void Receipt(bool input, bool original, KLEPKeyPayload context = null)
        {
            var quote = archive.Begin(input ? high : low, context);
            archive.Settle(quote, new KLEPEmotionVector(input == original ? .5f : -.5f, 0));
        }

        byte[] legacy, partial, dispute, saved;
        using (var lease = pool.Rent("A")) legacy = Create(lease, null).SaveLearning();
        using (var lease = pool.Rent("A"))
        {
            var actor = KLEPCharacter.LoadLearning(legacy, () => Create(lease));
            archive = actor.ReplyArchive;
            Check(archive.Quote(high).Abstained, "No observation yet");
            Check(!archive.TryStartFromMemory(), "Invented an earlier history");
            Reject<ArgumentException>(() => archive.Begin(Array.Empty<KLEPKeySnapshot>()));
            for (int i = 0; i < 5; i++) Receipt(i % 2 == 0, true);
            partial = actor.SaveLearning();
        }
        Reject<ObjectDisposedException>(() => archive.Quote(high));
        using (var lease = pool.Rent("A"))
        {
            var actor = KLEPCharacter.LoadLearning(partial, () => Create(lease));
            archive = actor.ReplyArchive;
            for (int i = 5; i < 8; i++) Receipt(i % 2 == 0, true);
            Check(archive.CurrentId == 1 && archive.Quote(high).Position.X == .5f, "First fit");
            Reject<InvalidOperationException>(() => archive.TryStartFromMemory());
            Check(Choose(actor, high, null) == "try", "First fit did not guide work");
            for (int i = 0; i < 4; i++) Receipt(i % 2 == 0, false);
            Check(archive.ReviewEvidence == 4 && archive.PreviousId == 0, "Premature revision");
            dispute = actor.SaveLearning();
        }
        using (var lease = pool.Rent("B"))
        {
            var fresh = Create(lease).ReplyArchive;
            Check(fresh.CurrentId == 0 && fresh.Quote(low).Abstained, "History leaked through pooled storage");
        }
        using (var lease = pool.Rent("A"))
        {
            var actor = KLEPCharacter.LoadLearning(dispute, () => Create(lease));
            archive = actor.ReplyArchive;
            Check(archive.ReviewEvidence == 4 && dispute.SequenceEqual(actor.SaveLearning()), "Review reload");
            Receipt(true, false);
            Check(archive.CurrentId == 2 && archive.PreviousId == 1, "Independent validation failed");
            for (int i = 0; i < 4; i++)
            {
                bool old = i % 2 == 0;
                Receipt(false, old, Context(old, old));
            }
            Check(archive.Quote(high, Context(true, true)).Source == KLEPReplySource.Current, "Ambiguous signals");
            Receipt(false, false, Context(false, true));
            Check(archive.Quote(high, Context(true, false)).Source == KLEPReplySource.Previous, "No recovery");
            saved = actor.SaveLearning();
            var pending = archive.Begin(high, Context(true, false));
            Reject<InvalidOperationException>(() => actor.SaveLearning());
            Reject<InvalidOperationException>(() => archive.Begin(high));
            Reject<InvalidOperationException>(() => archive.Settle(archive.Quote(high), KLEPEmotionVector.Zero));
            archive.Cancel(pending);
            Reject<InvalidOperationException>(() => archive.Settle(pending, KLEPEmotionVector.Zero));
            Check(saved.SequenceEqual(actor.SaveLearning()), "Unmeasured reply changed learning");
        }
        void Refuse(string id, string stream, byte[] data)
        {
            using var lease = pool.Rent(id);
            Reject<InvalidDataException>(() => KLEPCharacter.LoadLearning(data, () => Create(lease, stream)));
        }
        Refuse("B", "device.v1", saved);
        Refuse("A", "device.v2", saved);
        Refuse("A", null, saved);
        var damaged = (byte[])saved.Clone();
        damaged[damaged.Length / 2] ^= 1;
        Refuse("A", "device.v1", damaged);
        using (var lease = pool.Rent("A"))
        {
            var actor = KLEPCharacter.LoadLearning(saved, () => Create(lease));
            archive = actor.ReplyArchive;
            var old = archive.Quote(high, Context(true, false));
            Check(old.ModelId == 1 && old.Field == "signal" && old.PreviousWhen == true &&
                old.Source == KLEPReplySource.Previous && old.Position.X == .5f, "Lost archived forecast");
            Check(archive.CurrentId == 2 && archive.Quote(high).Position.X == -.5f &&
                archive.Quote(high, Context(false, true)).Source == KLEPReplySource.Current, "False revival");
            var incomplete = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["signal"] = true });
            Check(archive.Quote(high, incomplete).Source == KLEPReplySource.Current, "Incomplete context");
            Check(saved.SequenceEqual(actor.SaveLearning()), "Read-only quote mutated learning");
            Check(Choose(actor, high, Context(true, true)) == "try", "High input under earlier conditions");
            Check(Choose(actor, high, Context(false, true)) == "wait", "High input under current conditions");
            Check(Choose(actor, low, Context(true, false)) == "wait", "Low input under earlier conditions");
            Check(Choose(actor, low, null) == "try", "Low input without context");
            Receipt(true, false, Context(true, false));
            Check(archive.Quote(high, Context(true, false)).Source == KLEPReplySource.Current, "Ignored contradiction");
            for (int i = 0; i < 72; i++)
                Receipt(false, i % 2 == 0, Context(i % 2 == 0, i % 4 < 2));
            Check(archive.ComparisonCount == KLEPReplyArchive.ComparisonCapacity &&
                archive.Quote(high, Context(true, true)).ModelId == 1, "Bounded evidence failed to refresh");
            for (int i = 0; i < 5; i++) Receipt(i % 2 == 0, true);
            Check(archive.CurrentId == 3 && archive.PreviousId == 2 && archive.ComparisonCount == 0 &&
                archive.Quote(high, Context(true, true)).Field == null, "Old evidence applied to a new pair");
        }
        Check(pool.CreatedCount == 1 && pool.ActiveCount == 0, "Unbalanced lease");
    }
}
