using System;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>Installs two competing Executables on an exploration-enabled character.
    /// The selected intent authorizes one ordinary measurement by the caller.</summary>
    public sealed class KLEPInquiryChoice
    {
        private const string Act = "inquiry.act", Study = "inquiry.investigate";
        private static readonly KLEPKeyDefinition Menu =
            new KLEPKeyDefinition(new KLEPKeyId("inquiry.menu"), "Pending request");
        private readonly KLEPCharacter person;
        private KLEPRelevanceInquiry.Opportunity offer;

        private sealed class Intent : KLEPExecutableBase
        {
            private readonly KLEPInquiryChoice owner;

            internal Intent(KLEPInquiryChoice owner, string id)
                : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
                    executionLocks: new[] { new KLEPLock(id + ".ready", "Request",
                        new KLEPKeyPresent(Menu.Id.Value)) }, baseAttractiveness: 1f))
            {
                this.owner = owner;
            }

            private protected override KLEPExecutableScoreEvaluation ComposeScore(
                KLEPKeySnapshot snapshot, KLEPExecutableScoreEvaluation authoredScore) =>
                StableId == Study && owner.offer != null
                    ? authoredScore.WithContribution(KLEPExecutableScoreComponentKind.ExpectedBenefit,
                        "inquiry.price", -owner.offer.Price, "Extra measurement cost / potential savings")
                    : authoredScore;

            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
                KLEPExecutableTickStatus.Succeeded;
        }

        public KLEPInquiryChoice(KLEPCharacter person)
        {
            this.person = person ?? throw new ArgumentNullException(nameof(person));
            if (person.Exploration == null) throw new ArgumentException("Enable exploration for inquiry.");
            person.Exploration.RegisterEstimator("inquiry", Estimate);
            person.Neuron.RegisterExecutable(new Intent(this, Act));
            person.Neuron.RegisterExecutable(new Intent(this, Study));
        }

        private KLEPExploration.Estimate? Estimate(string id)
        {
            if (offer == null || (id != Act && id != Study)) return null;
            return new KLEPExploration.Estimate(offer.Uncertainty,
                id == Act ? offer.ActReduction : offer.StudyReduction,
                id == Act ? "Learn from the request" : offer.Reason);
        }

        public sealed class Result
        {
            public bool Investigate { get; }
            public float ActScore { get; }
            public float StudyScore { get; }
            public float ActGain { get; }
            public float StudyGain { get; }
            public float Pressure { get; }

            internal Result(bool investigate, float pressure, KLEPExecutableScoreEvaluation act,
                KLEPExecutableScoreEvaluation study)
            {
                Investigate = investigate;
                Pressure = pressure;
                ActScore = act.Total;
                StudyScore = study.Total;
                ActGain = Gain(act);
                StudyGain = Gain(study);
            }

            private static float Gain(KLEPExecutableScoreEvaluation score) => score.Components
                .Where(c => c.Kind == KLEPExecutableScoreComponentKind.UncertaintyReduction).Sum(c => c.Value);
        }

        /// <summary>Consume a decision tick with only the two inquiry intents eligible.</summary>
        public Result Choose(KLEPRelevanceInquiry.Opportunity opportunity)
        {
            offer = opportunity ?? throw new ArgumentNullException(nameof(opportunity));
            try
            {
                person.Neuron.AddKey(Menu, offer.Trip);
                var choice = person.Tick().Decision;
                var options = choice.Candidates.Where(c => c.IsEligible).ToArray();
                if (options.Length != 2 || (choice.SelectedExecutableId != Act && choice.SelectedExecutableId != Study))
                    throw new InvalidOperationException("Inquiry requires its own decision tick.");
                float pressure = person.Desires.CurrentSnapshot.Desires
                    .Single(d => d.DesireStableId == person.Exploration.EvaluatorId).Pressure;
                return new Result(choice.SelectedExecutableId == Study, pressure,
                    options.Single(c => c.StableId == Act).ScoreEvaluation,
                    options.Single(c => c.StableId == Study).ScoreEvaluation);
            }
            finally { offer = null; }
        }
    }
}
