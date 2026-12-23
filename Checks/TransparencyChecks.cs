using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

public static class TransparencyChecks
{
    private static readonly KLEPKeyDefinition Board = new(new KLEPKeyId("board"), "Job");
    private static readonly KLEPKeyDefinition Result = new(new KLEPKeyId("receipt"), "Result");

    private static void Require(bool test, string message)
    {
        if (!test) throw new InvalidOperationException(message);
    }

    private sealed class Option : KLEPExecutableBase
    {
        public bool Works = true;
        public KLEPKeyPayload Receipt;
        public Option(string id, float score, bool emitsReceipt = false) : base(new KLEPExecutableDefinition(
            id, id, KLEPExecutableKind.Action, baseAttractiveness: score,
            declaredOutputs: emitsReceipt ? new[] { Result } : Array.Empty<KLEPKeyDefinition>())) { }

        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
        {
            if (!Works) return KLEPExecutableTickStatus.Failed;
            if (Receipt != null) context.Add(Result, Receipt);
            return KLEPExecutableTickStatus.Succeeded;
        }
    }

    private static KLEPKeyPayload Data(params (string name, KLEPKeyValue value)[] fields) =>
        new(fields.ToDictionary(x => x.name, x => x.value));

    private static KLEPKeySnapshot Prompt(KLEPKeyPayload fields)
    {
        var reader = new KLEPCharacter("reader");
        reader.Neuron.AddKey(Board, fields);
        return reader.Tick().Decision.KeySnapshot;
    }

    private static void Cart(bool reverse)
    {
        KLEPCharacter Factory() => new("cart", memory: new KLEPMemory(ringSize: 32));
        var p = Factory();
        var trial = new Option("carry", 1, emitsReceipt: true);
        p.Neuron.RegisterExecutable(trial);
        for (int i = 0; i < 12; i++)
        {
            bool a = (i & 1) != 0, b = (i & 2) != 0;
            p.Neuron.AddKey(Board, Data(("a", a), ("b", b), ("order", i + 10)));
            trial.Works = reverse ? b : a;
            trial.Receipt = Data(("order", i + 10));
            Require(p.Tick().Decision.SelectedExecutableId == "carry", "Missing cart practice.");
        }
        var saved = p.SaveLearning();
        var worker = KLEPCharacter.LoadLearning(saved, Factory);
        var next = Data(("a", true), ("b", false), ("order", 95));
        var view = worker.Memory.Transparencies("carry", Prompt(next));
        var success = view.PredictExecution();
        var identity = view.PredictField(Result.Id, "order");
        Require(view.Episodes.Count == 12 && success.Observations == 12 &&
            success.Value.TryGetBoolean(out var works) && works == !reverse &&
            success.Rules.Single().Inputs.Single().Field == (reverse ? "b" : "a"), "Sensor prediction.");
        Require(identity.Value.TryGetInteger(out var number) && number == 95 && identity.Observations == 6 &&
            identity.Rules.Single().CopiesValue && identity.Rules.Single().Support.Count == 6, "Receipt identity.");
        Require(!view.PredictField(Result.Id, "order", KLEPKeyScope.Global).Known, "Scope leak.");
        var wrongType = Prompt(Data(("a", true), ("b", false), ("order", "95")));
        Require(!worker.Memory.Transparencies("carry", wrongType).PredictField(Result.Id, "order").Known,
            "Changed serial type was silently copied.");
        Require(saved.SequenceEqual(worker.SaveLearning()), "Read changed learning.");
        worker.Neuron.RegisterExecutable(new Option("carry", .1f, emitsReceipt: true) { Works = !reverse, Receipt = Data(("order", 95)) });
        worker.Neuron.RegisterExecutable(new Option("stock", .2f));
        worker.SetActionValuation((keys, id) =>
        {
            if (id != "carry") return null;
            var forecast = worker.Memory.Transparencies(id, keys).PredictExecution();
            return forecast.Value.TryGetBoolean(out bool ok)
                ? new KLEPActionValue(ok ? .3f : -.3f, "Conditional delivery value") : null;
        });
        worker.Neuron.AddKey(Board, next);
        var decision = worker.Tick().Decision;
        Require(decision.Fault == null && decision.SelectedExecutableId == (reverse ? "stock" : "carry"),
            "An ordinary choice did not respond to the learned sensor.");
        Require(view.Episodes.Count == 12, "View changed after new decision.");
    }

