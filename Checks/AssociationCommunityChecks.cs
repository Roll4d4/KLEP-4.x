using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

public static class AssociationCommunityChecks
{
    static readonly KLEPKeyDefinition Earlier = Key("observed.work"), Later = Key("observed.result"),
        Permit = Key("permit"), Board = Key("board");
    static KLEPKeyDefinition Key(string name) => new(new KLEPKeyId(name), name);
    static KLEPKeyPayload Data(params (string name, KLEPKeyValue value)[] fields) =>
        new(fields.ToDictionary(f => f.name, f => f.value));
    static readonly KLEPAssociationLearning Model = new("watch.work", Earlier.Id,
        "watch.result", Later.Id, "pay", new[] { "buy", "serial" }, maxLag: 2);

    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    sealed class Work : KLEPExecutableBase
    {
        public Work(string id, float value, bool locked = false) : base(new KLEPExecutableDefinition(
            id, id, KLEPExecutableKind.Action, executionLocks: new[] { new KLEPLock(id + ".lock",
                "permit", new KLEPKeyPresent(locked ? "absent" : Permit.Id.Value)) }, baseAttractiveness: value)) {}
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
            KLEPExecutableTickStatus.Succeeded;
    }

    static KLEPCharacter Configure(KLEPCharacter p)
    {
        p.RegisterDelayedConsequence("watch.work", Earlier, 2);
        p.RegisterDelayedConsequence("watch.result", Later, 2);
        return p;
    }

    static KLEPCharacter Fresh(string id) => Configure(new KLEPCharacter(id, memory: new KLEPMemory(ringSize: 128)));

    static void Observe(KLEPCharacter p, string action, KLEPKeyPayload data)
    {
        p.Neuron.AddKey(Permit);
        p.Neuron.RegisterExecutable(new Work(action, 1));
        Require(p.Tick().Decision.SelectedExecutableId == action, "Missing watch work");
        Require(p.TryResolveConsequence(p.Memory.PendingConsequences.Single().Id, data), "Missing receipt");
        p.Neuron.RemoveExecutable(action);
    }

    static void History(KLEPCharacter p, bool confounded, bool activeB)
    {
        for (int i = 0; i < 16; i++)
        {
            bool a = (i & 1) != 0, b = confounded ? a : (i & 2) != 0;
            foreach (string place in (i & 4) == 0 ? new[] { "A", "B" } : new[] { "B", "A" })
                Observe(p, "watch.work", Data(("source", "worker"), ("via", "messenger"),
                    ("event", i + place), ("location", place), ("buy", place == "A" ? a : b),
                    ("serial", i + place)));
            Observe(p, "watch.result", Data(("source", "worker"), ("event", "result" + i),
                ("pay", (activeB ? b : a) ? 10 : 0)));
        }
    }

    static KLEPDecisionTrace Choose(KLEPCharacter p, string place, bool on, bool locked = false)
    {
        p.Neuron.AddKey(Permit);
        p.Neuron.AddKey(Board, Data(("location", place)));
        if (on) p.SetAssociationValuation(Model, (keys, action) =>
            action == "buy" || action == "skip" ? new KLEPAssociationCandidate(place,
                Data(("buy", action == "buy"), ("serial", "new"))) : null, .05f);
        p.Neuron.RegisterExecutable(new Work("buy", .1f, locked));
        p.Neuron.RegisterExecutable(new Work("skip", .3f));
        var d = p.Tick().Decision;
        p.Neuron.RemoveExecutable("buy");
        p.Neuron.RemoveExecutable("skip");
        return d;
    }

    static void Association()
    {
        foreach (bool activeB in new[] { false, true })
        foreach (bool confounded in new[] { false, true })
        {
            var p = Fresh("observer");
            History(p, confounded, activeB);
            var save = p.SaveLearning();
            foreach (string place in new[] { "A", "B" })
            {
                var q = KLEPCharacter.LoadLearning(save, () => Fresh("observer"));
                Require(save.SequenceEqual(q.SaveLearning()), "Learning did not round trip");
                var d = Choose(q, place, true);
                var f = q.AssociationForecast;
                bool expected = !confounded && (activeB ? place == "B" : place == "A");
                Require((f.Status == KLEPAssociationStatus.Supported) == expected &&
                    d.SelectedExecutableId == (expected ? "buy" : "skip"), "Wrong supported/ambiguous choice");
                if (expected)
                    Require(f.Rules.Count == 1 && f.Rules[0].Location == place &&
                        f.Rules[0].Fields.SequenceEqual(new[] { "buy" }) &&
                        f.Rules[0].Evidence.All(e => e.EarlierObservedAt < e.LaterTick &&
                            e.Source == "worker" && e.EarlierVia == "messenger") &&
                        f.Rules[0].Support.Values.All(n => n >= 2), "Missing association provenance");
                Require(d.Candidates.All(c => c.ScoreEvaluation.Components.Any(x => x.SourceId == "klep.association")
                    == expected), "Partial-menu score");
            }
            var disabled = KLEPCharacter.LoadLearning(save, () => Fresh("observer"));
            Require(Choose(disabled, "A", false).SelectedExecutableId == "skip" &&
                disabled.AssociationForecast == null, "Default behavior");
        }
        var conflict = Fresh("observer");
        History(conflict, false, false);
        Observe(conflict, "watch.work", Data(("source", "worker"), ("event", "0A"),
            ("location", "A"), ("buy", true), ("serial", "0A")));
        Choose(conflict, "A", true);
        Require(conflict.AssociationForecast.Status == KLEPAssociationStatus.ConflictingReport, "Conflicting duplicate");
    }

