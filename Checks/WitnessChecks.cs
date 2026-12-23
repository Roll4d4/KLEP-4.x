using System;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

public static class WitnessChecks
{
    private static readonly KLEPKeyDefinition Board = new(new KLEPKeyId("station"), "Readings");
    private static readonly KLEPKeyDefinition Seen = new(new KLEPKeyId("sighting"), "Observed delivery");
    private static readonly KLEPKeyDefinition Own = new(new KLEPKeyId("delivery"), "Personal delivery");
    private static readonly KLEPWitnessLearning Model = new("watch", "ferry", Board.Id, Seen.Id, Own.Id);
    private const string Method = "ferry.v1";

    private static void Require(bool test, string message)
    {
        if (!test) throw new InvalidOperationException(message);
    }

    private static KLEPKeyPayload Data(params (string name, KLEPKeyValue value)[] fields) =>
        new(fields.ToDictionary(x => x.name, x => x.value));
    private static KLEPKeyPayload Readings(string id, bool a, bool b) =>
        Data(("case", id), ("method", Method), ("a", a), ("b", b));

    private sealed class Option : KLEPExecutableBase
    {
        private readonly Action execute;
        public Option(string id, float score, Action execute) : base(new KLEPExecutableDefinition(
            id, id, KLEPExecutableKind.Action, baseAttractiveness: score)) => this.execute = execute;
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
        {
            execute();
            return KLEPExecutableTickStatus.Succeeded;
        }
    }

    private sealed class Parcel
    {
        internal bool Arrived, Intact = true;
        internal int Coins = 1;
        internal void Deliver(bool cart, bool rough)
        {
            Require(!Arrived, "Double delivery.");
            if (cart) Coins--;
            else if (rough) Intact = false;
            Arrived = true;
        }
    }

    private static KLEPCharacter Fresh()
    {
        var p = new KLEPCharacter("learner", memory: new KLEPMemory(ringSize: 64));
        p.RegisterDelayedConsequence("watch", Seen, 2);
        p.RegisterDelayedConsequence("ferry", Own, 2);
        p.RegisterDelayedConsequence("cart", Own, 2);
        return p;
    }

    private static void Settle(KLEPCharacter p, string action, KLEPKeyPayload receipt)
    {
        var ticket = p.Memory.PendingConsequences.Single();
        Require(ticket.Action == action && p.TryResolveConsequence(ticket.Id, receipt) &&
            p.Memory.PendingConsequences.Count == 0, "Unsettled " + action);
    }

    private static void Watch(KLEPCharacter p, string id, bool a, bool b, bool rough, bool mask = false)
    {
        var traveler = new KLEPCharacter("visitor." + id);
        var cargo = new Parcel();
        traveler.Neuron.AddKey(Board, Readings(id, a, b));
        traveler.Neuron.RegisterExecutable(new Option("ferry", .3f, () => cargo.Deliver(false, rough)));
        p.Neuron.AddKey(Board, Readings(id, a, b));
        p.Neuron.RegisterExecutable(new Option("watch", .3f, () => traveler.Tick()));
        var d = p.Tick().Decision;
        Require(d.Fault == null && d.SelectedExecutableId == "watch" && cargo.Arrived, "No witnessed delivery.");
        var source = traveler.Neuron.StableId;
        Settle(p, "watch", mask ? Data(("source", source), ("arrived", cargo.Arrived)) :
            Data(("source", source), ("arrived", cargo.Arrived), ("intact", cargo.Intact)));
        p.Neuron.RemoveExecutable("watch");
    }

    private static Parcel Work(KLEPCharacter p, KLEPKeyPayload context, bool rough, bool offerCart)
    {
        var cargo = new Parcel();
        p.Neuron.AddKey(Board, context);
        p.Neuron.RegisterExecutable(new Option("ferry", .3f, () => cargo.Deliver(false, rough)));
        if (offerCart) p.Neuron.RegisterExecutable(new Option("cart", .2f, () => cargo.Deliver(true, false)));
        var d = p.Tick().Decision;
        Require(d.Fault == null && d.Candidates.Count == (offerCart ? 2 : 1) &&
            d.Candidates.All(c => c.IsEligible) && cargo.Arrived &&
            d.SelectedExecutableId == (cargo.Coins == 1 ? "ferry" : "cart"), "Unrealized choice.");
        var contributions = d.Candidates.Single(c => c.StableId == "ferry").ScoreEvaluation.Components
            .Where(c => c.SourceId == "klep.witness").ToArray();
        var forecast = p.WitnessForecasts.SingleOrDefault()?.Prediction;
        Require(forecast.HasValue ? contributions.Length == 1 &&
            contributions[0].Value == (forecast.Value ? .35f : -.35f) : contributions.Length == 0,
            "Wrong score contribution or weight on an abstention.");
        Settle(p, d.SelectedExecutableId, Data(("arrived", cargo.Arrived), ("intact", cargo.Intact)));
        p.Neuron.RemoveExecutable("ferry");
        if (offerCart) p.Neuron.RemoveExecutable("cart");
        return cargo;
    }

    // The fixture supplies eight practice pairs. Both histories see the same travelers
    // and outcomes. Which reading predicts a shared hazard differs in personal practice.
    private static byte[] Train(bool useA, bool tied = false, bool mask = false)
    {
        var p = Fresh();
        for (int i = 0; i < 8; i++)
        {
            bool a = (i & 1) != 0, b = tied ? a : (i & 2) != 0;
            bool hazardousReading = ((i & 4) != 0) == (useA ? a : b);
            bool Rough(bool first, bool second) => (useA ? first : second) == hazardousReading;
            string id = "practice" + i;
            Watch(p, id, a, b, Rough(a, b));
            Work(p, Readings(id, false, false), Rough(false, false), false);
        }
        Watch(p, "probe", true, true, true, mask);
        return p.SaveLearning();
    }

