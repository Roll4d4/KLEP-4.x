using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Checks;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Ethics;
using Roll4d4.Klep.Memory;

ChoiceChecks.Run();
DecisionChecks.Run();
Console.WriteLine("V4 decision checks passed against the development assembly.");
RecallChecks.Run();
Console.WriteLine("V4 recall checks passed against the development assembly.");
PoolSafetyChecks.Run();
PoolChecks.Run();
Console.WriteLine("V4 pool checks passed against the development assembly.");
LivedChecks.Run();
Console.WriteLine("Lived experience consumer checks passed.");
ArchiveChecks.Run();
ContextChecks.Run();
Console.WriteLine("Archive and contextual learning checks passed.");
CompositionChecks.Run();
Console.WriteLine("CompositionChecks passed.");
TransparencyChecks.Run();
Console.WriteLine("TransparencyChecks passed.");
WitnessBoundaryChecks.Run();
Console.WriteLine("WitnessBoundaryChecks passed.");
WitnessChecks.Run();
Console.WriteLine("WitnessChecks passed.");
AssociationCommunityChecks.Run();
Console.WriteLine("AssociationCommunityChecks passed.");
CommunityCatalogueChecks.Run();
Console.WriteLine("CommunityCatalogueChecks passed.");
ChoiceObserverChecks.Run();
Console.WriteLine("ChoiceObserverChecks passed.");
ContextComparisonChecks.Run();
Console.WriteLine("ContextComparisonChecks passed.");
OpportunityValueChecks.Run();
Console.WriteLine("OpportunityValueChecks passed.");
PlannerAttentionChecks.Run();
Console.WriteLine("PlannerAttentionChecks passed.");
PracticeEvidenceChecks.Run();
Console.WriteLine("PracticeEvidenceChecks passed.");
RetainedAssociationChecks.Run();
Console.WriteLine("RetainedAssociationChecks passed.");
KeyHistoryChecks.Run();
Console.WriteLine("KeyHistoryChecks passed.");
PersonalLearningChecks.Run();
Console.WriteLine("PersonalLearningChecks passed.");
ProcedureChecks.Run();
Console.WriteLine("ProcedureChecks passed.");
WorldChecks.Run();
Console.WriteLine("WorldChecks passed.");
CommunityActivityChecks.Run();
Console.WriteLine("CommunityActivityChecks passed.");
AnonymousCommunityChecks.Run();
Console.WriteLine("AnonymousCommunityChecks passed.");
ObserverPerformanceChecks.Run();
Console.WriteLine("ObserverPerformanceChecks passed.");
CommunityChecks.Run();
Console.WriteLine("CommunityChecks passed.");
CrossingRegressionChecks.Run();
Console.WriteLine("CrossingRegressionChecks passed.");
EconomicRegressionChecks.Run();
Console.WriteLine("EconomicRegressionChecks passed.");
LearningRegressionChecks.Run();
Console.WriteLine("LearningRegressionChecks passed.");
WorldCommunityChecks.Run();
Console.WriteLine("WorldCommunityChecks passed.");

static class LivedChecks
{
    private static readonly KLEPDesireAssessment Assessment = new(.5f, 1, "enjoyment");
    private static readonly KLEPPreference Taste = new("taste", 1, _ => Assessment,
        preferredEmotion: new KLEPEmotionVector(1, 0));
    private static readonly KLEPKeyDefinition Result = new(new KLEPKeyId("result"), "Result");

    private sealed class Activity : KLEPExecutableBase
    {
        private readonly bool enjoy;
        internal Activity(string name, bool enjoy = true) : base(new KLEPExecutableDefinition(
            name, name, KLEPExecutableKind.Action, baseAttractiveness: 1,
            declaredOutputs: new[] { Result })) => this.enjoy = enjoy;

        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
        {
            context.Add(Result, Payload(enjoy));
            return KLEPExecutableTickStatus.Succeeded;
        }
    }

    private static KLEPKeyPayload Payload(bool enjoy) =>
        new(new Dictionary<string, KLEPKeyValue> { ["enjoy"] = enjoy });

    private static IKLEPEthicsEvaluator<KLEPOutcome> Ethics() => new KLEPWeightedEthicsEvaluator<KLEPOutcome>(
        "experience", "1", "valence", "arousal", KLEPEmotionVector.Zero,
        new[] {
            new KLEPWeightedEthicsRule<KLEPOutcome>("positive", 1,
                o => o.Fields().Any(f => f.key == Result.Id && f.field.Value.TryGetBoolean(out bool v) && v),
                new KLEPEmotionVector(.15f, 0), "pleasant result"),
            new KLEPWeightedEthicsRule<KLEPOutcome>("negative", 1,
                o => o.Fields().Any(f => f.key == Result.Id && f.field.Value.TryGetBoolean(out bool v) && !v),
                new KLEPEmotionVector(-.15f, 0), "unpleasant result")
        });

    private static KLEPCharacter Worker(KLEPNeuronLease lease)
    {
        var person = lease.CreateCharacter(memory: new KLEPMemory(ringSize: 128), outcomeEthics: Ethics());
        person.Neuron.RegisterExecutable(new Activity("hammer"));
        person.Neuron.RegisterExecutable(new Activity("fish"));
        person.Neuron.RegisterExecutable(new Activity("hammer-renamed"));
        person.Neuron.RegisterExecutable(new Activity("unpleasant", false));
        person.Neuron.RegisterExecutable(new Activity("inquiry"));
        person.Neuron.RegisterExecutable(new Activity("delayed"));
        person.RegisterDelayedConsequence("delayed", Result, 16);
        return person;
    }

    private static void Require(bool condition, string explanation)
    {
        if (!condition) throw new InvalidOperationException(explanation);
    }

