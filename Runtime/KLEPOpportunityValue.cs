using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    public readonly struct KLEPInspectionValue
    {
        public double Immediate { get; }
        public double Future { get; }
        public double Gross => Immediate + Future;
        public double Net { get; }

        internal KLEPInspectionValue(double immediate, double future, double cost)
        {
            Immediate = immediate;
            Future = future;
            Net = immediate + future - cost;
        }
    }

    public readonly struct KLEPReceiptValue
    {
        public double Immediate { get; }
        public double AfterSuccess { get; }
        public double AfterFailure { get; }
        public double Adaptive { get; }
        public double Fixed { get; }
        public double Premium => Math.Max(0, Adaptive - Fixed);
        public double Gross => Immediate + Premium;

        internal KLEPReceiptValue(double p, double match, double gain, double alternative)
        {
            Immediate = p * gain;
            AfterSuccess = match * gain;
            AfterFailure = (1 - match) * gain;
            // Price both policies on the same later distribution. With no
            // change of action, the receipt has exactly zero decision value.
            Fixed = Math.Max(alternative, p * AfterSuccess + (1 - p) * AfterFailure);
            Adaptive = alternative <= Math.Min(AfterSuccess, AfterFailure) ||
                       alternative >= Math.Max(AfterSuccess, AfterFailure) ? Fixed :
                p * Math.Max(alternative, AfterSuccess) + (1 - p) * Math.Max(alternative, AfterFailure);
        }
    }

    public sealed class KLEPRepeatability
    {
        public int Pairs { get; }
        public int? SplitAfter { get; }
        public int Support { get; }
        public int Matches { get; }
        public double? Probability { get; }

        internal KLEPRepeatability(int pairs, int? split, int support, int matches, int minimum)
        {
            Pairs = pairs;
            SplitAfter = split;
            Support = support;
            Matches = matches;
            if (support >= minimum) Probability = (double)matches / support;
        }
    }

    public enum KLEPOpportunityStatus
    {
        Missing, NoContrast, Uncovered, Conflict, Thin, Supported
    }

    public sealed class KLEPOutputValue
    {
        public KLEPOpportunityStatus Status { get; }
        public int Outputs { get; }
        public int Responses { get; }
        public IReadOnlyList<(MemoryEpisode Producer, MemoryEpisode Response, double Value)> Evidence { get; }
        public double Adaptive { get; }
        public double Fixed { get; }
        public double Premium => Math.Max(0, Adaptive - Fixed);

        internal KLEPOutputValue(KLEPOpportunityStatus status, int outputs, int responses,
            List<(MemoryEpisode, MemoryEpisode, double)> evidence, double adaptive, double fixedValue)
        {
            Status = status;
            Outputs = outputs;
            Responses = responses;
            Evidence = evidence.AsReadOnly();
            Adaptive = adaptive;
            Fixed = fixedValue;
        }

        /// <summary>Only the extra return from adapting. Unsupported estimates abstain.</summary>
        public KLEPActionValue AsActionValue() => Status == KLEPOpportunityStatus.Supported
            ? new KLEPActionValue((float)Premium, FormattableString.Invariant(
                $"From {Evidence.Count} retained pairs across {Outputs} outputs and {Responses} responses, estimated {Adaptive:G6} adaptive versus {Fixed:G6} fixed."))
            : null;
    }

    /// <summary>Optional estimates in host score units. No mutation, reward, selection or Lock changes.</summary>
    public static class KLEPOpportunityValue
    {
        /// <summary>Only a successful attempt opens further uses. Each use costs the same as today's attempt.</summary>
        public static KLEPInspectionValue Inspection(double successProbability, double repeatProbability,
            double gainOnSuccess, double attemptCost, double futureUses = 1)
        {
            Probability(successProbability, nameof(successProbability));
            Probability(repeatProbability, nameof(repeatProbability));
            Nonnegative(gainOnSuccess, nameof(gainOnSuccess));
            Nonnegative(attemptCost, nameof(attemptCost));
            Nonnegative(futureUses, nameof(futureUses));
            double margin = Math.Max(0, repeatProbability * gainOnSuccess - attemptCost);
            var result = new KLEPInspectionValue(successProbability * gainOnSuccess,
                successProbability * futureUses * margin, attemptCost);
            Finite(result.Gross);
            return result;
        }

        /// <summary>One later opportunity. Both success and failure are informative under the
        /// symmetric match model. Both policies face the same later opportunities.</summary>
        public static KLEPReceiptValue Receipt(double successProbability, double matchProbability,
            double gainOnSuccess, double laterAlternative)
        {
            Probability(successProbability, nameof(successProbability));
            Probability(matchProbability, nameof(matchProbability));
            Nonnegative(gainOnSuccess, nameof(gainOnSuccess));
            Nonnegative(laterAlternative, nameof(laterAlternative));
            var result = new KLEPReceiptValue(successProbability, matchProbability, gainOnSuccess, laterAlternative);
            Finite(result.Gross);
            return result;
        }

        /// <summary>Fit a single change in agreement with elapsed time within one visible context.
        /// The projection returns null for unrelated calls, or the public interval for a completed pair.
        /// Default labels use executable status. For delayed consequences, decode the actual receipt
        /// and return null for unknown results.</summary>
        public static KLEPRepeatability Repeatability(KLEPMemory memory, string action, int elapsed,
            Func<MemoryEpisode, MemoryEpisode, int?> interval, int minimumSupport,
            Func<MemoryEpisode, bool?> outcome = null)
        {
            if (elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
            if (minimumSupport < 1) throw new ArgumentOutOfRangeException(nameof(minimumSupport));
            if (interval == null) throw new ArgumentNullException(nameof(interval));
            var pairs = new List<(int Days, bool Match)>();
            foreach (var (first, next) in Consecutive(memory, action))
            {
                if (next.Action != action) continue;
                int? days = interval(first, next);
                if (!days.HasValue) continue;
                if (days.Value < 0) throw new ArgumentOutOfRangeException(nameof(interval));
                if (outcome == null) pairs.Add((days.Value, first.State == next.State));
                else if (outcome(first) is bool a && outcome(next) is bool b)
                    pairs.Add((days.Value, a == b));
            }

            // Residual sum of squares about the observed match rate. Prefer no split
            // on ties, then the earliest cut. Never separate equal intervals.
            static double Error(int n, int same) => n == 0 ? 0 : (double)same * (n - same) / n;
            int total = pairs.Count, hits = pairs.Count(p => p.Match);
            double best = Error(total, hits);
            int early = 0, matched = 0, support = total, matches = hits;
            int? split = null;
            foreach (var group in pairs.GroupBy(p => p.Days).OrderBy(g => g.Key))
            {
                early += group.Count();
                matched += group.Count(p => p.Match);
                if (early < minimumSupport || total - early < minimumSupport) continue;
                double error = Error(early, matched) + Error(total - early, hits - matched);
                if (error >= best - 1e-9) continue;
                best = error;
                split = group.Key;
                support = elapsed <= group.Key ? early : total - early;
                matches = elapsed <= group.Key ? matched : hits - matched;
            }
            return new KLEPRepeatability(total, split, support, matches, minimumSupport);
        }

        /// <summary>Compare choosing a response after seeing an output with committing to one
        /// response. Infer both sets from this individual's completed work in the recent ring.</summary>
        public static KLEPOutputValue FromMemory(KLEPMemory memory, string producer,
            Func<MemoryEpisode, double> value, int minimumBestSupport)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (minimumBestSupport < 1) throw new ArgumentOutOfRangeException(nameof(minimumBestSupport));
            var evidence = new List<(MemoryEpisode Producer, MemoryEpisode Response, double Value)>();
            foreach (var (first, next) in Consecutive(memory, producer))
            {
                if (first.State != KLEPExecutableState.Succeeded || first.Outputs.Count != 1 ||
                    next.Action == producer || next.Inputs.Facts.Count != 1) continue;
                var output = first.Outputs[0];
                var fact = next.Inputs.Facts[0];
                if (output.Kind == KLEPExecutableOutputKind.Remove || output.Scope != KLEPKeyScope.Local ||
                    fact.KeyId != output.KeyId || fact.Scope != output.Scope ||
                    fact.SourceId != producer || fact.IssuedTick != first.Tick) continue;
                var payload = (output.Target?.Payload ?? output.Definition.DefaultPayload).Merge(output.Payload);
                if (payload.Count != fact.Payload.Count || payload.Fields.Any(field =>
                    !fact.Payload.TryGetValue(field.Name, out var v) || !v.Equals(field.Value))) continue;
                evidence.Add((first, next, Finite(value(next))));
            }

            var actions = evidence.Select(pair => pair.Response.Action).Distinct(StringComparer.Ordinal).ToArray();
            var states = evidence.GroupBy(pair => pair.Response.Evidence).Select(group => new
            {
                Count = group.Count(),
                Cells = group.ToLookup(pair => pair.Response.Action, pair => pair.Value, StringComparer.Ordinal)
            }).ToArray();
            KLEPOutputValue Result(KLEPOpportunityStatus status, double adaptive = 0, double fixedValue = 0) =>
                new KLEPOutputValue(status, states.Length, actions.Length, evidence, adaptive, fixedValue);
            if (evidence.Count == 0) return Result(KLEPOpportunityStatus.Missing);
            if (states.Length < 2 || actions.Length < 2) return Result(KLEPOpportunityStatus.NoContrast);
            if (states.Any(s => s.Cells.Count != actions.Length)) return Result(KLEPOpportunityStatus.Uncovered);
            if (states.Any(s => s.Cells.Any(c => c.Any(x => x != c.First()))))
                return Result(KLEPOpportunityStatus.Conflict);

            double adaptive = 0;
            foreach (var state in states)
            {
                double best = state.Cells.Max(c => c.First());
                if (!state.Cells.Any(c => c.First() == best && c.Count() >= minimumBestSupport))
                    return Result(KLEPOpportunityStatus.Thin);
                adaptive += state.Count * best;
            }
            double fixedValue = actions.Max(action => states.Sum(s => s.Count * s.Cells[action].First()));
            return Result(KLEPOpportunityStatus.Supported,
                Finite(adaptive / evidence.Count), Finite(fixedValue / evidence.Count));
        }

        private static IEnumerable<(MemoryEpisode, MemoryEpisode)> Consecutive(KLEPMemory memory, string action)
        {
            if (memory == null) throw new ArgumentNullException(nameof(memory));
            if (string.IsNullOrWhiteSpace(action)) throw new ArgumentException("Missing action.", nameof(action));
            for (int age = memory.RecentCount - 1; age > 0; --age)
            {
                var first = memory.Recent(age);
                var next = memory.Recent(age - 1);
                if (first.Action == action && !string.IsNullOrEmpty(next.Action) &&
                    first.Tick + 1 == next.Tick && first.ObservedAt < next.Tick && next.ObservedAt <= memory.Tick &&
                    Settled(first) && Settled(next)) yield return (first, next);
            }
        }

        private static bool Settled(MemoryEpisode episode) =>
            episode.State == KLEPExecutableState.Succeeded || episode.State == KLEPExecutableState.Failed;

        private static double Finite(double x) => double.IsInfinity(x) || double.IsNaN(x)
            ? throw new ArgumentOutOfRangeException(nameof(x), "Expected a finite score.") : x;

        private static void Probability(double p, string name)
        {
            if (!(p >= 0 && p <= 1)) throw new ArgumentOutOfRangeException(name);
        }

        private static void Nonnegative(double x, string name)
        {
            if (!(x >= 0) || double.IsInfinity(x)) throw new ArgumentOutOfRangeException(name);
        }
    }
}
