using System;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Checks
{
    public static class DecisionChecks
    {
        private static readonly KLEPKeyDefinition Pass =
            new KLEPKeyDefinition(new KLEPKeyId("pass"), "Pass");

        private sealed class Route : KLEPExecutableBase
        {
            public Route(string id, float score, bool gated = false)
                : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
                    executionLocks: gated ? new[] {
                        new KLEPLock(id + ".entry", id, new KLEPKeyPresent(Pass.Id.Value)) } : null,
                    baseAttractiveness: score)) { }

            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
                KLEPExecutableTickStatus.Succeeded;
        }

        private sealed class Observer : IKLEPGuidanceObserver
        {
            public string StableId => "requested";
            public string Version => "1";
            public KLEPGuidanceAdvice Observe(KLEPAgentGuidanceContext context) =>
                new KLEPGuidanceAdvice(StableId, Version, context.Request.CycleIndex,
                    context.Request.Environment, "track", null, 2f);
        }

        private static KLEPCharacter Walker(IKLEPGuidanceObserver observer = null)
        {
            var person = new KLEPCharacter("walker", observer: observer, enableExploration: true);
            person.Neuron.RegisterExecutable(new Route("road", 3));
            person.Neuron.RegisterExecutable(new Route("track", 2));
            person.Neuron.RegisterExecutable(new Route("bridge", 1, true));
            return person;
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        public static void Run()
        {
            var ordinary = Walker();
            var unaided = ordinary.Tick();
            Require(unaided.Decision.SelectedExecutableId == "road" && unaided.NeedsGuidance,
                "Expected ordinary first decision.");

            var person = Walker();
            int calls = 0;
            person.SetActionValuation((keys, id) => throw new Exception("Replaced policy ran."));
            person.SetActionValuation((keys, id) =>
            {
                calls++;
                Reject<InvalidOperationException>(() => person.SetActionValuation(null));
                Require(id != "bridge", "Locked option was priced.");
                return id == "road" ? new KLEPActionValue(-2f, "Toll") : null;
            });
            var priced = person.Tick().Decision;
            var parts = priced.Candidates.Single(c => c.StableId == "road").ScoreEvaluation.Components;
            var change = parts.Single(c => c.SourceId == "host.action-value");
            Require(calls == 2 && priced.SelectedExecutableId == "track" && change.Value == -2f &&
                change.Explanation == "Toll" && change.Kind == KLEPExecutableScoreComponentKind.ExpectedBenefit &&
                !priced.Candidates.Single(c => c.StableId == "bridge").IsEligible,
                "Expected one explained debit and intact eligibility.");
            var before = unaided.Decision.Candidates.Single(c => c.StableId == "road").ScoreEvaluation.Components;
            Require(parts.Take(parts.Count - 1).Select(c => (c.SourceId, c.Value))
                .SequenceEqual(before.Select(c => (c.SourceId, c.Value))), "Lost ordinary scoring.");
            person.SetActionValuation(null);
            Require(person.Tick().Decision.SelectedExecutableId == "road" && calls == 2, "Valuation persisted.");
            person.SetActionValuation((keys, id) => new KLEPActionValue(-100f, "Roads too costly"));
            Require(person.Tick().Decision.SelectedExecutableId == null, "Lost abstention.");
            Reject<ArgumentException>(() => new KLEPActionValue(1, " "));
            Reject<ArgumentOutOfRangeException>(() => new KLEPActionValue(float.NaN, "Missing"));

            var active = Walker(new Observer());
            active.Agent.SetPassiveGuidance("patrol", "1", 5f, t => throw new Exception("Competed with request."));
            var request = active.Tick();
            Require(request.NeedsGuidance && request.WasObserverConsulted &&
                request.Decision.GuidanceAdvice.Advice.ObserverStableId == "requested" &&
                request.Decision.SelectedExecutableId == "track", "Requested guidance lost priority.");

            var watcher = Walker();
            int observations = 0;
            string suggestion = "bridge";
            watcher.Agent.SetPassiveGuidance("patrol", "2", 4f, t =>
            {
                observations++;
                Require(!t.NeedsGuidance && t.Decision.SelectedExecutableId == "road", "Bad passive proposal.");
                Reject<InvalidOperationException>(() => watcher.Agent.ClearPassiveGuidance());
                return suggestion;
            });
            KLEPAgentTickTrace Walk()
            {
                watcher.Neuron.AddKey(Pass, lifetime: KLEPKeyLifetime.OneCycle);
                return watcher.Tick();
            }
            Require(Walk().NeedsGuidance && observations == 0, "Missing first request.");
            var quiet = Walk();
            var applied = quiet.Decision.GuidanceAdvice;
            Require(!quiet.NeedsGuidance && !quiet.WasObserverConsulted && quiet.PreparedGuidanceAdvice == null &&
                quiet.ProvisionalExecutableId == "road" && quiet.Decision.SelectedExecutableId == "bridge" &&
                observations == 1 && quiet.LearningUpdates.Count == 1 &&
                applied?.Kind == KLEPGuidanceAdviceApplicationKind.Applied &&
                applied.Advice.ObserverStableId == "passive.patrol" && applied.Advice.ObserverVersion == "2" &&
                applied.Advice.PolishedLockIds.Single() == "bridge.entry" &&
                applied.Advice.Environment.Equals(quiet.Environment) &&
                applied.Advice.RequestCycleIndex == quiet.Decision.CycleIndex &&
                applied.Advice.EvidenceFingerprint.Equals(quiet.EvidenceFingerprint) &&
                applied.EffectiveScore - applied.PreObserverScore == 4f, "Incorrect passive application.");
            var locked = watcher.Tick();
            Require(observations == 2 && locked.Decision.GuidanceAdvice == null &&
                locked.Decision.SelectedExecutableId == "road", "Passive signal bypassed a Lock.");
            suggestion = "missing";
            Require(Walk().Decision.GuidanceAdvice == null && observations == 3, "Unknown target accepted.");
            suggestion = null;
            Require(Walk().Decision.GuidanceAdvice == null && observations == 4, "Silence reapplied old signal.");
            var bytes = watcher.SaveLearning();
            var restored = KLEPCharacter.LoadLearning(bytes, () => Walker());
            Require(restored.Tick().Decision.GuidanceAdvice == null, "Load retained callback.");
            watcher.Agent.ClearPassiveGuidance();
            Require(Walk().Decision.GuidanceAdvice == null && observations == 4, "Passive removal failed.");
            KLEPCharacter Configured()
            {
                var traveler = Walker();
                traveler.SetActionValuation((keys, id) => id == "track" ? new KLEPActionValue(-1f, "Toll") : null);
                traveler.Agent.SetPassiveGuidance("scout", "1", 3f, t => "track");
                return traveler;
            }
            var original = Configured();
            original.Tick();
            var resumed = KLEPCharacter.LoadLearning(original.SaveLearning(), Configured);
            var expected = original.Tick();
            var observed = resumed.Tick();
            var update = observed.LearningUpdates.Single();
            Require(observed.Decision.SelectedExecutableId == "track" &&
                observed.Decision.SelectedExecutableId == expected.Decision.SelectedExecutableId &&
                observed.Decision.GuidanceAdvice?.Advice.ObserverStableId == "passive.scout" &&
                observed.Decision.Candidates.Single(c => c.StableId == "track").ScoreEvaluation.Components
                    .Single(c => c.SourceId == "host.action-value").Value == -1f &&
                update.ExecutableStableId == "road" && update.UpdatedQValue == expected.LearningUpdates.Single().UpdatedQValue &&
                update.SampleCount == 1, "Restored policies or pending update diverged.");
            Reject<ArgumentOutOfRangeException>(() =>
                watcher.Agent.SetPassiveGuidance("patrol", "2", float.PositiveInfinity, t => null));
            Reject<ArgumentOutOfRangeException>(() =>
                watcher.Agent.SetPassiveGuidance("patrol", "2", -1, t => null));
            Reject<InvalidOperationException>(() =>
                new KLEPAgent(new KLEPNeuron("legacy"), new KLEPAgentConfiguration())
                    .SetPassiveGuidance("patrol", "1", 1, t => null));
        }
    }
}