    private static void Do(KLEPCharacter person, string name, int repetitions = 1)
    {
        person.SetActionValuation((_, id) => new KLEPActionValue(id == name ? 2 : -2, "engineering selection"));
        for (int i = 0; i < repetitions; i++)
            Require(person.Tick().Decision.SelectedExecutableId == name, "Activity did not complete: " + name);
    }

    private static string Group(MemoryEpisode episode) => episode.Action == "hammer-renamed" ? "hammer" : episode.Action;

    private static IReadOnlyList<MemoryEpisode> Clock(KLEPCharacter person) =>
        new[] { "hammer", "hammer-renamed", "fish", "unpleasant", "delayed" }
            .SelectMany(id => KLEPLivedExperience.Completed(person.Memory, id)).ToArray();

    private static IReadOnlyDictionary<string, float> Heat(KLEPCharacter person) =>
        KLEPLivedExperience.Heat(person.Memory, Clock(person), Group);

    internal static void Run()
    {
        var pool = new KLEPNeuronPool(1);
        byte[] saved;
        MemoryEpisode[] privateEpisodes;
        float recoveredHeat, recoveredEnjoyment;
        using (var lease = pool.Rent("Ada"))
        {
            var person = Worker(lease);
            Do(person, "hammer", 12);
            float hot = Heat(person)["hammer"];
            Require(hot >= 8, "Repetition failed to produce high heat.");
            Do(person, "hammer-renamed");
            float renamed = Heat(person)["hammer"];
            Require(renamed >= hot, "Cosmetic action ID changed the experienced group.");
            Do(person, "inquiry", 5);
            Require(Heat(person)["hammer"] == renamed, "Internal inquiry was counted as lived time.");
            Do(person, "fish", 2);
            Require(Heat(person)["hammer"] < renamed && Heat(person)["hammer"] > 0, "Recovery should be gradual.");
            Do(person, "fish", 22);
            recoveredHeat = Heat(person)["hammer"];
            Require(recoveredHeat < renamed, "Time away failed to cool an older activity.");
            privateEpisodes = KLEPLivedExperience.Completed(person.Memory, "hammer").ToArray();
            var hotForecast = KLEPLivedExperience.Enjoyment(person, Taste, Assessment, privateEpisodes, 10);
            var recovered = KLEPLivedExperience.Enjoyment(person, Taste, Assessment, privateEpisodes, recoveredHeat);
            Require(hotForecast.Benefit.Contribution > 0 && hotForecast.Total == 0 && recovered.Total > hotForecast.Total,
                "Positive experience did not recover its anticipated value.");
            recoveredEnjoyment = recovered.Total;
            // A new negative outcome remains a negative signed contribution under maximal heat.
            Do(person, "unpleasant");
            var unpleasant = KLEPLivedExperience.Completed(person.Memory, "unpleasant");
            var adverse = KLEPLivedExperience.Enjoyment(person, Taste, Assessment, unpleasant, 10);
            Require(adverse.Benefit.Contribution < 0 && adverse.Satiation == 0 && adverse.Total == adverse.Benefit.Contribution,
                "Satiation discounted an adverse effect.");
            Do(person, "delayed");
            Require(KLEPLivedExperience.Completed(person.Memory, "delayed").Count == 0, "Pending outcome appeared as completed.");
            var pending = person.Memory.PendingConsequences.Single(p => p.Action == "delayed");
            Do(person, "inquiry");
            Require(person.TryResolveConsequence(pending.Id, Payload(true)), "Delayed settlement failed.");
            var settled = KLEPLivedExperience.Completed(person.Memory, "delayed").Single();
            Require(settled.ObservedAt > settled.Tick && KLEPLivedExperience.OutcomeImpulse(settled).X > 0,
                "Delayed consequence did not preserve actual observation time or appraisal.");
            recoveredHeat = Heat(person)["hammer"];
            recoveredEnjoyment = KLEPLivedExperience.Enjoyment(person, Taste, Assessment, privateEpisodes, recoveredHeat).Total;
            saved = person.SaveLearning();
            _ = Heat(person);
            Require(saved.SequenceEqual(person.SaveLearning()), "Query changed learning state.");
        }

        using (var lease = pool.Rent("Bo"))
        {
            var person = Worker(lease);
            Require(Clock(person).Count == 0 && person.Memory.Tick == 0, "Pooled individual inherited lived experiences.");
            try
            {
                KLEPLivedExperience.Enjoyment(person, Taste, Assessment, privateEpisodes, recoveredHeat);
                throw new InvalidOperationException("Accepted another person's episodes.");
            }
            catch (ArgumentException) { }
        }

        using (var lease = pool.Rent("Ada"))
        {
            var person = KLEPCharacter.LoadLearning(saved, () => Worker(lease));
            Require(saved.SequenceEqual(person.SaveLearning()), "Save reload changed learning.");
            var personal = KLEPLivedExperience.Completed(person.Memory, "hammer");
            var forecast = KLEPLivedExperience.Enjoyment(person, Taste, Assessment, personal, Heat(person)["hammer"]);
            Require(Math.Abs(Heat(person)["hammer"] - recoveredHeat) < 1e-6f && Math.Abs(forecast.Total - recoveredEnjoyment) < 1e-6f,
                ($"Reload changed heat or emotional estimate: {recoveredHeat:R}/{Heat(person)["hammer"]:R}; {recoveredEnjoyment:R}/{forecast.Total:R}."));
            Do(person, "hammer");
            Require(KLEPLivedExperience.Completed(person.Memory, "hammer").Count == personal.Count + 1,
                "Returning to a familiar activity failed to produce an actual completion.");
        }
        Require(pool.ActiveCount == 0 && pool.CreatedCount == 1, "Pool leaked a resident.");
    }
}


