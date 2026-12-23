using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>Price competing experiments from one character's receipts.
    /// A measurement can succeed, discriminate, and eventually pay off independently.</summary>
    public sealed class KLEPInquiryPortfolio
    {
        internal static float HeatMultiplier(float heat)
        {
            float excess = Math.Max(0f, heat - 1f);
            return 1f + excess / (1f + excess);
        }

        private static readonly KLEPKeyDefinition Return = new KLEPKeyDefinition(
            new KLEPKeyId("inquiry.return"), "Later use of a measurement");
        private readonly KLEPCharacter owner;
        private readonly HashSet<string> known;
        private readonly Dictionary<string, Method> methods = new Dictionary<string, Method>();
        private string vocabulary;
        private SortedDictionary<string, KLEPInquiryAnalogy> savedModels;

        public KLEPInquiryPortfolio(KLEPCharacter owner, params string[] knownActions)
        {
            this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
            if (owner.Exploration == null) throw new ArgumentException("Enable exploration for inquiry.");
            known = new HashSet<string>(knownActions, StringComparer.Ordinal);
            owner.Exploration.RegisterEstimator("inquiry.portfolio", Estimate);
        }

        private KLEPExploration.Estimate? Estimate(string id)
        {
            if (known.Contains(id)) return new KLEPExploration.Estimate(0, 0, "Known work");
            if (methods.TryGetValue(id, out var method)) return method.Estimate;
            return null;
        }

        internal void RequireOwn(Method method)
        {
            if (method == null || !methods.TryGetValue(method.StableId, out var local) || local != method)
                throw new ArgumentException("Expected a method installed in this portfolio.", nameof(method));
        }

        /// <summary>Opt this character's methods and named analogies into SaveLearning.
        /// Use a versioned vocabulary for the meaning of subjects, observations and
        /// revisions. Configure the same methods and comparisons on the fresh factory.
        /// Settle pending tests before saving. Current Keys and quotes stay host-owned.</summary>
        public void EnableEvidencePersistence(string vocabulary,
            params (string id, KLEPInquiryAnalogy model)[] analogies)
        {
            if (owner.SavedInquiries != null)
                throw new InvalidOperationException("Evidence persistence is already configured.");
            if (string.IsNullOrWhiteSpace(vocabulary) || vocabulary.Length > 256)
                throw new ArgumentException("Supply a versioned vocabulary.", nameof(vocabulary));
            if (analogies == null) throw new ArgumentNullException(nameof(analogies));
            var groups = new SortedDictionary<string, KLEPInquiryAnalogy>(StringComparer.Ordinal);
            var distinct = new HashSet<KLEPInquiryAnalogy>();
            foreach (var (id, model) in analogies)
            {
                if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || model == null ||
                    !model.BelongsTo(this) || !distinct.Add(model) || !groups.TryAdd(id, model))
                    throw new ArgumentException("Use distinct IDs and local comparisons.", nameof(analogies));
            }
            this.vocabulary = vocabulary;
            savedModels = groups;
            owner.SavedInquiries = this;
        }

        private bool HasOpenTest => owner.Memory.PendingConsequences.Any(p => methods.ContainsKey(p.Action));

        internal void WriteLearning(BinaryWriter w)
        {
            if (HasOpenTest) throw new InvalidOperationException("Settle inquiry findings before saving evidence.");
            w.Write(vocabulary);
            w.Write(savedModels.Count);
            foreach (var group in savedModels)
            {
                w.Write(group.Key);
                group.Value.WriteLearning(w);
            }
            var ids = savedModels.ToDictionary(p => p.Value, p => p.Key);
            w.Write(methods.Count);
            foreach (var method in methods.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                w.Write(method.Key);
                method.Value.Evidence.WriteLearning(w, ids);
            }
        }

        internal void ReadLearning(BinaryReader r)
        {
            if (HasOpenTest || r.ReadString() != vocabulary || MemoryCodec.ReadCount(r) != savedModels.Count)
                throw new InvalidDataException("Inquiry vocabulary, open tests or comparison groups mismatch.");
            foreach (var group in savedModels)
            {
                if (r.ReadString() != group.Key) throw new InvalidDataException("Inquiry comparison mismatch.");
                group.Value.ReadLearning(r, methods);
            }
            if (MemoryCodec.ReadCount(r) != methods.Count)
                throw new InvalidDataException("Inquiry method count mismatch.");
            foreach (var method in methods.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (r.ReadString() != method.Key) throw new InvalidDataException("Inquiry method mismatch.");
                method.Value.Evidence.ReadLearning(r, savedModels);
            }
        }

        /// <summary>The caller stages the corresponding Lock and a fresh quote before each decision.</summary>
        public Method Install(KLEPExecutableDefinition definition, Action<KLEPExecutionContext> perform,
            int receiptLifetime)
        {
            var method = new Method(owner, definition, perform);
            if (known.Contains(method.StableId)) throw new ArgumentException("Already declared as known work.");
            if (receiptLifetime < 1) throw new ArgumentOutOfRangeException(nameof(receiptLifetime));
            owner.Neuron.RegisterExecutable(method);
            methods.Add(method.StableId, method);
            owner.RegisterDelayedConsequence(method.StableId, Return, receiptLifetime);
            return method;
        }

        public sealed class Method : KLEPExecutableBase
        {
            private readonly KLEPCharacter owner;
            private readonly Action<KLEPExecutionContext> perform;
            internal KLEPExploration.Estimate Estimate { get; private set; }
            public KLEPInquiryEvidence Evidence { get; } = new KLEPInquiryEvidence();
            public float Price { get; private set; }
            public float Yield { get; private set; }
            public float UnweightedYield { get; private set; }
            public float Value { get; private set; }
            public float Relevance => Estimate.Relevance;

            internal Method(KLEPCharacter owner, KLEPExecutableDefinition definition,
                Action<KLEPExecutionContext> perform) : base(definition)
            {
                this.owner = owner;
                this.perform = perform ?? throw new ArgumentNullException(nameof(perform));
            }

            // Ignore unsettled or expired receipts. A still-usable finding has
            // unknown lifetime returns. Rejection of a hypothesis is progress.
            public (int measured, int informative, int uses, double saved) History() =>
                Summarize(null, out _);

            private (int measured, int informative, int uses, double saved) Summarize(
                Func<MemoryEpisode, bool, float> yieldWeight, out float estimatedYield)
            {
                int measured = 0, informative = 0, uses = 0;
                float evidence = 1f, useful = 1f;
                double saved = 0;
                foreach (var episode in owner.Memory.CompletedEpisodes(StableId))
                foreach (var output in episode.Outputs)
                {
                    if (output.KeyId != Return.Id || !output.Payload.TryGetBoolean("progress", out bool progress) ||
                        !output.Payload.TryGetInteger("uses", out long applications) ||
                        !output.Payload.TryGetNumber("saved", out double credit)) continue;
                    float weight = yieldWeight?.Invoke(episode, progress) ?? 1f;
                    if (!(weight >= 0f && weight <= 1f)) throw new ArgumentOutOfRangeException(nameof(yieldWeight));
                    evidence += weight;
                    if (progress) useful += weight;
                    measured++;
                    if (progress) informative++;
                    uses += checked((int)applications);
                    saved += credit;
                }
                estimatedYield = useful / evidence;
                return (measured, informative, uses, saved);
            }

            // Cold methods receive one optimistic observation at the current
            // work spread. No traffic count or future schedule enters the estimate.
            public void Quote(float uncertainty, float reduction, float expense, float workSpread,
                bool learnYield = true, bool learnValue = true, float heat = 0f)
                => Quote(uncertainty, reduction, expense, workSpread, learnYield, learnValue, heat, null);

            /// <summary>Weight each settled reading's relevance to current yield in [0,1].
            /// The callback receives the original episode and whether it was informative.
            /// Historical results and earned value retain their full weight.</summary>
            public void Quote(float uncertainty, float reduction, float expense, float workSpread,
                bool learnYield, bool learnValue, float heat, Func<MemoryEpisode, bool, float> yieldWeight)
            {
                if (!(heat >= 0 && heat < float.PositiveInfinity)) throw new ArgumentOutOfRangeException(nameof(heat));
                if (!(expense > 0 && expense < float.PositiveInfinity && workSpread > 0 &&
                    workSpread < float.PositiveInfinity)) throw new ArgumentOutOfRangeException(nameof(expense));
                var h = Summarize(learnYield ? yieldWeight : null, out float estimate);
                UnweightedYield = (1f + h.informative) / (1f + h.measured);
                Yield = learnYield ? estimate : 1f;
                Value = learnValue ? (float)((workSpread + h.saved) / (1 + h.informative)) : workSpread;
                Price = expense / Value;
                // One ordinary encounter is neutral. Residual heat from
                // recurrence gives the learning opportunity more weight.
                // It supplies neither a successful test nor a saving.
                float relevance = HeatMultiplier(heat);
                Estimate = new KLEPExploration.Estimate(uncertainty, reduction * Yield,
                    FormattableString.Invariant($"Measured {h.measured}, informative {h.informative}, uses {h.uses}, credited {h.saved:R}, heat {heat:R}, yield {Yield:R}"),
                    relevance);
            }

            private protected override KLEPExecutableScoreEvaluation ComposeScore(
                KLEPKeySnapshot snapshot, KLEPExecutableScoreEvaluation authoredScore) =>
                authoredScore.WithContribution(KLEPExecutableScoreComponentKind.ExpectedBenefit,
                    "inquiry.price", -Price, "Cost relative to observed returns per useful finding");

            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
            {
                perform(context);
                return KLEPExecutableTickStatus.Succeeded;
            }
        }

        // A proof is a set of necessary observations. Sharing the credit once
        // across its contributors prevents each one claiming the whole saving.
        public sealed class Finding
        {
            internal readonly KLEPInquiryPortfolio Portfolio;
            internal readonly Guid Id;
            public bool Settled { get; internal set; }
            public long Tick { get; }
            public string MethodId { get; }
            public int Uses { get; internal set; }
            public double Saved { get; internal set; }

            internal Finding(KLEPInquiryPortfolio portfolio, Guid id, string method, long tick)
            {
                Portfolio = portfolio;
                Id = id;
                MethodId = method;
                Tick = tick;
            }
        }

        private long lastRecorded = -1;

        /// <summary>Call after a test. An inconclusive reading settles immediately.</summary>
        public Finding Record(bool informative) => RecordCore(informative, null);

        /// <summary>Also update the selected method's evidence at the observed
        /// revision. Repeated uses and later settlement never count as new tests.</summary>
        public Finding Record(bool informative, int revision) => RecordCore(informative, revision);

        private Finding RecordCore(bool informative, int? revision)
        {
            if (lastRecorded == owner.Memory.Tick)
                throw new InvalidOperationException("This measurement was already recorded.");
            var receipt = owner.Memory.PendingConsequences.Single(p =>
                p.IssuedAt == owner.Memory.Tick && methods.ContainsKey(p.Action));
            if (revision.HasValue) methods[receipt.Action].Evidence.Observe(revision.Value, informative);
            var finding = new Finding(this, receipt.Id, receipt.Action, receipt.IssuedAt);
            lastRecorded = owner.Memory.Tick;
            if (informative) return finding;
            Settle(finding, false);
            return null;
        }

        private void RequireOpen(Finding finding)
        {
            if (finding == null || finding.Portfolio != this || finding.Settled ||
                owner.Memory.FindPending(finding.Id) == null)
                throw new InvalidOperationException("Missing or expired investigation receipt.");
        }

        public void Credit(IReadOnlyList<Finding> proof, int workAvoided)
        {
            if (proof == null || proof.Count == 0 || proof.Distinct().Count() != proof.Count)
                throw new ArgumentException("Credit requires distinct contributing measurements.");
            if (workAvoided < 0) throw new ArgumentOutOfRangeException(nameof(workAvoided));
            foreach (var finding in proof) RequireOpen(finding);
            foreach (var finding in proof)
            {
                finding.Uses++;
                finding.Saved += (double)workAvoided / proof.Count;
            }
        }

        public void Retire(Finding finding) => Settle(finding, true);

        private void Settle(Finding finding, bool progress)
        {
            RequireOpen(finding);
            var result = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue>
                { ["progress"] = progress, ["uses"] = finding.Uses, ["saved"] = finding.Saved });
            if (!owner.TryResolveConsequence(finding.Id, result))
                throw new InvalidOperationException("Could not record the outcome of the investigation.");
            finding.Settled = true;
        }
    }
}
