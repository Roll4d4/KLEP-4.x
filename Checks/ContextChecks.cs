using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Memory;

// A host supplies the readings, posted pay and the result of the selected action.
// Native recall finds which reading distinguished each worker's own outcomes.
internal static class ContextChecks
{
    private static readonly KLEPKeyDefinition Board = new(new KLEPKeyId("board"),
        "Station readings", defaultLifetime: KLEPKeyLifetime.OneCycle);
    private static readonly KLEPKeyDefinition Result = new(new KLEPKeyId("deadline"), "Team result");

    private sealed class Option : KLEPExecutableBase
    {
        public Option(string id) : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action)) { }
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
            KLEPExecutableTickStatus.Succeeded;
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static float? Completion(KLEPOutcome outcome)
    {
        foreach (var f in outcome.Fields())
            if (f.key == Result.Id && f.field.Name == "complete" && f.field.Value.TryGetBoolean(out bool done))
                return done ? 1f : 0f;
        return null;
    }

    private static KLEPCharacter Worker(KLEPNeuronLease lease)
    {
        var preference = new KLEPPreference("finish", 1,
            _ => new KLEPDesireAssessment(.5f, 1, "Complete the shared order"), Completion);
        var person = lease.CreateCharacter(preferences: new[] { preference }, enableExploration: true);
        foreach (var id in new[] { "work", "attend" })
        {
            person.Neuron.RegisterExecutable(new Option(id));
            person.RegisterDelayedConsequence(id, Result, 6);
        }
        return person;
    }

    private static string Choose(KLEPCharacter person, bool? meter, bool lamp, float wage)
    {
        // Each report is new. Only the visible readings can generalize to the next one.
        var fields = new Dictionary<string, KLEPKeyValue> { ["report"] = person.Memory.Tick, ["lamp"] = lamp };
        if (meter.HasValue) fields.Add("meter", meter.Value);
        person.Neuron.AddKey(Board, new KLEPKeyPayload(fields));
        person.SetActionValuation((_, id) => new KLEPActionValue(id == "work" ? wage : 0f, "Posted pay"));
        return person.Tick().Decision.SelectedExecutableId;
    }

    private static void Settle(KLEPCharacter person, bool complete)
    {
        var pending = person.Memory.PendingConsequences.Single();
        var result = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["complete"] = complete });
        Require(person.TryResolveConsequence(pending.Id, result), "Missing delayed result.");
    }

    private static byte[] Train(KLEPNeuronPool pool, string id, bool reversed)
    {
        using var lease = pool.Rent(id);
        var person = Worker(lease);
        Require(!person.Memory.PartialRecallEnabled && person.Memory.RecentCount == 0, "Expected fresh memory.");
        person.Memory.PartialRecallEnabled = true;
        for (int i = 0; i < 8; i++)
        {
            bool operating = i % 4 < 2;
            string chosen = Choose(person, operating ^ reversed, i % 2 == 1, i < 4 ? 1f : .03f);
            Require(chosen == (i < 4 ? "work" : "attend"), "Unexpected practice opportunity.");
            // In this fixture the extra skill completes the order only at a working station.
            if (i < 7) Settle(person, chosen == "attend" && operating);
        }
        return person.SaveLearning(); // The eighth result is still pending.
    }

    // Introduce a separate device-response stream on a previously trained worker.
    // The delayed work outcome is still unresolved when both histories are saved.
    private static void Together(KLEPNeuronPool pool, byte[] learned)
    {
        KLEPCharacter Factory(KLEPNeuronLease lease)
        {
            var worker = Worker(lease);
            worker.ConfigureReplyArchive("station.v1", 1, 4, "lamp");
            return worker;
        }
        var sensor = new KLEPCharacter("public-sensor");
        var path = new[] { sensor.Tick().Decision.KeySnapshot };
        var lit = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["lamp"] = true });
        byte[] combined;
        using (var lease = pool.Rent("A"))
        {
            var worker = KLEPCharacter.LoadLearning(learned, () => Factory(lease));
            var archive = worker.ReplyArchive;
            void Observe(bool on, float response)
            {
                var lamp = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["lamp"] = on });
                var ticket = archive.Begin(path, lamp);
                archive.Settle(ticket, new KLEPEmotionVector(response, 0));
            }
            for (int i = 0; i < 4; i++) Observe(true, .25f);
            for (int i = 0; i < 5; i++) Observe(false, -.25f);
            for (int i = 0; i < 2; i++) { Observe(true, .25f); Observe(false, -.25f); }
            combined = worker.SaveLearning();
        }
        using (var lease = pool.Rent("B"))
        {
            var worker = Factory(lease);
            Require(worker.ReplyArchive.Quote(path, lit).Abstained && worker.Memory.RecentCount == 0,
                "Cross-owner transfer in shared storage.");
        }
        using (var lease = pool.Rent("A"))
        {
            var worker = KLEPCharacter.LoadLearning(combined, () => Factory(lease));
            var older = worker.ReplyArchive.Quote(path, lit);
            Require(older.Source == KLEPReplySource.Previous && older.Position.X == .25f &&
                worker.ReplyArchive.Quote(path).Position.X == -.25f, "Lost contextual device forecast.");
            Settle(worker, false);
            Require(Choose(worker, true, false, .18f) == "attend", "Lost personal work history.");
            Require(worker.ReplyArchive.Quote(path, lit).ModelId == older.ModelId,
                "Unrelated lesson changed the archived model.");
        }
    }

    public static void Run()
    {
        var pool = new KLEPNeuronPool(1);
        byte[] a = Train(pool, "A", false), b = Train(pool, "B", true);

        void Probe(string id, byte[] saved, bool? meter, bool lamp, float wage, int sign, string expected)
        {
            using var lease = pool.Rent(id);
            var person = KLEPCharacter.LoadLearning(saved, () => Worker(lease));
            Require(person.Memory.PartialRecallEnabled, "Lost recall setting on load.");
            Settle(person, false); // Both final training orders encountered a blocked station.
            string actual = Choose(person, meter, lamp, wage);
            var forecast = person.Forecasts.Single(f => f.Action == "attend");
            Require(actual == expected && Math.Sign(forecast.Total) == sign, "Incorrect contextual decision.");
            Require(sign == 0 ? forecast.Recall.Source == KLEPRecallSource.Ambiguous :
                forecast.Recall.Source == KLEPRecallSource.Predictive &&
                forecast.Recall.Predictors.Single() == "Local/board/meter", "Incorrect evidence source.");
        }

        Probe("A", a, true, false, .18f, 1, "attend");
        Probe("B", b, true, false, .18f, -1, "work");
        Probe("A", a, true, true, .18f, 1, "attend");
        Probe("A", a, null, false, .18f, 0, "work");
        Probe("A", a, true, false, 1f, 1, "work"); // The same forecast can lose to higher pay.
        Together(pool, a);
        Require(pool.CreatedCount == 1 && pool.ReuseCount > 0 && pool.ActiveCount == 0, "Lease reuse failed.");
    }
}
