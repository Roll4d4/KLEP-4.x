using System;

namespace Roll4d4.Klep.Discovery
{
    public enum KLEPFragmentSearch { ExactTrace, Independent, Genetic, Learned }
    public enum KLEPSearchRecall { TraceShape, Pooled, None, SuccessOnly, Adaptive, Heat, HeatWithSourceAging, HeatWithSourceReview }
    public enum KLEPProposalSource { None, Sample, Mutation, Crossover }

    /// <summary>Optional construction experiment. Limits cover the whole inquiry,
    /// including rebuilding after failed validation. No learner opens a device
    /// during construction. Probe, verification and live budgets are separate.</summary>
    public sealed class KLEPSearchLimits
    {
        public KLEPFragmentSearch Strategy { get; }
        public int Seed { get; }
        public int Instructions { get; }
        public int Calls { get; }
        public KLEPSearchRecall Recall { get; }
        internal bool AgesSources => Recall==KLEPSearchRecall.HeatWithSourceAging || Recall==KLEPSearchRecall.HeatWithSourceReview;
        internal bool UsesHeat => Recall==KLEPSearchRecall.Heat || AgesSources;
        internal bool UsesAdaptiveRecall => UsesHeat || Recall==KLEPSearchRecall.Adaptive;

        public KLEPSearchLimits(KLEPFragmentSearch strategy, int seed = 17,
            int instructions = 90000, int calls = 8192, KLEPSearchRecall recall = KLEPSearchRecall.TraceShape)
        {
            if (!Enum.IsDefined(typeof(KLEPFragmentSearch), strategy))
                throw new ArgumentOutOfRangeException(nameof(strategy));
            if (instructions < 1 || instructions > 1000000) throw new ArgumentOutOfRangeException(nameof(instructions));
            if (calls < 1 || calls > 100000) throw new ArgumentOutOfRangeException(nameof(calls));
            if (!Enum.IsDefined(typeof(KLEPSearchRecall), recall)) throw new ArgumentOutOfRangeException(nameof(recall));
            Recall = recall;
            Strategy = strategy;
            Seed = seed;
            Instructions = instructions;
            Calls = calls;
        }
    }

    public sealed class KLEPSearchWork
    {
        public KLEPSearchLimits Limits { get; }
        public int Instructions { get; private set; }
        public int Calls { get; private set; }
        public int Candidates { get; internal set; }
        /// <summary>Origin of the latest complete model fit before optional shrinking.
        /// A sample may win even in a late generation of genetic search.</summary>
        public KLEPProposalSource LastDraftSource { get; internal set; }
        public int Generations { get; internal set; }
        public int Crossovers { get; internal set; }
        public int ChallengeFailures { get; internal set; }
        public int Mutations { get; internal set; }
        public int Cases { get; internal set; }
        public int BestMatches { get; internal set; }
        public bool Spent => Instructions >= Limits.Instructions || Calls >= Limits.Calls;

        internal KLEPSearchWork(KLEPSearchLimits limits) => Limits = limits;
        internal bool Charge(KLEPChunk op)
        {
            if (Spent) return false;
            Instructions++;
            if (op == KLEPChunk.Invoke) Calls++;
            return true;
        }
    }
}
