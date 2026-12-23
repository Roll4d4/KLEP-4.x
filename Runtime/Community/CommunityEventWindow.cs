using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Roll4d4.Klep.Community
{
    // Keep current-tick identity stamps even if a designer subsequently forgets evidence.
    // Earlier events must retain their immutable event time and fail the observer's clock gate.
    internal sealed class CommunityEventWindow
    {
        private const int Limit = 1024;
        private readonly HashSet<(bool Collective, string Subject, string Event, KLEPCommunityStage Stage)> seen = new();
        private long at = -1;
        private static (bool, string, string, KLEPCommunityStage) Identity(KLEPCommunityObservation fact, bool collective) =>
            (collective, fact.SubjectId, fact.EventId, fact.Stage);

        internal bool CanAdmit(KLEPCommunityObservation fact, bool collective) => fact.Tick > at ||
            (fact.Tick == at && seen.Count < Limit && !seen.Contains(Identity(fact, collective)));
        internal void Admit(KLEPCommunityObservation fact, bool collective)
        {
            if (fact.Tick > at) { at = fact.Tick; seen.Clear(); }
            seen.Add(Identity(fact, collective));
        }
        internal void Write(BinaryWriter w)
        {
            w.Write(seen.Count);
            foreach (var item in seen.OrderBy(x => x.Collective).ThenBy(x => x.Subject, StringComparer.Ordinal)
                .ThenBy(x => x.Event, StringComparer.Ordinal).ThenBy(x => x.Stage))
            { w.Write(item.Collective); w.Write(item.Subject); w.Write(item.Event); w.Write((byte)item.Stage); }
        }
        internal static CommunityEventWindow Read(BinaryReader r, long lastObserved)
        {
            var result = new CommunityEventWindow { at = lastObserved };
            int count = CommunityHistory.Count(r, Limit);
            if ((lastObserved >= 0) != (count != 0)) throw new InvalidDataException("Invalid observation stamp window.");
            for (int i = 0; i < count; i++)
            {
                var item = (r.ReadBoolean(), BookFormat.Name(r), BookFormat.Name(r), (KLEPCommunityStage)r.ReadByte());
                if (!Enum.IsDefined(typeof(KLEPCommunityStage), item.Item4) || !result.seen.Add(item))
                    throw new InvalidDataException("Duplicate or invalid observation stamp.");
            }
            return result;
        }
    }
}
