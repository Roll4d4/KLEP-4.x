using System;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

public static class WitnessBoundaryChecks
{
    private static readonly KLEPKeyDefinition Board = new(new KLEPKeyId("board"), "Job", defaultLifetime: KLEPKeyLifetime.OneCycle);
    private static readonly KLEPKeyDefinition Permit = new(new KLEPKeyId("permit"), "Permit", defaultLifetime: KLEPKeyLifetime.OneCycle);
    private static readonly KLEPKeyDefinition Report = new(new KLEPKeyId("report"), "Other worker's result");
    private static readonly KLEPKeyDefinition Result = new(new KLEPKeyId("result"), "Own result");
    private static readonly KLEPWitnessLearning Model = new("watch", "work", Board.Id, Report.Id, Result.Id);

    private sealed class Option : KLEPExecutableBase
    {
        public Option(string id, float score = 1, bool gated = false) : base(new KLEPExecutableDefinition(
            id, id, KLEPExecutableKind.Action, baseAttractiveness: score,
            executionLocks: gated ? new[] { new KLEPLock("order.open", "Order open", new KLEPKeyPresent(Permit.Id.Value)) }
                                  : Array.Empty<KLEPLock>())) { }
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
            KLEPExecutableTickStatus.Succeeded;
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static KLEPKeyPayload Data(params (string name, KLEPKeyValue value)[] fields) =>
        new(fields.ToDictionary(x => x.name, x => x.value));
    private static KLEPKeyPayload Job(string id, string method = "ferry") =>
        Data(("case", id), ("method", method), ("a", true));
    private static KLEPKeySnapshot Prompt(KLEPCharacter p, string id, string method = "ferry")
    {
        p.Neuron.AddKey(Board, Job(id, method));
        return p.Tick().Decision.KeySnapshot;
    }

    private static KLEPCharacter Worker(KLEPNeuronLease lease)
    {
        var p = lease.CreateCharacter(memory: new KLEPMemory(ringSize: 32));
        p.RegisterDelayedConsequence("watch", Report, 8);
        p.RegisterDelayedConsequence("work", Result, 8);
        return p;
    }

    private static Guid Issue(KLEPCharacter p, string action, string id, string method = "ferry")
    {
        p.Neuron.RegisterExecutable(new Option(action));
        p.Neuron.AddKey(Board, Job(id, method));
        Require(p.Tick().Decision.SelectedExecutableId == action, "Missing training action.");
        p.Neuron.RemoveExecutable(action);
        return p.Memory.PendingConsequences.Single(x => x.IssuedAt == p.Memory.Tick).Id;
    }

    private static void ReportTo(KLEPCharacter p, Guid ticket, string source = "other") =>
        Require(p.TryResolveConsequence(ticket, Data(("source", source), ("via", "courier"), ("intact", true))),
            "Missing watch ticket.");

    private static void Reports(KLEPCharacter p)
    {
        KLEPWitnessForecast Read(string method = "ferry") =>
            Model.Predict(p, Prompt(p, "next", method), "intact", KLEPWitnessMode.SharedContext);
        ReportTo(p, Issue(p, "watch", "one"));
        ReportTo(p, Issue(p, "watch", "one"));
        ReportTo(p, Issue(p, "watch", "self"), p.Neuron.StableId);
        var pending = Issue(p, "watch", "missing");
        Require(!Read().Prediction.HasValue, "A duplicate, self-report or pending ticket supplied support.");
        Require(p.TryCloseConsequence(pending) && !Read().Prediction.HasValue, "Missing result supplied support.");
        ReportTo(p, Issue(p, "watch", "two"));
        var forecast = Read();
        Require(forecast.Prediction == true && forecast.Evidence.Count == 2 &&
            forecast.Evidence.All(e => e.Source == "other" && e.Via == "courier" && !e.PersonalTick.HasValue) &&
            forecast.Evidence.Select(e => e.CaseId).Distinct().Count() == 2, "Lost report provenance.");
        Require(!Read("cart").Prediction.HasValue, "Reports crossed methods.");
        Require(p.Memory.Transparencies("work", Prompt(p, "next")).Episodes.Count == 0,
            "Watching earned personal work experience.");

        // Either valuation alone leaves work below stock. Together they can win only with a permit.
        p.SetActionValuation((keys, id) => id == "work" ? new KLEPActionValue(.10f, "Pay") : null);
        p.SetWitnessValuation(new KLEPWitnessValuation(Model, "intact", .35f, -.35f, KLEPWitnessMode.SharedContext));
        p.Neuron.RegisterExecutable(new Option("work", .10f, gated: true));
        p.Neuron.RegisterExecutable(new Option("stock", .50f));
        p.Neuron.AddKey(Board, Job("next"));
        Require(p.Tick().Decision.SelectedExecutableId == "stock" && p.WitnessForecasts.Count == 0,
            "Ineligible work received a forecast.");
        p.Neuron.AddKey(Permit);
        p.Neuron.AddKey(Board, Job("next"));
        Require(p.Tick().Decision.SelectedExecutableId == "work" && p.WitnessForecasts.Single().Prediction == true,
            "Witness and ordinary valuations did not combine.");
        Require(p.TryResolveConsequence(p.Memory.PendingConsequences.Single().Id, Data(("intact", false))), "Own receipt.");
        p.SetWitnessValuation();
        p.Neuron.AddKey(Permit);
        p.Neuron.AddKey(Board, Job("later"));
        Require(p.Tick().Decision.SelectedExecutableId == "stock" && p.WitnessForecasts.Count == 0,
            "Cleared witness valuation still active.");
    }

