using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // A candidate rule maps typed inputs to one output. None means missing evidence.
    public sealed class KLEPHypothesis
    {
        private readonly Func<Func<string, string>, string> describe;
        internal readonly Func<KLEPKeyPayload, KLEPKeyValue, KLEPKeyValue> Read;
        internal KLEPHypothesis(Func<Func<string, string>, string> describe,
            Func<KLEPKeyPayload, KLEPKeyValue, KLEPKeyValue> read)
        {
            this.describe = describe;
            Read = read;
        }
        public string Describe(Func<string, string> label = null) => describe(label ?? (id => id));
        public int Support { get; internal set; }
        public int Contradictions { get; internal set; }
        public KLEPKeyValue Predict(KLEPKeyPayload state, KLEPKeyValue argument = default) =>
            Read(state, argument);
    }

    // A null action denotes an observed relationship. A null output field denotes
    // the success condition of a primitive. An inconsistent history need not fit.
    public sealed class KLEPDiscoveryLaw
    {
        public string Action { get; }
        public string Field { get; }
        public IReadOnlyList<KLEPExperience> Examples { get; }
        public IReadOnlyList<KLEPHypothesis> Fits { get; }
        public KLEPHypothesis ClosestRejected { get; }
        public KLEPKeyValue Observed(KLEPExperience row) => Field == null
            ? KLEPKeyValue.FromBoolean(row.Succeeded)
            : row.After.TryGetValue(Field, out var v) ? v : default;

        internal KLEPDiscoveryLaw(string action, string field, KLEPExperience[] samples,
            IEnumerable<KLEPHypothesis> hypotheses)
        {
            Action = action;
            Field = field;
            Examples = Array.AsReadOnly(samples);
            var fits = new List<KLEPHypothesis>();
            foreach (var h in hypotheses)
            {
                foreach (var row in samples)
                {
                    var output = Observed(row);
                    if (output.Kind == KLEPKeyValueKind.None) continue;
                    var guess = h.Read(row.Before, row.Argument);
                    if (guess.Kind == KLEPKeyValueKind.None) continue;
                    if (output.Equals(guess)) h.Support++;
                    else h.Contradictions++;
                }
                if (h.Support > 0 && h.Contradictions == 0) fits.Add(h);
                if (h.Contradictions > 0 && (ClosestRejected == null ||
                    h.Contradictions < ClosestRejected.Contradictions)) ClosestRejected = h;
            }
            Fits = fits.AsReadOnly();
        }

        // Do not pick the first rule when equally supported explanations disagree.
        public KLEPKeyValue Predict(KLEPKeyPayload state, KLEPKeyValue argument = default)
        {
            if (Fits.Count == 0) return default;
            var value = Fits[0].Read(state, argument);
            for (int i = 1; i < Fits.Count; i++)
                if (!value.Equals(Fits[i].Read(state, argument))) return default;
            return value;
        }
    }

    // Experimental deterministic rule induction. Labels are only used for display.
    // Every primitive is fitted from individual attempts, including rejected ones.
    public sealed class KLEPDiscovery
    {
        public IReadOnlyList<KLEPDiscoveryLaw> Laws { get; }
        private readonly Dictionary<string, KLEPDiscoveryLaw[]> transitions =
            new Dictionary<string, KLEPDiscoveryLaw[]>();
        private readonly Dictionary<string, KLEPDiscoveryLaw> readings =
            new Dictionary<string, KLEPDiscoveryLaw>();

        private readonly Dictionary<string, KLEPKeyValueKind> argumentKinds =
            new Dictionary<string, KLEPKeyValueKind>();
        private readonly Dictionary<string, KLEPProperty> fields;

        public KLEPDiscovery(KLEPKeyManager manager, Func<string, string> argumentDomain = null)
            : this(manager, manager.Experiences, argumentDomain) { }

        internal KLEPDiscovery(KLEPKeyManager manager, IEnumerable<KLEPExperience> experiences,
            Func<string, string> argumentDomain = null)
        {
            fields = manager.Properties.ToDictionary(p => p.Field, StringComparer.Ordinal);
            var laws = new List<KLEPDiscoveryLaw>();
            foreach (var set in experiences.GroupBy(e => e.Action))
            {
                string action = set.Key;
                string domain = action == null ? null : argumentDomain?.Invoke(action);
                var attempts = set.ToArray();
                var success = attempts.Where(x => x.Succeeded).ToArray();
                var outputIds = success.SelectMany(x => x.After.Fields).Select(f => f.Name).Distinct();
                var effects = new List<KLEPDiscoveryLaw>();
                if (action != null)
                {
                    var kind = domain == null ? KLEPKeyValueKind.None :
                        fields.Values.FirstOrDefault(f => f.Domain == domain)?.Kind ??
                        throw new ArgumentException("Unknown action argument domain.", nameof(argumentDomain));
                    if (attempts.Any(x => x.Argument.Kind != kind))
                        throw new ArgumentException("Argument type conflicts with action history.", nameof(argumentDomain));
                    argumentKinds.Add(action, kind);
                    var guard = new KLEPDiscoveryLaw(action, null, attempts,
                        Candidates(fields, attempts, null, domain));
                    effects.Add(guard);
                    laws.Add(guard);
                }
                foreach (string id in outputIds)
                {
                    var rows = success.Where(x => x.After.TryGetValue(id, out _)).ToArray();
                    var law = new KLEPDiscoveryLaw(action, id, rows, Candidates(fields, rows, fields[id], domain));
                    laws.Add(law);
                    if (action == null) readings.Add(id, law);
                    else effects.Add(law);
                }
                if (action != null) transitions.Add(action, effects.ToArray());
            }
            Laws = laws.AsReadOnly();
        }

        public KLEPDiscoveryLaw Reading(string field) =>
            readings.TryGetValue(field, out var result) ? result : null;

        private static IEnumerable<KLEPHypothesis> Candidates(Dictionary<string, KLEPProperty> fields,
            KLEPExperience[] rows, KLEPProperty output, string argumentDomain)
        {
            // Only compare fields with an explicit common domain. Restrict arity to
            // keep the small grammar bounded as additional modules are installed.
            var inputs = rows[0].Before.Fields
                .Where(f => rows[0].Action != null || f.Name != output?.Field)
                .Where(f => rows.All(r => r.Before.TryGetValue(f.Name, out _)))
                .Select(f => fields[f.Name]).ToArray();
            if (inputs.Length > 6) throw new NotSupportedException("Discovery supports six inputs per observation.");
            var literals = new List<KLEPHypothesis>();
            var sources = new List<KLEPHypothesis>();
            bool boolean = output == null || output.Kind == KLEPKeyValueKind.Boolean;
            foreach (var p in inputs)
            {
                var variable = new KLEPHypothesis(label => label(p.Field),
                    (state, arg) => state.TryGetValue(p.Field, out var v) && v.Kind == p.Kind ? v : default);
                if (p.Kind == KLEPKeyValueKind.Boolean) literals.Add(variable);
                if (!boolean && p.Domain == output.Domain) sources.Add(variable);
            }
            if (!boolean && argumentDomain == output.Domain && rows.All(r => r.Argument.Kind == output.Kind))
                sources.Add(new KLEPHypothesis(label => "argument", (state, arg) =>
                    arg.Kind == output.Kind ? arg : default));

            for (int i = 0; i < inputs.Length; i++)
                for (int j = i + 1; j < inputs.Length; j++)
                {
                    var a = inputs[i];
                    var b = inputs[j];
                    if (a.Domain != b.Domain) continue;
                    literals.Add(new KLEPHypothesis(label => label(a.Field) + " = " + label(b.Field),
                        (state, arg) => state.TryGetValue(a.Field, out var x) && x.Kind == a.Kind &&
                            state.TryGetValue(b.Field, out var y) && y.Kind == b.Kind
                            ? KLEPKeyValue.FromBoolean(x.Equals(y)) : default));
                }

            if (!boolean)
            {
                foreach (var source in sources) yield return source;
                foreach (var condition in literals)
                    foreach (var yes in sources)
                        foreach (var no in sources)
                            if (yes != no)
                                yield return new KLEPHypothesis(label => $"if {condition.Describe(label)} then " +
                                    yes.Describe(label) + " else " + no.Describe(label), (state, arg) =>
                                    condition.Read(state, arg).TryGetBoolean(out bool hit) ?
                                    (hit ? yes : no).Read(state, arg) : default);
                yield break;
            }

            var terms = new List<KLEPHypothesis>();
            foreach (var literal in literals)
            {
                terms.Add(literal);
                terms.Add(new KLEPHypothesis(label => "not (" + literal.Describe(label) + ")",
                    (state, arg) => literal.Read(state, arg).TryGetBoolean(out bool b) ?
                        KLEPKeyValue.FromBoolean(!b) : default));
            }
            foreach (var term in terms) yield return term;
            foreach (bool b in new[] { false, true })
                yield return new KLEPHypothesis(label => b ? "true" : "false", (state, arg) => b);
            for (int i = 0; i < terms.Count; i++)
                for (int j = 0; j < i; j++)
                {
                    if (i / 2 == j / 2) continue;
                    var left = terms[j];
                    var right = terms[i];
                    foreach (bool and in new[] { false, true })
                        yield return new KLEPHypothesis(label => left.Describe(label) +
                            (and ? " AND " : " OR ") + right.Describe(label), (state, arg) =>
                            left.Read(state, arg).TryGetBoolean(out bool x) &&
                            right.Read(state, arg).TryGetBoolean(out bool y)
                                ? KLEPKeyValue.FromBoolean(and ? x && y : x || y) : default);
                }
        }

        // Predictions are immutable payloads. They cannot issue or replace a real Key.
        public KLEPKeyPayload Project(KLEPKeyPayload state, string action, KLEPKeyValue argument = default) =>
            Project(state, action, argument, out _);

        // A guard predicting denial closes an edge even if we have never seen it
        // succeed. Every other missing projection leaves the search unresolved.
        internal KLEPKeyPayload Project(KLEPKeyPayload state, string action, KLEPKeyValue argument, out bool incomplete)
        {
            incomplete = true;
            if (action == null || !transitions.TryGetValue(action, out var laws) ||
                argument.Kind != argumentKinds[action] ||
                state.Fields.Any(f => fields.TryGetValue(f.Name, out var p) && f.Value.Kind != p.Kind) ||
                !laws[0].Predict(state, argument).TryGetBoolean(out bool allowed)) return null;
            if (!allowed)
            {
                incomplete = false;
                return null;
            }
            if (laws.Length < 2) return null;
            var changes = new Dictionary<string, KLEPKeyValue>();
            for (int i = 1; i < laws.Length; i++)
            {
                var value = laws[i].Predict(state, argument);
                if (value.Kind != fields[laws[i].Field].Kind) return null;
                changes.Add(laws[i].Field, value);
            }
            incomplete = false;
            return state.Merge(new KLEPKeyPayload(changes));
        }
    }
}