    // Each free choice starts at its own reload. In the paired probes the board
    // stays fixed even when the hidden hazard reverses. In watch-only mode one
    // visible reading perfectly predicts the hazard across all travelers.
    private static Parcel Probe(byte[] snapshot, bool rough, string field, bool? expected,
        string cue = null, bool shared = false, bool ambiguous = false)
    {
        var p = KLEPCharacter.LoadLearning(snapshot, Fresh);
        Require(snapshot.SequenceEqual(p.SaveLearning()), "Changed history on reload.");
        if (field != null) p.SetWitnessValuation(new KLEPWitnessValuation(Model, field, .35f, -.35f,
            shared ? KLEPWitnessMode.SharedContext : KLEPWitnessMode.Paired));
        var cargo = Work(p, shared ? Readings("new", rough, false) : Readings("probe", false, true), rough, true);
        Require(cargo.Coins == (expected == false ? 0 : 1) && cargo.Intact == (cargo.Coins == 0 || !rough),
            "Choice or physical result disagreed with expected route for " + field);
        if (field == null) Require(p.WitnessForecasts.Count == 0, "Disabled valuation left a forecast.");
        else
        {
            var f = p.WitnessForecasts.Single();
            Require(f.Action == "ferry" && f.Field == field && f.Prediction == expected, "Wrong effect forecast.");
            if (ambiguous) Require(f.Status == KLEPTransparencyStatus.Disagreement, "Tied cues must abstain.");
            if (cue != null) Require(f.Rule == KLEPWitnessRule.ResultAndMatch &&
                f.Inputs.SequenceEqual(new[] { cue }), "Lost learned cue " + cue);
            if (field == "arrived") Require(f.Rule == KLEPWitnessRule.Constant, "Arrival was constant.");
            if (expected.HasValue && !shared)
            {
                Require(f.PairCount == 8 && f.Evidence.Any(e => e.Source == "visitor.probe" &&
                    e.Method == Method && e.CaseId == "probe" && !e.PersonalTick.HasValue) &&
                    f.Evidence.Any(e => e.CaseId != "probe" && e.PersonalTick > e.WatchTick),
                    "Missing prior pair or stranger provenance.");
            }
            if (shared) Require(f.Evidence.Count > 0 && f.Evidence.All(e => !e.PersonalTick.HasValue),
                "Watch-only prediction needed personal labels.");
        }
        return cargo;
    }

    private static void Coverage(byte[] history)
    {
        // Shared readings fit these demonstrations. There are no personal trials.
        var observer = KLEPCharacter.LoadLearning(history, Fresh);
        observer.SetWitnessValuation(new KLEPWitnessValuation(Model, "intact", .35f, -.35f));
        var parcel = Work(observer, Readings("seen1", true, false), true, true);
        var forecast = observer.WitnessForecasts.Single();
        Require(forecast.Status == KLEPTransparencyStatus.InsufficientEvidence &&
            forecast.PairCount == 0 && !parcel.Intact, "Silent fallback to shared circumstances.");

        // An unmeasured type cannot be read as the opposite measurement.
        var fresh = KLEPCharacter.LoadLearning(history, Fresh);
        fresh.SetWitnessValuation(new KLEPWitnessValuation(Model, "intact", .35f, -.35f,
            KLEPWitnessMode.SharedContext));
        var unseen = Data(("case", "unseen"), ("method", Method), ("a", "unmeasured"), ("b", false));
        var loss = Work(fresh, unseen, true, true);
        Require(!loss.Intact && fresh.WitnessForecasts.Single().Status == KLEPTransparencyStatus.Uncovered,
            "Unknown reading became a prediction.");
    }

    public static void Run()
    {
        var a = Train(true);
        var b = Train(false);
        var safe = Probe(a, false, "intact", true, "a");
        var fragile = Probe(b, true, "intact", false, "b");
        var arrival = Probe(b, true, "arrived", true);
        var offA = Probe(a, false, null, null);
        var offB = Probe(b, true, null, null);
        Require(safe.Coins == offA.Coins && fragile.Coins != offB.Coins && !offB.Intact &&
            fragile.Intact && !arrival.Intact && arrival.Arrived, "Expected a hold, change and effect contrast.");
        Probe(Train(false, mask: true), true, "intact", null);
        Probe(Train(true, tied: true), true, "intact", null, ambiguous: true);
        var reversed = Probe(b, false, "intact", false, "b");
        var reversedOff = Probe(b, false, null, null);
        Require(reversedOff.Intact && reversed.Coins < reversedOff.Coins, "Hidden reversal should waste a fare.");

        var observer = Fresh();
        for (int i = 0; i < 4; i++) Watch(observer, "seen" + i, (i & 1) != 0, (i & 2) != 0, (i & 1) != 0);
        var seen = observer.SaveLearning();
        Coverage(seen);
        foreach (bool rough in new[] { false, true })
        {
            var ordinary = Probe(seen, rough, null, null, shared: true);
            var advised = Probe(seen, rough, "intact", !rough, shared: true);
            Require(advised.Intact && ordinary.Intact == !rough && (ordinary.Coins != advised.Coins) == rough,
                "Shared readings should protect just the hazardous crossing.");
        }
        Console.WriteLine("Witness fixtures passed. Paired 8 pairs/history, 1 change, 1 hold, 1 effect switch, " +
            "2 abstentions, 1 wasted fare after reversal. Watch-only 1 damage avoided, 1 hold.");
    }
}