    private static void PairTiming(KLEPCharacter p)
    {
        void Work(string id) => Require(p.TryResolveConsequence(Issue(p, "work", id), Data(("intact", true))), "Work ticket.");
        KLEPWitnessForecast Read(string id, string method = "ferry") =>
            Model.Predict(p, Prompt(p, id, method), "intact", KLEPWitnessMode.Paired);
        ReportTo(p, Issue(p, "watch", "one"));
        Work("one");
        var delayed = Issue(p, "watch", "late");
        Work("late");
        ReportTo(p, Issue(p, "watch", "next"));
        Require(!Read("next").Prediction.HasValue, "Pending report completed a pair.");
        ReportTo(p, delayed);
        Require(!Read("next").Prediction.HasValue, "Late report retroactively completed a pair.");
        ReportTo(p, Issue(p, "watch", "two"));
        Work("two");
        var ready = Read("next");
        Require(ready.Prediction == true && ready.PairCount == 2, "Missing timely pairs.");
        ReportTo(p, Issue(p, "watch", "other-job", "cart"));
        Require(!Read("unseen").Prediction.HasValue && !Read("other-job").Prediction.HasValue,
            "Wrong case or method supplied a focal report.");
        Work("next");
        Require(!Read("next").Prediction.HasValue, "Social forecast displaced a known personal result.");
    }

    private static void Opposite(KLEPCharacter p)
    {
        void Watch(string id, bool result) => Require(p.TryResolveConsequence(Issue(p, "watch", id),
            Data(("source", "other"), ("intact", result))), "Watch ticket.");
        for (int i = 0; i < 4; i++)
        {
            string id = "train" + i;
            Watch(id, i < 2);
            Require(p.TryResolveConsequence(Issue(p, "work", id), Data(("intact", i >= 2))), "Work ticket.");
        }
        Watch("next", true);
        var forecast = Model.Predict(p, Prompt(p, "next"), "intact");
        Require(forecast.Prediction == false && forecast.Rule == KLEPWitnessRule.ReportedResult &&
            forecast.PairCount == 4, "Reported success should predict personal failure here.");
        Watch("next", false);
        Require(!Model.Predict(p, Prompt(p, "next"), "intact").Prediction.HasValue,
            "Conflicting reports about one event were selectively trusted.");
    }

    public static void Run()
    {
        var pool = new KLEPNeuronPool(1);
        using (var lease = pool.Rent("first")) Reports(Worker(lease));
        using (var lease = pool.Rent("second"))
        {
            var p = Worker(lease);
            Require(!Model.Predict(p, Prompt(p, "fresh"), "intact", KLEPWitnessMode.SharedContext).Prediction.HasValue,
                "Reused storage carried reports between owners.");
            PairTiming(p);
        }
        using (var lease = pool.Rent("third")) Opposite(Worker(lease));
        Require(pool.ReuseCount == 2 && pool.ActiveCount == 0, "Expected two returned, reused leases.");
    }
}
