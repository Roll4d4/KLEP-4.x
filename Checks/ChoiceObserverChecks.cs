using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Memory;

public static class ChoiceObserverChecks
{
    static readonly KLEPKeyDefinition Access = new(new KLEPKeyId("permit"), "Permit");
    static readonly KLEPKeyDefinition Report = new(new KLEPKeyId("turn"), "Turn");
    static readonly KLEPChoiceObserver Reader = new(3, "watch", Report.Id);

    sealed class Duty : KLEPExecutableBase
    {
        public Duty(string id, float score, bool locked = false)
            : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
                baseAttractiveness: score, executionLocks: locked
                    ? new[] { new KLEPLock(id + ".permit", "Access", new KLEPKeyPresent(Access.Id.Value)) }
                    : Array.Empty<KLEPLock>())) { }
    }

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static KLEPCharacter Worker(int ring = 8, KLEPKeyDefinition result = null)
    {
        var worker = new KLEPCharacter("reader", memory: new KLEPMemory(ringSize: ring));
        worker.RegisterDelayedConsequence("watch", result ?? Report, 3);
        return worker;
    }

    static KLEPCharacter Restore(byte[] data)
    {
        var worker = KLEPCharacter.LoadLearning(data, () => Worker());
        Check(worker.SaveLearning().SequenceEqual(data), "learning bytes changed on restore");
        return worker;
    }

    static KLEPDecisionTrace Step(KLEPCharacter worker, string expected, params Duty[] options)
    {
        foreach (var option in options) worker.Neuron.RegisterExecutable(option);
        var decision = worker.Tick().Decision;
        var actual = decision.Executions.Single(e => e.Kind == KLEPExecutableStepKind.Solo);
        Check(decision.Fault == null && decision.SelectedExecutableId == expected &&
            actual.ExecutableStableId == expected && actual.State == KLEPExecutableState.Succeeded,
            "expected successful execution of " + expected);
        worker.SetActionValuation(null);
        foreach (var candidate in decision.Candidates) worker.Neuron.RemoveExecutable(candidate.StableId);
        return decision;
    }

    static void Watch(KLEPCharacter worker) => Step(worker, "watch", new Duty("watch", 2));

    static KLEPKeyPayload Turn(string source, double menu, double winner) =>
        new(new Dictionary<string, KLEPKeyValue> { ["source"] = source, ["menu"] = menu, ["winner"] = winner });

    static void Settle(KLEPCharacter worker, KLEPKeyPayload turn)
    {
        var id = worker.Memory.PendingConsequences.Single().Id;
        Check(worker.TryResolveConsequence(id, turn), "receipt missing");
        Check(!worker.TryResolveConsequence(id, turn), "receipt settled twice");
    }

    static void See(KLEPCharacter worker, int menu, int winner, string source = "visitor")
    {
        Watch(worker);
        Settle(worker, Turn(source, menu, winner));
    }

    static KLEPChoiceModel Fit(KLEPCharacter worker) => Reader.Fit(worker.Memory, "visitor");

    static void Evidence()
    {
        var worker = Worker();
        Check(Fit(worker).Count == 6, "cold prior");
        Watch(worker);
        var pending = Restore(worker.SaveLearning());
        Check(Fit(pending).Count == 6, "pending answer leaked");
        Check(pending.TryCloseConsequence(pending.Memory.PendingConsequences.Single().Id), "closure failed");
        See(pending, 0, 1);
        See(pending, 2, 1);
        Check(Fit(pending).Count == 6, "missing, withheld or forced observation constrained order");

        Settle(worker, Turn("visitor", 3, 0));
        See(worker, 3, 1, "peer");
        See(worker, 6, 1);
        var copy = Restore(worker.SaveLearning());
        Check(Fit(copy).Forecast(5).SequenceEqual(new[] { 1, 0, 0 }), "lost A>B>C");
        Check(Reader.Fit(copy.Memory, "peer").Forecast(3).SequenceEqual(new[] { 0, 3, 0 }), "wrong source");
        Check(new KLEPChoiceObserver(3, "other", Report.Id).Fit(copy.Memory, "visitor").Count == 6 &&
            new KLEPChoiceObserver(3, "watch", Access.Id).Fit(copy.Memory, "visitor").Count == 6,
            "wrong observation channel");
        See(copy, 5, 2);
        Check(Fit(copy).Count == 0 && Fit(worker).Count == 1, "contradiction or shared memory");

        var global = Worker(result: new KLEPKeyDefinition(Report.Id, "Turn", scope: KLEPKeyScope.Global));
        See(global, 3, 1);
        Check(Fit(global).Count == 6, "global receipt entered local evidence");

        var small = Worker(3);
        See(small, 3, 0);
        See(small, 6, 1);
        See(small, 0, 0);
        Check(Fit(small).Count == 1, "early eviction");
        See(small, 0, 0);
        Check(small.Memory.RecentCount == 3 && Fit(small).Count == 3, "evicted receipt still fitted");
        See(small, 0, 0);
        Check(Fit(small).Count == 6, "prior did not recover");
    }

    static void Malformed()
    {
        foreach (var bad in new[] {
            Turn(" ", 3, 0), Turn("visitor", 3, 2), Turn("visitor", 8, 1),
            Turn("visitor", 1.5, 0), Turn("visitor", 3, .5), Turn("visitor", -1, 0),
            new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["source"] = "visitor", ["menu"] = 3 })
        })
        {
            var worker = Worker();
            Watch(worker);
            Settle(worker, bad);
            try { Fit(worker); }
            catch (ArgumentException) { continue; }
            throw new InvalidOperationException("malformed report accepted");
        }
    }

    static void Bid(byte[] state, float fee, bool permitted, bool buy)
    {
        var worker = Restore(state);
        // A beat B. C beats A in one of three orders. Seeing AC is worth .25
        // against an outside wage of .25 and a +1/-1 attendance contract for C.
        var quote = Fit(worker).Quote(5, 5, new[] { new[] { .25, .25, .25 }, new[] { -1d, -1d, 1d } });
        Check(quote.Fixed == .25 && quote.Contingent == .5 && quote.Gain == .25, "pre-bid price");
        if (permitted) worker.Neuron.AddKey(Access);
        int calls = 0;
        worker.SetActionValuation((keys, id) =>
        {
            if (id != "watch") return null;
            calls++;
            return new KLEPActionValue((float)quote.Gain, "conditional job earnings");
        });
        var trace = Step(worker, buy ? "watch" : "skip", new Duty("skip", 2), new Duty("watch", 2 - fee, true));
        var watch = trace.Candidates.Single(c => c.StableId == "watch");
        Check(watch.IsEligible == permitted && calls == (permitted ? 1 : 0), "valuation bypassed Lock");
        if (permitted)
            Check(watch.Score == 2.25f - fee &&
                watch.ScoreEvaluation.Components.Single(c => c.SourceId == "host.action-value").Value == .25f,
                "missing pre-choice contribution");
        Check(worker.Memory.PendingConsequences.Count == (buy ? 1 : 0), "receipt on unchosen option");
        Check(Fit(worker).Count == 3, "bid changed model without a reply");
        if (!buy) return;
        var restored = Restore(worker.SaveLearning());
        Settle(restored, Turn("visitor", 5, 2));
        var forecast = Fit(restored).Forecast(5);
        Check(forecast.SequenceEqual(new[] { 0, 0, 1 }), "paid observation missing");
        float value = 2f * forecast[2] / forecast.Sum() - 1;
        restored.SetActionValuation((_, id) => id == "attend" ? new KLEPActionValue(value, "staff C") : null);
        Step(restored, "attend", new Duty("attend", 2), new Duty("outside", 2.25f));
    }

    public static void Run()
    {
        ModelChecks.Run();
        CalibrationChecks.Run();
        Evidence();
        Malformed();
        var worker = Worker();
        See(worker, 3, 0);
        byte[] state = worker.SaveLearning();
        Bid(state, .125f, true, true);
        Bid(state, .375f, true, false);
        Bid(state, .125f, false, false);
    }

    private static class ModelChecks
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Choice model check failed: " + reason);
        }

        static void Near(double actual, double expected) =>
            Check(Math.Abs(actual - expected) < 1e-12, $"got {actual:R}, expected {expected:R}");

        static void Counts(IReadOnlyList<int> actual, params int[] expected)
        {
            Check(actual.Count == expected.Length, "wrong option count");
            for (int i = 0; i < expected.Length; i++)
                Check(actual[i] == expected[i], $"option {i} count");
        }

        static void Reject<T>(Action test) where T : Exception
        {
            try { test(); }
            catch (T) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        public static void Run()
        {
            var empty = new KLEPChoiceCalibration(2, 2, 1);
            var flat = new[] { new[] { double.MaxValue, double.MaxValue } };
            Reject<ArgumentOutOfRangeException>(() => new KLEPChoiceCalibration(1, 2, 1));
            Reject<ArgumentOutOfRangeException>(() => new KLEPChoiceCalibration(2, 2, 0));
            Reject<ArgumentOutOfRangeException>(() => empty.Record(1, 2));
            Reject<ArgumentOutOfRangeException>(() => empty.Forecast(-1, flat));
            Reject<ArgumentException>(() => empty.Gain(new[] { new[] { double.NaN, 1d } }));
            Check(empty.Count == 0, "rejected pair contaminated counts");
            empty.Record(0, 1);
            empty.Record(1, 0);
            empty.Record(1, 1);
            Check(empty.Count == 3 && empty.Gain(flat) == 0 && empty.Forecast(1, flat)[0] == double.MaxValue,
                "finite mean of very large payoffs");

            Reject<ArgumentOutOfRangeException>(() => new KLEPChoiceModel(1));
            Reject<ArgumentOutOfRangeException>(() => new KLEPChoiceModel(8));
            int factorial = 1;
            for (int n = 2; n <= 7; n++)
            {
                factorial *= n;
                var prior = new KLEPChoiceModel(n);
                Check(prior.Options == n && prior.Count == factorial, "uniform prior");
                // Symmetry gives the exact forecast for every nonempty menu without enumerating rankings.
                for (int menu = 1; menu < (1 << n); menu++)
                {
                    int size = 0;
                    for (int bits = menu; bits != 0; bits &= bits - 1) size++;
                    var counts = prior.Forecast(menu);
                    for (int i = 0; i < n; i++)
                        Check(counts[i] == ((menu & (1 << i)) == 0 ? 0 : factorial / size), "menu symmetry");
                }
            }

            var all = new KLEPChoiceModel(3);
            var ab = all.Observe(3, 0);
            Check(ab.Count == 3 && all.Count == 6, "immutable observation");
            Check(ab.Observe(3, 0).Observe(4, 2).Count == 3, "repeat and singleton");
            ab.Forecast(5)[0] = 0;
            Counts(ab.Forecast(5), 2, 0, 1);
            var chain = ab.Observe(6, 1);
            Counts(chain.Forecast(5), 1, 0, 0);
            Check(all.Observe(7, 1).Count == 2, "all offered losers matter");
            var cycle = chain.Observe(5, 2);
            Check(cycle.Count == 0 && cycle.Observe(1, 0).Count == 0, "cycle remains unsupported");
            Counts(cycle.Forecast(7), 0, 0, 0);

            // A > B permits ABC, ACB, CAB. Target AC gives A,A,C. Observing BC gives B,C,C.
            // Staffing C pays -1,-1,+2, so a fixed tie yields outside. After seeing C, staff for +0.5.
            double[][] pay = { new[] { 0d, 0d, 0d }, new[] { -1d, -1d, 2d } };
            var q = ab.Quote(6, 5, pay);
            Counts(q.TargetCounts, 2, 0, 1);
            Check(q.FixedJob == 0 && q.Branches.Count == 2, "fixed tie and possible branches");
            Near(q.Fixed, 0);
            Near(q.Contingent, 1d / 3);
            Near(q.Gain, 1d / 3);
            var b = q.Branches[0];
            var c = q.Branches[1];
            Check(b.Winner == 1 && b.Count == 1 && b.Job == 0, "B branch");
            Check(c.Winner == 2 && c.Count == 2 && c.Job == 1, "C branch");
            Counts(b.TargetCounts, 1, 0, 0);
            Counts(c.TargetCounts, 1, 0, 1);
            Near(b.Value, 0);
            Near(c.Value, .5);
            Near(ab.Quote(5, 5, pay).Gain, 2d / 3);
            Near(ab.Quote(3, 5, pay).Gain, 0);
            Near(ab.Quote(2, 5, pay).Gain, 0);
            Near(chain.Quote(5, 5, pay).Gain, 0);
            Reject<InvalidOperationException>(() => cycle.Quote(5, 5, pay));
            Reject<NotSupportedException>(() => ((IList<int>)q.TargetCounts)[0] = 9);
            Reject<NotSupportedException>(() => ((IList<int>)c.TargetCounts)[0] = 9);
            Reject<NotSupportedException>(() => ((IList<KLEPChoiceBranch>)q.Branches).Clear());
            pay[0] = new[] { 3d, 3d, 3d };
            Near(ab.Quote(5, 5, pay).Gain, 0);
            Near(q.Fixed, 0);
            Near(c.Value, .5);

            // Three available jobs, negative utilities and no implicit free outside option.
            double[][] losses = { new[] { -1d, -4d, -4d }, new[] { -4d, -1d, -4d }, new[] { -4d, -4d, -1d } };
            var loss = all.Quote(7, 7, losses);
            Near(loss.Fixed, -3);
            Near(loss.Contingent, -1);
            Near(loss.Gain, 2);
            var huge = new[] { new[] { double.MaxValue, double.MaxValue, double.MaxValue } };
            var constant = all.Quote(7, 7, huge);
            Check(constant.Fixed == double.MaxValue && constant.Gain == 0, "finite large payoff");

            foreach (int invalid in new[] { -1, 0, 8, 9 })
            {
                Reject<ArgumentOutOfRangeException>(() => all.Forecast(invalid));
                Reject<ArgumentOutOfRangeException>(() => all.Observe(invalid, 0));
                Reject<ArgumentOutOfRangeException>(() => all.Quote(invalid, 5, pay));
                Reject<ArgumentOutOfRangeException>(() => all.Quote(5, invalid, pay));
            }
            foreach (int absent in new[] { -1, 1, 3, 32 })
                Reject<ArgumentOutOfRangeException>(() => all.Observe(5, absent));
            Reject<ArgumentNullException>(() => all.Quote(5, 5, null));
            Reject<ArgumentException>(() => all.Quote(5, 5, Array.Empty<double[]>()));
            Reject<ArgumentException>(() => all.Quote(5, 5, new double[1][]));
            Reject<ArgumentException>(() => all.Quote(5, 5, new[] { new[] { 1d, 2d } }));
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
                Reject<ArgumentException>(() => all.Quote(5, 5, new[] { new[] { 1d, bad, 2d } }));
        }
    }

    private static class CalibrationChecks
    {
        static void Require(bool ok)
        {
            if (!ok) throw new InvalidOperationException("Calibration check failed.");
        }

        public static void Run()
        {
            double[][] jobs = { new[] { 1d, -1 }, new[] { -1d, 1 }, new[] { .25, .25 } };
            var paired = new KLEPChoiceCalibration(2, 2, 2);
            paired.Record(0, 0);
            paired.Record(0, 0);
            paired.Record(1, 1);
            Require(!paired.Supported && paired.Gain(jobs) == null && paired.Forecast(1, jobs) == null);
            paired.Record(1, 1);
            Require(paired.Gain(jobs) == .75);
            paired.Record(1, 0);
            paired.Record(0, 1);
            paired.Record(1, 1);
            paired.Record(0, 0);
            Require(paired.Gain(jobs) == .25);
            Require(paired.Forecast(1, jobs).SequenceEqual(new[] { -.5, .5, .25 }));
            int[] view = paired.Counts(1);
            view[1] = 0;
            Require(paired.Counts(1)[1] == 3);

            // An unbalanced population should use a profitable fixed post instead of the shop.
            var skewed = new KLEPChoiceCalibration(2, 2, 1);
            for (int i = 0; i < 7; i++) skewed.Record(1, 1);
            skewed.Record(0, 0);
            Require(skewed.Gain(jobs) == .25);
            var unrelated = new KLEPChoiceCalibration(2, 2, 1);
            for (int i = 0; i < 4; i++) unrelated.Record(i / 2, i % 2);
            Require(unrelated.Gain(jobs) == 0);
            var reversed = new KLEPChoiceCalibration(2, 2, 1);
            reversed.Record(1, 0);
            reversed.Record(0, 1);
            Require(reversed.Gain(jobs) == .75 && reversed.Forecast(1, jobs)[0] == 1);
        }
    }
}
