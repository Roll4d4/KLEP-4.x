using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Discovery
{
    public sealed class KLEPSearchQuote
    {
        public int Attempts { get; private set; }
        public int Successes { get; private set; }
        public double TotalCost { get; private set; }
        public double MeanCost => Attempts==0 ? 0 : TotalCost/Attempts;
        public double Weight { get; private set; }
        public double WeightedSuccesses { get; private set; }
        public double WeightedCost { get; private set; }
        // One optimistic free success per method. A trial costs one
        // opportunity plus the budget fractions it actually spent.
        internal bool IgnoreCost { get; set; }
        public float ChangeRate { get; internal set; }
        /// <summary>Residual pressure from the other method's unresolved work here.</summary>
        public float Heat { get; internal set; }
        public float HeatMultiplier { get; internal set; } = 1f;
        /// <summary>Fraction of prior miss weight set aside for this comparison alone.</summary>
        public float Inference { get; internal set; }
        private double originalWeight, originalCost;
        public float RelevanceWithoutSighting => (float)((1+WeightedSuccesses)/
            (1+originalWeight+(IgnoreCost ? 0 : originalCost)))*HeatMultiplier;
        public float BaseRelevance => (float)((1+WeightedSuccesses)/(1+Weight+(IgnoreCost ? 0 : WeightedCost)));
        public float Relevance => BaseRelevance*HeatMultiplier;
        /// <summary>Relevance sent to the Agent after any source review.</summary>
        public float DecisionRelevance => ReviewedRelevance ?? Relevance;
        internal float? ReviewedRelevance { get; set; }

        internal void Add(bool success, double cost, double weight)
        {
            Attempts++;
            TotalCost+=cost;
            originalWeight+=weight;
            originalCost+=weight*cost;
            if (!success) weight*=1f-Inference;
            Weight+=weight;
            WeightedCost+=weight*cost;
            if (!success) return;
            Successes++;
            WeightedSuccesses+=weight;
        }
    }

    /// <summary>Compare two estimates of a demonstration's usefulness.
    /// Score them only against the observer's own later tests of that method.</summary>
    public sealed class KLEPSearchReview
    {
        public float NamedRelevance { get; }
        /// <summary>Identity alone reverses the strict ordering of method relevance.</summary>
        public bool Blocked { get; }
        public int Comparisons { get; private set; }
        public double NamedError { get; private set; }
        public double AnonymousError { get; private set; }
        public float AnonymousWeight => Comparisons==0 ? 0 : (float)(NamedError/(NamedError+AnonymousError));

        internal KLEPSearchReview(float named,float other,float anonymous)
        {
            NamedRelevance=named;
            Blocked=named<other && other<anonymous;
        }

        internal void Compare(float named,float anonymous,bool success)
        {
            if (named==anonymous) return;
            double outcome=success ? 1 : 0;
            NamedError+=(outcome-named)*(outcome-named);
            AnonymousError+=(outcome-anonymous)*(outcome-anonymous);
            Comparisons++;
        }
    }

    /// <summary>Freeze at the first construction choice. Settle once on
    /// live confirmation or terminal failure.</summary>
    public sealed class KLEPSearchChoice
    {
        public KLEPSearchQuote Trace { get; } = new KLEPSearchQuote();
        public KLEPSearchQuote Genetic { get; } = new KLEPSearchQuote();
        public string Context { get; }
        public string TraceId { get; }
        public string GeneticId { get; }
        /// <summary>Visible successful method matching this inquiry, if any.</summary>
        public KLEPFragmentSearch? ObservedMethod { get; internal set; }
        /// <summary>Identifiable demonstrator on this matched observation, if any.</summary>
        public string ObservedSource { get; internal set; }
        /// <summary>Previous personal tests of this individual's examples on
        /// this pattern and method, counted before making the current choice.</summary>
        public int SourceTrials { get; internal set; }
        public int SourceWins { get; internal set; }
        public double SourceWeight { get; internal set; }
        public double WeightedSourceWins { get; internal set; }
        /// <summary>Fraction of comparable pairs that changed outcome, with
        /// one stable pair as a prior. Each pair belongs to one demonstrator.</summary>
        public float SourceChangeRate { get; internal set; }
        /// <summary>Relevance of the observed method if only the source's
        /// identity were withheld, with all other experience held fixed.</summary>
        public float? AnonymousRelevance { get; internal set; }
        public KLEPSearchReview Review { get; internal set; }
        public float PooledInference => SupportingRepeats/(1f+RepeatExamples);
        internal string SourceKey { get; set; }
        public int RepeatExamples { get; internal set; }
        public int SupportingRepeats { get; internal set; }
        public KLEPFragmentSearch? Selected { get; internal set; }
        public bool? Success { get; private set; }
        public int ExtraDeviceCalls { get; private set; }
        public double Cost { get; private set; }
        internal int InitialCalls { get; }
        internal string Key { get; }

        internal KLEPSearchChoice(string key,string context,string traceId,string geneticId,int initial)
        {
            Key=key;
            Context=context;
            TraceId=traceId;
            GeneticId=geneticId;
            InitialCalls=initial;
        }

        internal void Finish(bool success,KLEPSearchWork work,int deviceCalls,int probeLimit)
        {
            ExtraDeviceCalls=deviceCalls-InitialCalls;
            Cost=Math.Max((double)work.Instructions/work.Limits.Instructions,(double)work.Calls/work.Limits.Calls)
                + (double)ExtraDeviceCalls/probeLimit;
            Success=success;
        }
    }

    internal sealed class KLEPSearchHistory
    {
        private const int Capacity=64;
        private const double Retention=.85;
        private readonly List<(string key,bool genetic,bool success,double cost,string source,
            (float named,float anonymous)? forecasts)> history =
            new List<(string,bool,bool,double,string,(float,float)?)>();
        internal int Count => history.Count;
        internal bool HasSources => history.Any(item=>item.source!=null);
        internal bool HasReviews => history.Any(item=>item.forecasts.HasValue);

        private static string Digest(string value)
        {
            using var hash=SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(value)));
        }

        // At each step group equal values by type and count changed fields.
        // Names, literals and example order stay outside the comparison.
        private static string Shape(KLEPProgramRun example)
        {
            var steps=new List<string>();
            KLEPKeyPayload previous=null;
            foreach (var state in example.States)
            {
                var groups=state.Fields.GroupBy(f=>f.Value)
                    .Select(g=>FormattableString.Invariant($"{(int)g.Key.Kind}x{g.Count()}"))
                    .OrderBy(s=>s,StringComparer.Ordinal);
                int changed=previous==null ? 0 : state.Fields.Count(f=>
                    !previous.TryGetValue(f.Name,out var old) || !old.Equals(f.Value));
                steps.Add(changed.ToString(CultureInfo.InvariantCulture)+"|"+string.Join(",",groups));
                previous=state;
            }
            return string.Join("/",steps);
        }

        internal KLEPSearchChoice Quote(KLEPMemory memory,IReadOnlyList<KLEPProgramRun> examples,KLEPSearchLimits limits,
            string traceId,string geneticId,int initial,string observedKey,KLEPFragmentSearch? observedMethod,
            string source)
        {
            var recall=limits.Recall;
            bool adaptive=limits.UsesAdaptiveRecall;
            bool useShape=adaptive || recall==KLEPSearchRecall.TraceShape || recall==KLEPSearchRecall.SuccessOnly;
            string pattern=useShape ?
                string.Join(";",examples.Select(Shape).OrderBy(x=>x,StringComparer.Ordinal)) : recall.ToString();
            string raw=FormattableString.Invariant($"1/{limits.Instructions}/{limits.Calls}/{pattern}");
            string key=Digest(raw);
            var choice=new KLEPSearchChoice(key,useShape ?
                key.Substring(0,8) : recall.ToString(),traceId,geneticId,initial);
            if (recall==KLEPSearchRecall.None) return choice;
            if (adaptive)
            {
                if (observedKey==key)
                {
                    choice.ObservedMethod=observedMethod;
                    choice.ObservedSource=source;
                    if (source!=null) choice.SourceKey=Digest(source);
                }
                RecallOutcomes(memory,choice,limits);
                return choice;
            }
            choice.Trace.IgnoreCost=choice.Genetic.IgnoreCost=recall==KLEPSearchRecall.SuccessOnly;
            double weight=1;
            for (int i=history.Count-1;i>=0;i--)
            {
                var item=history[i];
                if (item.key!=key) continue;
                (item.genetic ? choice.Genetic : choice.Trace).Add(item.success,item.cost,weight);
                weight*=Retention;
            }
            return choice;
        }

        // Rebuild from the same personal receipts after a reload. Repeated
        // scoring, probes, corrections and elapsed frames never heat a method.
        private void RecallOutcomes(KLEPMemory memory,KLEPSearchChoice choice,KLEPSearchLimits limits)
        {
            var trace=new KLEPInquiryEvidence();
            var genetic=new KLEPInquiryEvidence();
            int revision=0, pairs=0, changes=0;
            var last=choice.SourceKey==null ? null : new Dictionary<string,bool>(StringComparer.Ordinal);
            bool traceWon=false, geneticWon=false;
            foreach (var item in history)
            {
                choice.Trace.Heat=memory.Cool(choice.Trace.Heat,1);
                choice.Genetic.Heat=memory.Cool(choice.Genetic.Heat,1);
                if (item.key!=choice.Key) continue;
                // Alternating different people is not evidence that a person's
                // results have changed. Pool only within-person comparisons.
                if (last!=null && item.source!=null &&
                    item.genetic==(choice.ObservedMethod==KLEPFragmentSearch.Genetic))
                {
                    if (last.TryGetValue(item.source,out bool previous))
                    {
                        pairs++;
                        if (previous!=item.success) changes++;
                    }
                    last[item.source]=item.success;
                }
                // Count each personal success with a subsequent attempt of
                // that same method on this pattern once. Pool the pairs to
                // estimate how often a success here carries over to a new device.
                if (item.genetic ? geneticWon : traceWon)
                {
                    choice.RepeatExamples++;
                    if (item.success) choice.SupportingRepeats++;
                }
                if (item.genetic) geneticWon=item.success;
                else traceWon=item.success;
                // Only a paid result can establish a change in this engine.
                (item.genetic ? genetic : trace).Observe(revision++,item.success);
                if (item.success) continue;
                var other=item.genetic ? choice.Trace : choice.Genetic;
                other.Heat=MemoryCluster.Warm(other.Heat,false);
            }
            choice.Trace.ChangeRate=trace.Rate;
            choice.Genetic.ChangeRate=genetic.Rate;
            if (limits.UsesHeat)
            {
                choice.Trace.HeatMultiplier=KLEPInquiryPortfolio.HeatMultiplier(choice.Trace.Heat);
                choice.Genetic.HeatMultiplier=KLEPInquiryPortfolio.HeatMultiplier(choice.Genetic.Heat);
            }
            KLEPSearchQuote anonymous=null;
            bool seenGenetic=choice.ObservedMethod==KLEPFragmentSearch.Genetic;
            if (choice.ObservedMethod.HasValue)
            {
                var observed=seenGenetic ? choice.Genetic : choice.Trace;
                choice.SourceChangeRate=changes/(1f+pairs);
                if (choice.SourceKey!=null)
                    RecallSource(choice,seenGenetic,limits.AgesSources);
                // Every stranger starts with the same one-trial prior.
                observed.Inference=choice.SourceWeight==choice.SourceTrials
                    ? (choice.PooledInference+choice.SourceWins)/(1f+choice.SourceTrials)
                    : (float)((choice.PooledInference+choice.WeightedSourceWins)/(1+choice.SourceWeight));
                anonymous=new KLEPSearchQuote { Inference=choice.PooledInference, HeatMultiplier=observed.HeatMultiplier };
            }
            int age=0;
            for (int i=history.Count-1;i>=0;i--)
            {
                var item=history[i];
                if (item.key!=choice.Key) continue;
                var evidence=item.genetic ? genetic : trace;
                var quote=item.genetic ? choice.Genetic : choice.Trace;
                float weight=evidence.Retention(age++);
                quote.Add(item.success,item.cost,weight);
                if (item.genetic==seenGenetic) anonymous?.Add(item.success,item.cost,weight);
            }
            choice.AnonymousRelevance=anonymous?.Relevance;
            if (limits.Recall==KLEPSearchRecall.HeatWithSourceReview && choice.SourceKey!=null && anonymous!=null)
            {
                var observed=seenGenetic ? choice.Genetic : choice.Trace;
                var other=seenGenetic ? choice.Trace : choice.Genetic;
                var review=new KLEPSearchReview(observed.Relevance,other.Relevance,anonymous.Relevance);
                choice.Review=review;
                // Judge the usefulness of relying on identity across people.
                // Only forecasts frozen before comparable paid tests qualify.
                foreach (var item in history)
                    if (item.key==choice.Key && item.genetic==seenGenetic && item.forecasts is { } prior)
                        review.Compare(prior.named,prior.anonymous,item.success);
                if (review.Blocked)
                    observed.ReviewedRelevance=observed.Relevance+
                        review.AnonymousWeight*(anonymous.Relevance-observed.Relevance);
            }
        }

        private void RecallSource(KLEPSearchChoice choice,bool genetic,bool ageResults)
        {
            int age=0;
            for (int i=history.Count-1;i>=0;i--)
            {
                var item=history[i];
                if (item.key!=choice.Key) continue;
                if (item.source==choice.SourceKey && item.genetic==genetic)
                {
                    double weight=ageResults ? Math.Pow(1.0-choice.SourceChangeRate,age) : 1;
                    choice.SourceTrials++;
                    choice.SourceWeight+=weight;
                    if (item.success)
                    {
                        choice.SourceWins++;
                        choice.WeightedSourceWins+=weight;
                    }
                }
                // Age is measured in completed comparable searches, including
                // alternatives. An untested example contributes no outcome.
                age++;
            }
        }

        internal void Record(KLEPSearchChoice choice)
        {
            if (history.Count==Capacity) history.RemoveAt(0);
            // Choosing an alternative leaves the demonstration untested.
            string source=choice.Selected==choice.ObservedMethod ? choice.SourceKey : null;
            bool genetic=choice.Selected==KLEPFragmentSearch.Genetic;
            (float,float)? forecasts=null;
            if (source!=null && choice.Review!=null)
                forecasts=((genetic ? choice.Genetic : choice.Trace).Inference,choice.PooledInference);
            history.Add((choice.Key,genetic,choice.Success.Value,choice.Cost,source,forecasts));
        }

        internal void Write(BinaryWriter w)
        {
            bool sources=HasSources, reviews=HasReviews;
            w.Write(Count);
            foreach (var item in history)
            {
                w.Write(Convert.FromBase64String(item.key));
                w.Write(item.genetic);
                w.Write(item.success);
                w.Write(item.cost);
                if (!sources) continue;
                w.Write(item.source!=null);
                if (item.source==null) continue;
                w.Write(Convert.FromBase64String(item.source));
                if (!reviews) continue;
                w.Write(item.forecasts.HasValue);
                if (item.forecasts is { } prior)
                {
                    w.Write(prior.named);
                    w.Write(prior.anonymous);
                }
            }
        }

        internal void Read(BinaryReader r,long tick,bool sources,bool reviews)
        {
            int count=r.ReadInt32();
            if (Count!=0 || count<1 || count>Capacity || count>tick)
                throw new InvalidDataException("Invalid search history size.");
            for (int i=0;i<count;i++)
            {
                var key=r.ReadBytes(32);
                bool genetic=MemoryCodec.ReadFlag(r), success=MemoryCodec.ReadFlag(r);
                double cost=r.ReadDouble();
                // Five calls per probe, three verification rounds and one live use.
                if (key.Length!=32 || !(cost>0 && cost<=8))
                    throw new InvalidDataException("Invalid search receipt.");
                string source=null;
                (float,float)? forecasts=null;
                if (sources && MemoryCodec.ReadFlag(r))
                {
                    var digest=r.ReadBytes(32);
                    if (digest.Length!=32) throw new InvalidDataException("Incomplete search source.");
                    source=Convert.ToBase64String(digest);
                    if (reviews && MemoryCodec.ReadFlag(r))
                    {
                        float named=r.ReadSingle(), anonymous=r.ReadSingle();
                        if (!(named>=0 && named<=1 && anonymous>=0 && anonymous<=1))
                            throw new InvalidDataException("Invalid search forecasts.");
                        forecasts=(named,anonymous);
                    }
                }
                history.Add((Convert.ToBase64String(key),genetic,success,cost,source,forecasts));
            }
            if (sources && !HasSources) throw new InvalidDataException("Missing search sources.");
            if (reviews && !HasReviews) throw new InvalidDataException("Missing search forecasts.");
        }
    }
}
