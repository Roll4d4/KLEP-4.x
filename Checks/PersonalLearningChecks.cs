using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Ethics;
using Roll4d4.Klep.Memory;

public static class PersonalLearningChecks
{
    private static KLEPKeyDefinition Key(string id, bool lasting = false) => new(new KLEPKeyId(id), id,
        defaultLifetime: lasting ? KLEPKeyLifetime.Persistent : KLEPKeyLifetime.OneCycle);
    private static readonly KLEPKeyDefinition Front = Key("front", true), Door = Key("door"), Scene = Key("practice"),
        Result = Key("result"), Outside = Key("outside"), Contact = Key("contact"), Sample = Key("sample"),
        Flower = Key("flowers"), Fern = Key("ferns"), Open = Key("open");
    private static KLEPKeyPayload Data(params (string name, KLEPKeyValue value)[] fields) =>
        new(fields.ToDictionary(f => f.name, f => f.value));

    private static void Require(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException("Personal learning " + reason);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private sealed class Move : KLEPExecutableBase
    {
        internal Move(string id, float score = 2, KLEPLockExpression gate = null)
            : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action, baseAttractiveness: score,
                executionLocks: gate == null ? null : new[] {new KLEPLock("access", "Access", gate)})) {}
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext c) =>
            KLEPExecutableTickStatus.Succeeded;
    }

    private static KLEPDecisionTrace Step(KLEPCharacter person, params Move[] menu)
    {
        foreach (var move in menu) person.Neuron.RegisterExecutable(move);
        var decision = person.Tick().Decision;
        foreach (var move in menu) person.Neuron.RemoveExecutable(move.StableId);
        Require(decision.Fault == null, "decision fault");
        return decision;
    }

    private static KLEPCharacter Create(string owner, float? goal = 1)
    {
        KLEPWeightedEthicsRule<KLEPOutcome> Reaction(string field, int sign) =>
            new(field + sign, 1, o => o.Fields().Any(f => f.field.Name == field &&
                f.field.Value.TryGetInteger(out var v) && v == sign), new(.18f * sign, 0), "feeling");
        var ethics = new KLEPWeightedEthicsEvaluator<KLEPOutcome>("reaction", "1", "valence", "arousal",
            KLEPEmotionVector.Zero, new[] {Reaction("event", 1), Reaction("event", -1),
                Reaction(KLEPSensoryLearning.ResponseField, 1), Reaction(KLEPSensoryLearning.ResponseField, -1)});
        var preferences = goal.HasValue ? new[] { new KLEPPreference("comfort", 1, _ => new(.5f, 1, "comfort"),
            preferredEmotion: new KLEPEmotionVector(goal.Value, 0)) } : null;
        var p = new KLEPCharacter(owner, preferences: preferences, outcomeEthics: ethics,
            memory: new KLEPMemory(ringSize: 64)) { ReplyTiming = KLEPReplyTiming.Observed };
        Register(p);
        foreach (string action in new[] {"use", "keep", "recover", "weather"})
            p.RegisterDelayedConsequence(action, Result, 3);
        p.RegisterDelayedConsequence("notice", Outside, 3);
        foreach (string route in new[] {"left", "right", "visit"})
            p.RegisterDelayedConsequence(route, Contact, 3);
        return p;
    }

    private static void Register(KLEPCharacter p) => p.Neuron.KeyManager.RegisterModule("marks",
        new KLEPProperty("view", "ridge", "shape", KLEPKeyValueKind.Integer),
        new KLEPProperty("view", "notch", "shape", KLEPKeyValueKind.Integer),
        new KLEPProperty("view", "note", "inscription", KLEPKeyValueKind.Text));

    private static void RestoreMood(KLEPCharacter p)
    {
        for (int i = 0; i < 90; i++) Step(p);
        Require(Math.Abs(p.Position.X) < .000001f, "return to neutral");
    }

    private static KLEPKeyPayload Marks(int ridge, int notch, string note = "returned") =>
        Data(("ridge", ridge), ("notch", notch), ("note", note), ("unapproved", "discarded"));

    private static KLEPEncounter See(KLEPPersonalLearning learner, int ridge, int notch)
    {
        var encounter = learner.Observe(Marks(ridge, notch, "first"));
        learner.Observe(Marks(ridge, notch, "second"), encounter);
        Require(encounter.Observations.All(e => e.After.Count == 3), "observation filter");
        return encounter;
    }

    private static MemoryEpisode Experience(KLEPCharacter p, string id, int sign, string heard = "unknown")
    {
        var gate = id == "use" ? new KLEPAll(new KLEPKeyPresent("front"), new KLEPKeyPresent("door")) : null;
        if (id == "use") p.Neuron.AddKey(Door);
        Require(Step(p, new Move(id, 2, gate)).SelectedExecutableId == id, "practice");
        var receipt = p.Memory.PendingConsequences.Single();
        Require(p.TryResolveConsequence(receipt.Id, Data(("event", sign), ("tone", heard))), "actual result");
        var episode = p.Memory.Recent(0);
        Require(episode.Action == id && Math.Sign(KLEPLivedExperience.OutcomeImpulse(episode).X) == sign, "credit");
        return episode;
    }

    private static byte[] Prepare(string relationship)
    {
        var p = Create("former");
        var learner = new KLEPPersonalLearning(p, "marks");
        int practice = relationship == "none" ? 0 : 6;
        for (int n = 0; n < practice + 2; ++n)
        {
            bool training = n < practice;
            int sign = n % 2 == 0 ? 1 : -1;
            int ridge = training ? n + 10 : 1;
            var visit = See(learner, ridge, n % 2);
            p.Neuron.AddKey(Front);
            var use = Experience(p, "use", relationship == "neutral-use" ? 0 : sign, sign > 0 ? "bell" : "click");
            if (relationship != "unpaired" || n != 0) learner.Remember(visit, use);
            var held = p.Agent.LastTrace.Decision.KeySnapshot.FindAll(Front.Id).Single();
            if (training)
            {
                int later = relationship == "reversed" || (relationship == "mixed" && n == 0) ? -sign :
                    relationship == "uniform" ? 1 : sign;
                foreach (string target in new[] {"keep", "recover"})
                {
                    p.Neuron.AddKey(Scene);
                    learner.Remember(visit, Experience(p, target, later));
                }
                Require(p.Neuron.RemoveKey(held), "release practice object");
            }
            else
            {
                var recipient = Create("recipient");
                Require(KLEPKeyExchange.GiveKey("pass", p.Neuron, held, recipient.Neuron).Succeeded, "transfer");
                Require(Step(recipient).KeySnapshot.Contains(Front.Id), "delivery");
                var stranger = new KLEPPersonalLearning(recipient, "marks");
                Require(stranger.Recognize(Marks(1, n % 2), 2, 2).Status == KLEPRecognitionStatus.Unlearned,
                    "inherited encounter");
                Reject<ArgumentException>(() => stranger.Recall(visit, "use"));
                Reject<ArgumentException>(() => stranger.Remember(See(stranger, 1, n % 2), use));
                Require(learner.Recall(visit, "use").Single() == use, "giver's own memory");
            }
            Step(p);
        }
        RestoreMood(p);
        return p.SaveLearning();
    }

    private static string Tone(MemoryEpisode e) => e.Outputs.Single().Payload.TryGetText("tone", out string tone) ? tone : null;
    private static string Effect(MemoryEpisode e) => e.Outputs.Single().Payload.TryGetInteger("event", out var x)
        ? x > 0 ? "welcome" : "unpleasant" : null;

    private static float Choose(byte[] saved, string target, KLEPKeyPayload view, bool pay, KLEPTransferStatus status,
        int fee = 2, bool enabled = true)
    {
        var p = KLEPCharacter.LoadLearning(saved, () => Create("former"));
        var learner = new KLEPPersonalLearning(p, "marks");
        var other = Create("other");
        bool recover = target == "recover";
        var holder = recover ? other : p;
        holder.Neuron.AddKey(Front);
        var item = Step(holder).KeySnapshot.FindAll(Front.Id).Single();
        var match = learner.Recognize(view, 2, 2);
        var before = p.SaveLearning();
        var link = learner.Forecast(match, "use", target, Tone, Effect, 3);
        Require(link.Status == status && before.SequenceEqual(p.SaveLearning()), "prediction changed state or status " + link.Status);
        KLEPActionValue value = null;
        if (enabled) p.SetActionValuation((keys, id) =>
        {
            var bid = learner.Value(link, keys, id);
            if (id == target) value = bid;
            return bid;
        });
        var menu = new List<Move> { new Move(target, 2 - fee / 100f, recover ? null : new KLEPKeyPresent("front")),
            new Move(recover ? "leave" : "give"), new Move("use", 10,
                new KLEPAll(new KLEPKeyPresent("door"), new KLEPKeyPresent("front"))) };
        if (!recover) menu.Add(new Move("discard"));
        var decision = Step(p, menu.ToArray());
        string choice = decision.SelectedExecutableId;
        Require(!decision.Candidates.Single(c => c.StableId == "use").IsEligible, "lost door");
        Require((choice == target) == pay, "unexpected " + choice + " for " + target + ", " + status + ", " + value?.Amount);
        Require((value != null) == (status == KLEPTransferStatus.Supported && enabled), "abstention");
        int wallet = 100;
        if (choice == target)
        {
            if (recover)
            {
                var grant = KLEPKeyExchange.CreateTakeGrant("counter", other.Neuron, item, p.Neuron);
                Require(KLEPKeyExchange.TakeKey("collect", grant, p.Neuron).Succeeded, "counter settlement");
            }
            wallet -= fee;
            Require(p.TryCloseConsequence(p.Memory.PendingConsequences.Single().Id), "do not assume happiness");
        }
        if (choice == "give") Require(KLEPKeyExchange.GiveKey("give", p.Neuron, item, other.Neuron).Succeeded, "donation");
        if (choice == "discard") Require(p.Neuron.RemoveKey(item), "discard");
        Require(Step(p).KeySnapshot.Contains(Front.Id) == pay && wallet == (pay ? 100 - fee : 100), "settlement");
        return decision.Candidates.Single(c => c.StableId == target).Score.Value;
    }

    private static void Objects()
    {
        var direct = Prepare("direct");
        Reject<InvalidDataException>(() => KLEPCharacter.LoadLearning(direct, () => Create("recipient")));
        var restored = KLEPCharacter.LoadLearning(direct, () => Create("former"));
        var learner = new KLEPPersonalLearning(restored, "marks");
        var target = Marks(1, 0);
        var known = learner.Recognize(target, 2, 2);
        Require(known.Status == KLEPRecognitionStatus.Match && known.MatchingMarks == 2 &&
            learner.Recall(known.Encounter, "use").Select(Tone).Single() == "bell", "changed reminder");
        var directEvidence = learner.Recall(known.Encounter, "use").Single();
        var fromSound = learner.ForecastObserved(directEvidence, "recover", Tone, Effect, 3);
        Require(fromSound.Prediction == "welcome" && fromSound.Evidence.Count == 3, "direct outcome transfer");
        var unexposed = new KLEPPersonalLearning(Create("other"), "marks");
        Reject<ArgumentException>(() => unexposed.ForecastObserved(directEvidence, "recover", Tone, Effect, 3));
        Require(learner.Recognize(Data(("ridge", 1)), 1, 2).Status == KLEPRecognitionStatus.Ambiguous, "tied visits");
        Require(learner.Recognize(KLEPKeyPayload.Empty, 1, 2).Status == KLEPRecognitionStatus.Insufficient, "hidden");
        Require(learner.Recognize(Marks(123, 1), 2, 2).Status == KLEPRecognitionStatus.Conflict, "new marks");
        foreach (string action in new[] {"keep", "recover"})
        {
            const KLEPTransferStatus ok = KLEPTransferStatus.Supported;
            float actual = Choose(direct, action, target, true, ok);
            Require(Choose(direct, action, Marks(1, 0, "substitute"), true, ok) == actual, "convincing substitute");
            Choose(direct, action, target, false, ok, enabled: false);
            Choose(direct, action, Marks(1, 1), false, ok);
            Choose(direct, action, target, false, ok, fee: 50);
            Choose(direct, action, KLEPKeyPayload.Empty, false, KLEPTransferStatus.Unrecognized);
            Choose(Prepare("none"), action, target, false, KLEPTransferStatus.Insufficient);
            Choose(Prepare("uniform"), action, target, false, KLEPTransferStatus.NoContrast);
            Choose(Prepare("mixed"), action, target, false, KLEPTransferStatus.Conflict);
            Choose(Prepare("unpaired"), action, target, false, KLEPTransferStatus.Unpaired);
            var reversed = Prepare("reversed");
            Choose(reversed, action, target, false, ok);
            Choose(reversed, action, Marks(1, 1), true, ok);
            Choose(Prepare("neutral-use"), action, target, true, ok);
        }
        for (int i = 0; i < restored.Neuron.KeyManager.Capacity; i++)
            restored.Neuron.KeyManager.Record("other", "other", null, null, null, true);
        Require(known.Encounter.Observations.Count == 0 &&
            learner.Recognize(target, 2, 2).Status == KLEPRecognitionStatus.Unlearned, "bounded evidence");
        Reject<ArgumentException>(() => learner.Forecast(known, "use", "keep", Tone, Effect, 3));
    }

    private static KLEPSensoryLearning Garden(KLEPCharacter p) =>
        new(p, "notice", Outside.Id, Contact.Id, Sample.Id, new[] {Flower.Id, Fern.Id}, 3, .05f);

    private static void Sense(KLEPCharacter p, KLEPKeyDefinition plant, bool training = false)
    {
        p.Neuron.AddKey(Sample);
        if (plant != null) p.Neuron.AddKey(plant);
        var seen = Step(p, training ? new[] { new Move("notice") } : Array.Empty<Move>());
        Require(seen.KeySnapshot.Contains(Sample.Id) &&
            (plant == null || seen.KeySnapshot.Contains(plant.Id)), "actual sensory observation");
    }

    private static KLEPCharacter Grow(string owner, string regime, float? target = 1)
    {
        var p = Create(owner, target);
        for (int i = 0; i < 4; ++i)
        foreach (var signal in new[] {Flower, Fern, null})
        {
            int usual = signal == Flower ? 1 : signal == Fern ? -1 : 0;
            int sign = regime == "reverse" ? -usual : regime == "mixed" && i == 0 ? -usual :
                regime == "uniform" ? 1 : regime == "neutral" ? 0 : usual;
            Sense(p, signal, true);
            Require(p.TryResolveConsequence(p.Memory.PendingConsequences.Single().Id, Data(("event", sign))), "outside");
        }
        for (int i = 0; i < p.Memory.Capacity; ++i) Step(p, new Move("work"));
        RestoreMood(p);
        Require(Enumerable.Range(0, p.Memory.RecentCount).All(i => p.Memory.Recent(i).Action != "notice"),
            "childhood left ring");
        return KLEPCharacter.LoadLearning(p.SaveLearning(), () => Create(owner, target));
    }

    private static KLEPSensoryResponse Arrive(KLEPCharacter p, KLEPKeyDefinition signal)
    {
        var model = Garden(p);
        var pending = p.Memory.PendingConsequences.Single();
        Reject<InvalidOperationException>(() => model.SettleContact(pending));
        Sense(p, signal);
        float withoutContact = p.Forecast(KLEPEmotionVector.Zero).Position.X;
        var result = model.SettleContact(pending);
        Require(Math.Sign(p.Position.X - withoutContact) == result.Sign, "mood versus matched neutral arrival");
        Reject<ArgumentException>(() => model.SettleContact(pending));
        Require(p.Memory.Recent(0).Action == pending.Action && p.Memory.Recent(0).Tick == pending.IssuedAt &&
            Math.Sign(KLEPLivedExperience.OutcomeImpulse(p.Memory.Recent(0)).X) == result.Sign, "real route credit");
        var later = Step(p);
        Require(!later.KeySnapshot.Contains(Sample.Id) && !later.KeySnapshot.Contains(Flower.Id) &&
            !later.KeySnapshot.Contains(Fern.Id), "transient cues");
        return result;
    }

    private static byte[] LearnRoads(KLEPCharacter p)
    {
        for (int n = 0; n < 4; n++)
        foreach (string side in new[] {"left", "right"})
        {
            p.Neuron.AddKey(Open);
            Step(p, new Move(side, 2, new KLEPKeyPresent("open")));
            Arrive(p, side == "left" ? Flower : Fern);
        }
        RestoreMood(p);
        return p.SaveLearning();
    }

    private static void Trip(byte[] data, string owner, string expected, KLEPKeyDefinition found = null,
        int reaction = 0, float fee = .02f, bool blocked = false, float? target = 1, int mood = -1)
    {
        var p = KLEPCharacter.LoadLearning(data, () => Create(owner, target));
        Experience(p, "weather", mood);
        p.Neuron.AddKey(Open);
        var decision = Step(p, new Move("left", 2 - fee, new KLEPKeyPresent(blocked ? "closed" : "open")),
            new Move("right", 2 - fee, new KLEPKeyPresent("open")), new Move("rest"));
        Require(decision.SelectedExecutableId == expected,
            "trip " + owner + " expected " + expected + " got " + decision.SelectedExecutableId);
        Require(!decision.KeySnapshot.Contains(Flower.Id) && !decision.KeySnapshot.Contains(Fern.Id), "before arrival");
        if (blocked) Require(!decision.Candidates.Single(c => c.StableId == "left").IsEligible, "road lock");
        if (expected == "rest")
        {
            Require(p.Memory.PendingConsequences.Count == 0, "free rest");
            return;
        }
        var prediction = p.Forecasts.Single(f => f.Action == expected);
        Require(prediction.Total > fee && prediction.Recall.Count == 4, "practiced journey forecast");
        float wallet = 1 - fee;
        var settled = Arrive(p, found);
        Require(wallet < 1 && settled.Sign == reaction, "paid trip result");
        var loaded = KLEPCharacter.LoadLearning(p.SaveLearning(), () => Create(owner, target));
        var receipts = KLEPLivedExperience.Completed(loaded.Memory, expected);
        Require(receipts.Count == 5 && loaded.Position == p.Position &&
            receipts.Last().Outputs.Single().Payload.TryGetText(KLEPSensoryLearning.CueField, out string actual) &&
            actual == (found?.Id.Value ?? string.Empty), "post-trip result and mood survive reload");
    }

    private static void Sensations()
    {
        var a = Grow("ash", "usual");
        var b = Grow("brook", "reverse");
        var garden = Garden(a);
        var estimate = garden.Association(Flower.Id);
        Require(estimate.Sign == 1 && garden.Association(Fern.Id).Sign == -1 &&
            Garden(b).Association(Flower.Id).Sign == -1 && Garden(b).Association(Fern.Id).Sign == 1, "opposite histories");
        foreach (string history in new[] {"neutral", "uniform", "mixed"})
        {
            var neutral = Garden(Grow("casey", history));
            Require(neutral.Association(Flower.Id).Sign == 0 && neutral.Association(Fern.Id).Sign == 0, "abstain " + history);
        }
        Trip(a.SaveLearning(), "ash", "rest");
        var practiced = LearnRoads(a);
        Trip(practiced, "ash", "left", Flower, 1);
        Trip(practiced, "ash", "left", Fern, -1);
        Trip(practiced, "ash", "left");
        Trip(practiced, "ash", "rest", fee: .50f);
        Trip(practiced, "ash", "rest", blocked: true);
        Trip(LearnRoads(b), "brook", "right", Fern, 1);
        Trip(LearnRoads(Grow("indifferent", "usual", null)), "indifferent", "rest", target: null);
        var content = LearnRoads(Grow("content", "usual", .05f));
        Trip(content, "content", "left", Flower, 1, target: .05f);
        Trip(content, "content", "rest", target: .05f, mood: 1);
        for (int i = 0; i < 8; i++)
        {
            Step(a, new Move("visit"));
            Require(Arrive(a, Flower).Sign == 1, "actual contact");
        }
        var after = garden.Association(Flower.Id);
        Require(after.Samples == estimate.Samples && after.Comparisons == estimate.Comparisons &&
            after.Contrast == estimate.Contrast, "no self-reinforcement");
        Step(a, new Move("visit"));
        var request = a.Memory.PendingConsequences.Single();
        Reject<ArgumentException>(() => Garden(b).SettleContact(request));
        a.Neuron.AddKey(Fern);
        Sense(a, Flower);
        Require(garden.SettleContact(request).Status == KLEPSensoryStatus.Ambiguous, "multiple sensations");
        Step(a, new Move("left"));
        Step(a, new Move("right"));
        var two = a.Memory.PendingConsequences.ToArray();
        Sense(a, Flower);
        Garden(a).SettleContact(two[0]);
        Reject<InvalidOperationException>(() => Garden(a).SettleContact(two[1]));
        Require(a.TryCloseConsequence(two[1].Id), "no duplicate sample credit");

        // Contradiction first suspends the response. Once earlier episodes leave
        // the bounded detailed samples, the same individual can learn a reversal.
        for (int i = 0; i < 40; ++i)
        {
            Sense(a, Flower, true);
            Require(a.TryResolveConsequence(a.Memory.PendingConsequences.Single().Id, Data(("event", -1))), "reversal");
            if (i == 0) Require(garden.Association(Flower.Id).Status == KLEPSensoryStatus.Conflict, "new conflict");
        }
        Require(garden.Association(Flower.Id).Sign == -1, "same observer changed association");
    }

    private static void Pool()
    {
        var pool = new KLEPNeuronPool(1);
        KLEPPersonalLearning old;
        KLEPSensoryLearning prior;
        using (var lease = pool.Rent("one"))
        {
            var first = lease.CreateCharacter();
            Register(first);
            old = new KLEPPersonalLearning(first, "marks");
            prior = Garden(first);
            See(old, 7, 9);
        }
        using (var lease = pool.Rent("two"))
        {
            var second = lease.CreateCharacter();
            Register(second);
            Require(new KLEPPersonalLearning(second, "marks").Recognize(Marks(7, 9), 2, 2).Encounter == null &&
                Garden(second).Association(Flower.Id).Samples == 0, "fresh rental");
            Reject<ObjectDisposedException>(() => old.Recognize(Marks(7, 9), 2, 2));
            Reject<ObjectDisposedException>(() => prior.Association(Flower.Id));
        }
    }

    public static void Run()
    {
        Objects();
        Sensations();
        Pool();
        Console.WriteLine("Personal recognition, transfer and sensory checks passed. Swapped marks and routes fooled the observer. Missing flowers earned no response.");
    }
}
