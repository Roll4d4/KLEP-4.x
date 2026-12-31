using System;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Checks
{
    public static class ChoiceChecks
    {
        static readonly KLEPChoiceOption[] Menu = { new KLEPChoiceOption("oak"), new KLEPChoiceOption("ash") };

        static void Expect(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        static KLEPReading[] Reading(double left, double right) => new[]
        {
            KLEPReading.Number("alpha", "length", left),
            KLEPReading.Number("beta", "length", right)
        };

        static void Transfer(bool reversed)
        {
            var memory = new KLEPChoiceMemory();
            var pooled = new KLEPChoiceMemory(maxSplits: 0);
            var fresh = Reading(14, 18);
            Expect(memory.Predict(fresh, Menu).Action == null, "Cold start selected an action");
            foreach (var action in new[] { "oak", "ash" })
            for (int i = 0; i < 8; i++)
            foreach (var left in new[] { 12, 20 })
            {
                // Both actions have a majority of failures. Their odds differ by branch.
                bool favored = (left < 16) ^ reversed ^ (action == "ash");
                var row = new KLEPChoiceRecord(Reading(left, 32 - left), Menu, action, action,
                    favored && i >= 5 ? 1 : 0);
                memory.Learn(row);
                pooled.Learn(row);
            }
            var low = memory.Predict(fresh, Menu);
            var high = memory.Predict(Reading(18, 14), Menu);
            Expect(low.Action == (reversed ? "ash" : "oak") && high.Action == (reversed ? "oak" : "ash"),
                "Prediction failed to follow earned evidence");
            Expect(low.For("oak").Comparison != null &&
                Math.Abs(low.For("oak").Probability.Value - (reversed ? 0 : .375)) < 1e-10,
                "Lost a useful split tied on majority accuracy");
            Expect(Math.Abs(pooled.Predict(fresh, Menu).For("oak").Probability.Value - .1875) < 1e-10,
                "Pooled control changed");
            var masked = new[] { new KLEPChoiceOption(low.Action, false), new KLEPChoiceOption(high.Action) };
            Expect(memory.Predict(fresh, masked).Action == high.Action, "Unavailable option chosen");
        }

        static void Review()
        {
            var memory = new KLEPChoiceMemory();
            var state = Reading(7, 11);
            var proof = new[] { KLEPReading.Number("gamma", "length", 21) };
            memory.Learn(new KLEPChoiceRecord(state, Menu, "oak", "ash", 5, "peek", 1, proof));
            Expect(!memory.EstimateCheck(state, "oak", "peek", 0).PreferCheck, "Missing skip treated as a loss");
            var unseen = memory.Predict(state, Menu).For("oak");
            Expect(unseen.Samples == 0 && unseen.ExpectedReward == null, "Invented first action outcome");
            memory.Learn(new KLEPChoiceRecord(state, Menu, "oak", "oak", 2));
            var cheap = memory.Review(state, Menu, "oak", "peek", 1);
            Expect(cheap.PreferCheck && cheap.NetGain == 2 && cheap.Changed == 1 && cheap.Skipped == 1,
                "Review failed to compare the revised choice with skipping");
            Expect(!memory.Review(state, Menu, "oak", "peek", 4).PreferCheck, "Expensive check recommended");
            Expect(!memory.Review(state, Menu, "ash", "peek", 1).PreferCheck, "Transferred across initial choices");
            Expect(memory.Count == 2 && memory.Recall(1).Evidence[0].Value == 21 &&
                memory.Recall(0).Evidence.Count == 0, "Review changed personal history");
            var retained = new KLEPChoiceMemory(capacity: 2);
            retained.Learn(new KLEPChoiceRecord(state, Menu, "oak", "oak", 1, "peek", 1, proof, 2,
                new[] { new KLEPChoiceOutcome("oak", "ash", 5) }));
            retained.Learn(new KLEPChoiceRecord(state, Menu, "oak", "oak", 1, horizon: 2,
                later: new[] { new KLEPChoiceOutcome("oak", "oak", 1) }));
            Expect(!retained.Review(state, Menu, "oak", "peek", 2).Supported, "Mixed horizons");
            var future = retained.Review(state, Menu, "oak", "peek", 2, 2);
            Expect(future.PreferCheck && future.NetGain == 2 && future.Changed == 1,
                "Failed to include earned later outcomes");
            retained.Learn(memory.Recall(0));
            Expect(!retained.Review(state, Menu, "oak", "peek", 2, 2).Supported, "Evicted data leaked");
        }

        static void EvidenceBoundary()
        {
            var memory = new KLEPChoiceMemory();
            var empty = Array.Empty<KLEPReading>();
            foreach (var state in new[] { Reading(1, 2), Reading(2, 1) })
            {
                double reward = state[0].Value < 2 ? 5 : 0;
                memory.Learn(new KLEPChoiceRecord(empty, Menu, "oak", "oak", reward, "peek", 1, state));
                memory.Learn(new KLEPChoiceRecord(state, Menu, "oak", "oak", 2));
            }
            var estimate = memory.Review(Reading(14, 18), Menu, "oak", "peek", 1);
            Expect(estimate.Comparison == null && estimate.NetGain == -.5, "Review used later evidence");
            var poor = new KLEPChoiceMemory();
            foreach (int value in new[] { 0, 0, 0, 1, 1, 1 })
            {
                var context = poor.Count % 2 == 0 ? Reading(1, 2) : Reading(2, 1);
                poor.Learn(new KLEPChoiceRecord(context, Menu, "ash", "ash", value));
            }
            Expect(poor.Predict(Reading(3, 9), Menu).For("ash").Comparison == null,
                "Expected a pooled forecast");
        }

        public static void Run()
        {
            var a = KLEPReading.Identifier("a", "key", "15");
            var b = KLEPReading.Identifier("b", "key", "15");
            var c = KLEPReading.Number("c", "key", 15);
            Expect(a.EqualTo(b) == true && a.Order(b) == null && a.Difference(b) == null &&
                a.EqualTo(c) == null && c.Order(Reading(15, 21)[0]) == null, "Incompatible comparison");
            var readings = Reading(14, 18);
            Expect(readings[0].Order(readings[1]) < 0 && readings[0].Difference(readings[1]) == -4,
                "Signed comparison");
            Transfer(false);
            Transfer(true);
            Review();
            EvidenceBoundary();
            Console.WriteLine("Choice memory controls passed.");
        }
    }
}
