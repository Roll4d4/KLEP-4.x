using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Ethics;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Examples
{
    // The host supplies the world, the available actions and Bram's values.
    // The same code runs in the console example and the Unity menu command.
    public static class TwoBrams
    {
        private static readonly KLEPKeyDefinition Window = Key("conversation.window");
        private static readonly KLEPKeyDefinition Reply = Key("conversation.reply");
        private static readonly KLEPKeyDefinition Road = Key("road");

        private static KLEPKeyDefinition Key(string id) => new KLEPKeyDefinition(new KLEPKeyId(id), id);
        private static KLEPKeyPayload Field(string name, KLEPKeyValue value) =>
            new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { [name] = value });

        private sealed class Action : KLEPExecutableBase
        {
            public Action(string id, float weight, KLEPKeyDefinition requires)
                : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
                    executionLocks: new[] { new KLEPLock(id + ".lock", id, new KLEPKeyPresent(requires.Id.Value)) },
                    baseAttractiveness: weight)) { }

            // Sending an invitation always works. The listener can still decline later.
            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
                KLEPExecutableTickStatus.Succeeded;
        }

        private static bool? Answer(KLEPOutcome outcome)
        {
            foreach (var item in outcome.Fields())
                if (item.key == Reply.Id && item.field.Name == "welcomed" &&
                    item.field.Value.TryGetBoolean(out bool yes)) return yes;
            return null;
        }

        private static KLEPCharacter Create(bool rapportMatters)
        {
            var ethics = new KLEPWeightedEthicsEvaluator<KLEPOutcome>("exchange", "1", "valence", "arousal",
                KLEPEmotionVector.Zero, new[] {
                    new KLEPWeightedEthicsRule<KLEPOutcome>("yes", 1, o => Answer(o) == true,
                        new KLEPEmotionVector(.55f, -.15f), "welcomed"),
                    new KLEPWeightedEthicsRule<KLEPOutcome>("no", 1, o => Answer(o) == false,
                        new KLEPEmotionVector(-.55f, .15f), "declined") });
            var preference = new KLEPPreference("rapport", 3f, _ =>
                new KLEPDesireAssessment(.5f, rapportMatters ? 1f : 0f, "Pleasant, calm exchange"),
                preferredEmotion: new KLEPEmotionVector(.6f, -.2f));
            var bram = new KLEPCharacter("bram", memory: new KLEPMemory(ringSize: 8, repetitions: 2),
                preferences: new[] { preference }, outcomeEthics: ethics, enableExploration: true);
            bram.Neuron.RegisterExecutable(new Action("invite", 30, Window));
            bram.Neuron.RegisterExecutable(new Action("wait", 24, Window));
            bram.Neuron.RegisterExecutable(new Action("travel", 1, Road));
            bram.RegisterDelayedConsequence("invite", Reply, 3);
            bram.Exploration.ConfidenceEnabled = true;
            bram.Exploration.ConfidenceMode = KLEPConfidenceMode.WeightPrediction;
            bram.UseRelativeDesireScores = true;
            return bram;
        }

        private static byte[] History(string welcomingListener)
        {
            // Keep the pressure at zero while collecting matched experience.
            var bram = Create(false);
            string decliningListener = welcomingListener == "Rowan" ? "Kit" : "Rowan";
            void Travel()
            {
                bram.Neuron.AddKey(Road);
                bram.Tick();
            }
            for (int i = 0; i < 10; i++)
            {
                bool welcome = i % 2 == 0;
                string listener = welcome ? welcomingListener : decliningListener;
                bram.Neuron.AddKey(Window, Field("person", listener));
                Require(bram.Tick().Decision.SelectedExecutableId == "invite", "Practice histories diverged");
                Travel();
                Travel();
                var receipt = bram.Memory.PendingConsequences.Single();
                Require(bram.TryResolveConsequence(receipt.Id, Field("welcomed", welcome)), "Reply lost");
                for (int leg = 0; leg < 4; leg++) Travel();
            }
            for (int i = 0; i < 4; i++) Travel();
            for (int i = 0; i < 28; i++) bram.Tick();
            Require(Enumerable.Range(0, 8).All(i => bram.Memory.Recent(i).Action == "travel"),
                "An invitation is still in short-term memory");
            return bram.SaveLearning();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        public static string Run()
        {
            var a = History("Rowan");
            var b = History("Kit");
            const string finalListener = "Rowan"; // Try "Kit" for the other listener.
            var report = new StringBuilder($"Two Brams | Both meet {finalListener} again after reload\n");
            foreach (bool pressure in new[] { true, false })
            {
                var first = KLEPCharacter.LoadLearning(a, () => Create(pressure));
                var second = KLEPCharacter.LoadLearning(b, () => Create(pressure));
                Require(first.Position.Equals(second.Position) && first.Velocity.Equals(second.Velocity),
                    "The two emotional states differ before the decision");
                report.AppendLine(pressure ? "Rapport pressure on" : "Rapport pressure off");
                foreach (var bram in new[] { first, second })
                {
                    bram.Neuron.AddKey(Window, Field("person", finalListener));
                    var choice = bram.Tick().Decision;
                    var options = choice.Candidates.Where(c => c.IsEligible).ToArray();
                    Require(options.Length == 2, "Unexpected menu");
                    var invite = options.Single(c => c.StableId == "invite");
                    var wait = options.Single(c => c.StableId == "wait");
                    var forecast = bram.Forecasts.Single(f => f.Action == "invite");
                    var recall = forecast.Recall;
                    var replies = recall.Outcomes.Select(Answer).ToArray();
                    Require(recall.Source == KLEPRecallSource.Exact && replies.Length == 5 &&
                        replies.All(r => r.HasValue), "Expected five exact replies");
                    var who = bram == first ? "A" : "B";
                    report.AppendLine(FormattableString.Invariant(
                        $"  {who} | welcomed {replies.Count(r => r == true)}/5 | forecast {forecast.Total:+0.00;-0.00;0.00} | invite {invite.Score.Value:F2} | wait {wait.Score.Value:F2} | chose {choice.SelectedExecutableId}"));
                }
                var left = first.Exploration.Readings["invite"];
                var right = second.Exploration.Readings["invite"];
                Require(left.Samples == 10 && left.Samples == right.Samples &&
                    left.SignedConfidence == right.SignedConfidence &&
                    left.Prediction.Confidence == right.Prediction.Confidence, "Unequal practice or confidence");
            }
            return report.ToString().TrimEnd();
        }
    }
}
