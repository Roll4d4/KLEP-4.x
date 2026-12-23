using System;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>
    /// Bind one personal observation channel to a stable vocabulary. The result payload
    /// carries source (text), menu (bit mask, 0 when withheld) and winner (option index).
    /// Reserve this local Key for delayed receipts. Other fields are ignored.
    /// This reader has no access to another character or to unreceived answers.
    /// </summary>
    public sealed class KLEPChoiceObserver
    {
        private readonly string watch;
        private readonly KLEPKeyId receipt;
        private readonly KLEPChoiceModel prior;

        public KLEPChoiceObserver(int options, string action, KLEPKeyId observation)
        {
            if (string.IsNullOrWhiteSpace(action)) throw new ArgumentException("Specify a watch action.", nameof(action));
            if (string.IsNullOrWhiteSpace(observation.Value)) throw new ArgumentException("Specify a receipt Key.", nameof(observation));
            watch = action;
            receipt = observation;
            prior = new KLEPChoiceModel(options);
        }

        private static int Integer(KLEPKeyPayload data, string name, int limit)
        {
            if (!data.TryGetNumber(name, out double n) || !(n >= 0 && n < limit) || n != (int)n)
                throw new ArgumentException("Invalid observation field " + name);
            return (int)n;
        }

        /// <summary>
        /// Fit from the retained recent ring between decisions. Old receipts can leave the ring.
        /// Missing receipts or withheld menus give no constraint. Reject malformed evidence explicitly.
        /// A zero count means no strict order fits the evidence.
        /// </summary>
        public KLEPChoiceModel Fit(KLEPMemory memory, string source)
        {
            if (memory == null) throw new ArgumentNullException(nameof(memory));
            if (string.IsNullOrWhiteSpace(source)) throw new ArgumentException("Specify a public source.", nameof(source));
            var model = prior;
            for (int age = memory.RecentCount - 1; age >= 0; --age)
            {
                var e = memory.Recent(age);
                if (e.Action != watch || e.State != KLEPExecutableState.Succeeded ||
                    e.ObservedAt > memory.Tick) continue;
                for (int i = 0; i < e.Outputs.Count; ++i)
                {
                    var output = e.Outputs[i];
                    if (output.KeyId != receipt || output.Scope != KLEPKeyScope.Local) continue;
                    if (i != e.Outputs.Count - 1 || output.Kind != KLEPExecutableOutputKind.Add ||
                        output.SourceExecutableId != watch)
                        throw new ArgumentException("Expected one final watch receipt.", nameof(memory));
                    var p = output.Payload;
                    if (p == null || !p.TryGetText("source", out string who) ||
                        string.IsNullOrWhiteSpace(who))
                        throw new ArgumentException("Expected one identified observation.");
                    if (who != source) continue;
                    int menu = Integer(p, "menu", 1 << prior.Options);
                    int winner = Integer(p, "winner", prior.Options);
                    if (menu != 0) model = model.Observe(menu, winner);
                }
            }
            return model;
        }
    }
}
