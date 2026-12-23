using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Community
{
    public enum KLEPRequestState
    {
        Denied, Full, Waiting, Designing, Offered, Accepted, Refused, Withdrawn, Stale, Expired, Unanswered, Invalid
    }

    /// <summary>Local ticket. No program or other requester's evidence is returned.</summary>
    public sealed class KLEPRequest
    {
        public KLEPRequestState State { get; internal set; }
        public KLEPNeed Need { get; }
        public KLEPReview Review { get; internal set; }
        public long Deadline { get; }
        public string OfferedId => State == KLEPRequestState.Offered ? Entry.Id : null;
        internal KLEPCapability Entry;
        internal KLEPRequest(KLEPNeed need, long deadline)
        {
            Need = need;
            Deadline = deadline;
        }
    }

    /// <summary>Keep this handle on the game thread. Send only Prompt to the provider.</summary>
    public sealed class KLEPDesignJob
    {
        public KLEPDesignPrompt Prompt { get; }
        public long Deadline { get; }
        internal KLEPDesignJob(KLEPDesignPrompt prompt, long deadline)
        {
            Prompt = prompt;
            Deadline = deadline;
        }
    }

    /// <summary>One host-owned service per world. Drive on one thread between decisions.
    /// Time is an explicit monotonic game clock. No I/O, worker or automatic provider calls.</summary>
    public sealed partial class KLEPWorldNeuron
    {
        private sealed class Batch
        {
            internal KLEPContract Contract;
            internal KLEPDesignJob Job;
            internal readonly List<KLEPRequest> Tickets = new();
        }

        private readonly List<Batch> queue = new();
        private readonly HashSet<KLEPRequest> pending = new();
        private readonly KLEPWorldPolicy policy;
        private readonly int limit, concurrent;
        private readonly long lifetime, cooldown;
        public string World { get; }
        public KLEPCapabilityCatalogue Catalogue { get; }
        public long Now { get; private set; }
        public int Pending => pending.Count;
        public int Groups => queue.Count;
        public int InFlight => queue.Count(b => b.Job != null);
        public long Requests { get; private set; }
        public long Lookups { get; private set; }
        public long Hits { get; private set; }
        public long Dispatches { get; private set; }
        public long Offers { get; private set; }
        public long Refusals { get; private set; }

        public KLEPWorldNeuron(string world, KLEPWorldPolicy policy, int capacity, int maxPending,
            int concurrent, long lifetime, long cooldown)
        {
            World = KLEPContract.Name(world);
            this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
            if (maxPending < 1 || maxPending > 4096 || concurrent < 1 || concurrent > maxPending ||
                lifetime <= 0 || cooldown < 0) throw new ArgumentOutOfRangeException(nameof(maxPending));
            Catalogue = new KLEPCapabilityCatalogue(capacity, policy);
            limit = maxPending;
            this.concurrent = concurrent;
            this.lifetime = lifetime;
            this.cooldown = cooldown;
        }

        private static bool Active(KLEPNeuron neuron)
        {
            if (neuron == null) return false;
            try { neuron.EnsureActive(); return BookFormat.Valid(neuron.StableId); }
            catch (ObjectDisposedException) { return false; }
        }

        private bool Qualified(KLEPRequest ticket)
        {
            var n = ticket.Need;
            if (!Active(n.Requester)) return false;
            var review = ticket.Review = policy.Review(n, Now);
            if (review == null || !review.Exhausted || !Open(n.Owner, n.Contract.Id, n.Circumstances) ||
                !Catalogue.Allows(n.Owner, n.Contract, KLEPCommunityRight.Catalogue, n.Requester)) return false;
            // Final *local* design decision. This precedes even a dependency or cache probe.
            return policy.Approve(n, review, Now) && Catalogue.DependenciesAllowed(n.Contract, n.Owner, KLEPCommunityRight.Catalogue, n.Requester);
        }

        private KLEPCapability Lookup(KLEPContract c)
        {
            Lookups++;
            var result = Catalogue.Find(c.Id);
            if (result != null) Hits++;
            return result;
        }

        public KLEPRequest Ask(KLEPNeed need)
        {
            if (need == null) throw new ArgumentNullException(nameof(need));
            var ticket = new KLEPRequest(need, checked(Now + lifetime));
            if (pending.Any(t => t.Need.Owner == need.Owner && t.Need.Contract.Id == need.Contract.Id) ||
                (last.TryGetValue(need.Owner, out long at) && Now - at < cooldown) || !Qualified(ticket))
                return ticket;
            if (Pending >= limit || !Room(need.Owner, need.Contract.Id) ||
                (cooldown > 0 && last.Count >= MaxOwners && !last.ContainsKey(need.Owner)))
            {
                ticket.State = KLEPRequestState.Full;
                return ticket;
            }
            Requests++;
            if (cooldown > 0) last[need.Owner] = Now;
            pending.Add(ticket);
            var entry = Lookup(need.Contract);
            if (entry != null) Offer(ticket, entry);
            else
            {
                var group = queue.FirstOrDefault(b => b.Contract.Id == need.Contract.Id);
                if (group == null) queue.Add(group = new Batch { Contract = need.Contract });
                group.Tickets.Add(ticket);
                ticket.State = group.Job == null ? KLEPRequestState.Waiting : KLEPRequestState.Designing;
            }
            return ticket;
        }

        private void Finish(KLEPRequest ticket, KLEPRequestState state)
        {
            pending.Remove(ticket);
            ticket.State = state;
            ticket.Entry = null;
        }

        private void Offer(KLEPRequest ticket, KLEPCapability entry)
        {
            if (!Qualified(ticket) || !Catalogue.Valid(entry, ticket.Need.Owner, KLEPCommunityRight.Catalogue, ticket.Need.Requester))
            {
                Finish(ticket, KLEPRequestState.Stale);
                return;
            }
            ticket.Entry = entry;
            ticket.State = KLEPRequestState.Offered;
            Offers++;
        }

        private void Prune(Batch batch)
        {
            batch.Tickets.RemoveAll(t => !pending.Contains(t));
            if (batch.Tickets.Count == 0) queue.Remove(batch);
        }

        public void Advance(long now)
        {
            if (now < Now || now > long.MaxValue - lifetime) throw new ArgumentOutOfRangeException(nameof(now));
            Now = now;
            Catalogue.Now = now;
            foreach (var id in last.Where(p => now - p.Value >= cooldown).Select(p => p.Key).ToArray())
                last.Remove(id);
            foreach (var ticket in pending.ToArray())
                if (now >= ticket.Deadline) Finish(ticket, KLEPRequestState.Expired);
                else if (!Qualified(ticket)) Finish(ticket, KLEPRequestState.Stale);
            foreach (var batch in queue.ToArray())
            {
                if (batch.Job != null && now >= batch.Job.Deadline)
                    foreach (var ticket in batch.Tickets.Where(pending.Contains)) Finish(ticket, KLEPRequestState.Expired);
                Prune(batch);
            }
        }

        /// <summary>Check before starting external work and on completion. Cancel detached host work.</summary>
        public bool IsLive(KLEPDesignJob job) => job != null && queue.Any(b => b.Job == job);

        public bool Withdraw(KLEPRequest ticket)
        {
            if (!pending.Contains(ticket)) return false;
            Finish(ticket, KLEPRequestState.Withdrawn);
            foreach (var batch in queue.ToArray()) Prune(batch);
            return true;
        }

        /// <summary>Take at most one FIFO miss. A definition may have arrived since enqueue.</summary>
        public KLEPDesignJob Dispatch()
        {
            Advance(Now);
            if (InFlight >= concurrent) return null;
            foreach (var batch in queue.Where(b => b.Job == null).ToArray())
            {
                var entry = Lookup(batch.Contract);
                if (entry != null)
                {
                    queue.Remove(batch);
                    foreach (var ticket in batch.Tickets) Offer(ticket, entry);
                    continue;
                }
                foreach (var ticket in batch.Tickets) ticket.State = KLEPRequestState.Designing;
                Dispatches++;
                return batch.Job = new KLEPDesignJob(batch.Contract.Prompt, checked(Now + lifetime));
            }
            return null;
        }

        /// <summary>Null program means unavailable or declined. No automatic retry.
        /// Only the live job handle can settle a batch.</summary>
        public bool Complete(KLEPDesignJob job, KLEPAssembledProgram proposal, string author)
        {
            if (job == null) return false;
            Advance(Now);
            var batch = queue.FirstOrDefault(b => b.Job == job);
            if (batch == null) return false;
            queue.Remove(batch);
            var entry = Lookup(batch.Contract);
            if (entry == null && proposal != null && BookFormat.Valid(author))
                entry = Catalogue.Store(batch.Contract, proposal, author, batch.Tickets[0].Need.Owner, null);
            foreach (var ticket in batch.Tickets)
                if (entry != null) Offer(ticket, entry);
                else Finish(ticket, proposal == null ? KLEPRequestState.Unanswered : KLEPRequestState.Invalid);
            return entry != null;
        }

        /// <summary>Trusted host publication, independent of asking. Only a notice becomes visible.</summary>
        public bool Publish(KLEPContract contract, KLEPAssembledProgram program, string author) =>
            contract != null && BookFormat.Valid(author) && Catalogue.Store(contract, program, author, null, null) != null;

        public IReadOnlyList<string> Notices(KLEPNeuron reader)
        {
            if (!Active(reader)) return Array.Empty<string>();
            return Catalogue.AdministrativeRecords.Where(e => e.Contract.Visibility == KLEPVisibility.Immediate &&
                Catalogue.Valid(e, reader.StableId, KLEPCommunityRight.Propagate, reader)).Select(e => e.Contract.Prompt.Ability).ToArray();
        }
    }
}
