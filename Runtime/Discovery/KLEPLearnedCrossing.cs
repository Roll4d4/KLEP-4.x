using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Discovery
{
    // An individual's evidence of a real crossing, independent of a particular
    // device instance. Host bindings and trial worlds never enter the save.
    public sealed class KLEPLearnedCrossing
    {
        public string Origin { get; }
        public string Landing { get; }
        public KLEPAssembledProgram Program { get; }
        public int LiveUses { get; }
        public int ConfirmedProjections { get; }
        internal int NextSample { get; }

        internal KLEPLearnedCrossing(string origin, string landing, KLEPAssembledProgram program,
            int liveUses, int confirmedProjections, int nextSample)
        {
            Origin = origin;
            Landing = landing;
            Program = program;
            LiveUses = liveUses;
            ConfirmedProjections = confirmedProjections;
            NextSample = nextSample;
        }
    }
}

namespace Roll4d4.Klep
{
    public sealed partial class KLEPCharacter
    {
        // The current gap learner has one crossing executable ID per origin.
        private readonly Dictionary<string, KLEPLearnedCrossing> crossings =
            new Dictionary<string, KLEPLearnedCrossing>(StringComparer.Ordinal);
        public IReadOnlyCollection<KLEPLearnedCrossing> LearnedCrossings => crossings.Values;

        internal KLEPLearnedCrossing RecallCrossing(string origin) =>
            crossings.TryGetValue(origin, out var routine) ? routine : null;

        internal void RememberCrossing(KLEPLearnedCrossing routine) => crossings[routine.Origin] = routine;

        internal void WithdrawCrossing(string origin, KLEPAssembledProgram program)
        {
            if (RecallCrossing(origin)?.Program == program) crossings.Remove(origin);
        }

        private void WriteCrossings(BinaryWriter w)
        {
            w.Write(crossings.Count);
            foreach (var c in crossings.Values.OrderBy(v => v.Origin, StringComparer.Ordinal))
            {
                w.Write(c.Origin);
                w.Write(c.Landing);
                w.Write(c.LiveUses);
                w.Write(c.ConfirmedProjections);
                w.Write(c.NextSample);
                c.Program.WriteTo(w);
            }
        }

        private void ReadCrossings(BinaryReader r)
        {
            for (int left = MemoryCodec.ReadCount(r); left > 0; left--)
            {
                string origin = r.ReadString(), landing = r.ReadString();
                int uses = r.ReadInt32(), confirmed = r.ReadInt32(), next = r.ReadInt32();
                if (string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(landing) ||
                    origin == landing || crossings.ContainsKey(origin) || uses < 1 || uses > Memory.Tick ||
                    confirmed < 0 || confirmed > Memory.Tick || next <= uses || next == int.MaxValue)
                    throw new InvalidDataException("Invalid learned crossing.");
                RememberCrossing(new KLEPLearnedCrossing(origin, landing, KLEPAssembledProgram.ReadFrom(r),
                    uses, confirmed, next));
            }
        }
    }
}