    private static void Replies()
    {
        var worker = new KLEPCharacter("producer");
        worker.RegisterDelayedConsequence("prepare", Result, 4);
        worker.Neuron.RegisterExecutable(new Option("prepare", 1));
        var normal = Data(("partner", "X"), ("sample", false));
        var sample = Data(("partner", "X"), ("sample", true));
        var board = Prompt(normal);
        KLEPTransparencyPrediction Read(int limit = 64) =>
            worker.Memory.Transparencies("prepare", board, limit).PredictField(Result.Id, "accepted");
        void Observe(KLEPKeyPayload input, bool? accepted)
        {
            worker.Neuron.AddKey(Board, input);
            worker.Tick();
            var ticket = worker.Memory.PendingConsequences.Single();
            Require(accepted.HasValue ? worker.TryResolveConsequence(ticket.Id, Data(("accepted", accepted.Value)))
                : worker.TryCloseConsequence(ticket.Id), "Receipt binding.");
        }
        Observe(normal, null);
        Require(Read().Observations == 0, "Missing reply counted as refusal.");
        for (int i = 0; i < 8; i++)
        {
            bool x = i % 2 == 0;
            Observe(Data(("partner", x ? "X" : "Y"), ("sample", i % 4 < 2)), x);
        }
        var initial = Read();
        Require(initial.Observations == 8 && initial.Value.TryGetBoolean(out bool yes) && yes &&
            initial.Rules.Single().Inputs.Single().Field == "partner", "Partner response prediction.");
        Observe(sample, false);
        Require(Read().Status == KLEPTransparencyStatus.NoConsistentRule, "Contradiction must stop the forecast.");
        Observe(sample, false);
        Require(!Read().Known && Read(2).Value.TryGetBoolean(out bool now) && !now &&
            Read().Observations == 10, "Window must not erase earlier evidence.");
        worker.Neuron.AddKey(Board, normal);
        worker.Tick();
        Require(Read().Observations == 10, "Pending action entered evidence.");
    }

    private static void Contrasts()
    {
        foreach (bool confounded in new[] { true, false })
        {
            var p = new KLEPCharacter("contrasts");
            var op = new Option("test", 1);
            p.Neuron.RegisterExecutable(op);
            for (int i = 0; i < 8; i++)
            {
                bool a = i % 2 == 0, b = confounded ? a : i % 4 < 2;
                p.Neuron.AddKey(Board, Data(("a", a), ("b", b)));
                op.Works = confounded ? a : a != b;
                p.Tick();
            }
            var prompt = Prompt(Data(("a", true), ("b", false)));
            var prediction = p.Memory.Transparencies("test", prompt).PredictExecution();
            if (confounded)
            {
                Require(prediction.Status == KLEPTransparencyStatus.Disagreement && !prediction.Known &&
                    prediction.Rules.Count == 2, "Conflicting explanations must abstain.");
                var missing = Prompt(Data(("a", true)));
                Require(p.Memory.Transparencies("test", missing).PredictExecution().Status ==
                    KLEPTransparencyStatus.Uncovered, "Missing competing predictor was discarded.");
            }
            else Require(prediction.Value.TryGetBoolean(out bool ok) && ok &&
                prediction.Rules.Single().Inputs.Count == 2, "Two-field prediction.");
        }
    }

    public static void Run()
    {
        Cart(false);
        Cart(true);
        Replies();
        Contrasts();
    }
}