    static void Send(KLEPCharacter issuer)
    {
        issuer.Neuron.AddKey(Permit);
        issuer.Neuron.RegisterExecutable(new Work("send", 1));
        Require(issuer.Tick().Decision.SelectedExecutableId == "send", "Missing issue choice");
        issuer.Neuron.RemoveExecutable("send");
    }

    static KLEPCommunityMessage Issue(KLEPCharacter issuer, KLEPCharacter member, string scope)
    {
        member.OpenCommunityGuidance(scope, issuer, 1);
        Send(issuer);
        return issuer.IssueCommunityGuidance(member, scope,
            new KLEPCommunityAdjustment("buy", "buy.lock", .3f),
            new KLEPCommunityAdjustment("skip", "skip.lock", -.1f));
    }

    static void Guidance()
    {
        var pool = new KLEPNeuronPool(3);
        using var senderLease = pool.Rent("community");
        var issuer = senderLease.CreateCharacter();
        issuer.SetCommunityGuidanceIssuer("send");
        using var lease = pool.Rent("member");
        var member = Configure(lease.CreateCharacter(memory: new KLEPMemory(ringSize: 128)));
        var msg = Issue(issuer, member, "order1");
        Require(member.ReceiveCommunityGuidance(msg) == KLEPCommunityDeliveryStatus.Received, "Delivery");
        Require(member.ReceiveCommunityGuidance(msg) == KLEPCommunityDeliveryStatus.AlreadyReceived, "Replay");
        var d = Choose(member, "A", false);
        Require(d.SelectedExecutableId == "buy" && member.CommunityGuidance.Applied.Count == 2 &&
            d.Candidates.Single(c => c.StableId == "skip").ScoreEvaluation.Components
                .Any(x => x.SourceId == "klep.community" && x.Value < 0), "Signed guidance");
        Require(Choose(member, "A", false).SelectedExecutableId == "skip" && member.CommunityGuidance == null,
            "Influence leaked past opportunity");
        msg = Issue(issuer, member, "order2");
        Require(member.ReceiveCommunityGuidance(msg) == KLEPCommunityDeliveryStatus.Received, "Delivery again");
        d = Choose(member, "A", false, locked: true);
        Require(d.SelectedExecutableId == "skip" && d.Candidates.Single(c => c.StableId == "buy").IsEligible == false &&
            member.CommunityGuidance.Applied.Count == 1, "Guidance changed eligibility");
        msg = Issue(issuer, member, "order3");
        member.OpenCommunityGuidance("other", issuer, 1);
        Require(member.ReceiveCommunityGuidance(msg) == KLEPCommunityDeliveryStatus.WrongScope, "Stale scope");
        msg = Issue(issuer, member, "order4");
        Choose(member, "A", false);
        Require(member.ReceiveCommunityGuidance(msg) == KLEPCommunityDeliveryStatus.Expired, "Expired receipt");
        msg = Issue(issuer, member, "order5");
        var save = member.SaveLearning();
        lease.Dispose();
        using var freshLease = pool.Rent("member");
        var restored = KLEPCharacter.LoadLearning(save, () => Configure(freshLease.CreateCharacter(memory: new KLEPMemory(ringSize: 128))));
        Require(restored.ReceiveCommunityGuidance(msg) == KLEPCommunityDeliveryStatus.WrongRecipient &&
            Choose(restored, "A", false).SelectedExecutableId == "skip", "Stale lease message");
        using var strangerLease = pool.Rent("stranger");
        var stranger = strangerLease.CreateCharacter();
        Require(stranger.ReceiveCommunityGuidance(msg) == KLEPCommunityDeliveryStatus.WrongRecipient, "Cross owner");
        msg = Issue(issuer, restored, "order6");
        Require(restored.ReceiveCommunityGuidance(msg) == KLEPCommunityDeliveryStatus.Received, "New lease");
        senderLease.Dispose();
        Require(Choose(restored, "A", false).SelectedExecutableId == "skip" &&
            restored.CommunityGuidance.Status == "expired or inactive issuer", "Revoked sender leaked");
    }

    public static void Run()
    {
        Association();
        Guidance();
        Console.WriteLine("Association and community boundary checks passed.");
    }
}
