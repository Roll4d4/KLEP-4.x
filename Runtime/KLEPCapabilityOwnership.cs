using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Community
{
    public sealed partial class KLEPWorldNeuron
    {
        // Keep local decisions separate from the catalogue. Immutable code can be
        // shared internally without giving a recipient the author's personal state.
        private const int MaxOwners = 1024, MaxDecisions = 1536;
        private readonly Dictionary<string, long> last = new();
        private readonly Dictionary<(string Owner, string Contract), (KLEPCapability Entry, string Refusal)> choices = new();

        private bool Open(string owner, string contract, string circumstances) =>
            !choices.TryGetValue((owner, contract), out var old) ||
            (old.Refusal != null && old.Refusal != circumstances);

        private bool Room(string owner, string contract) =>
            choices.ContainsKey((owner, contract)) || choices.Count + pending.Count(t =>
                !choices.ContainsKey((t.Need.Owner, t.Need.Contract.Id))) < MaxDecisions;

        private bool Record(string owner, KLEPCapability entry, string circumstances, bool accept)
        {
            var key = (Owner: owner, Contract: entry.Contract.Id);
            if (!Open(owner, key.Contract, circumstances) ||
                (choices.Count >= MaxDecisions && !choices.ContainsKey(key))) return false;
            choices[key] = (entry, accept ? null : circumstances);
            if (!accept) Refusals++;
            return true;
        }

        public bool Decide(KLEPNeuron owner, KLEPRequest ticket, bool accept)
        {
            if (!pending.Contains(ticket) || owner != ticket.Need.Requester ||
                ticket.State != KLEPRequestState.Offered) return false;
            if (!Qualified(ticket) || !Catalogue.Valid(ticket.Entry, ticket.Need.Owner, KLEPCommunityRight.Catalogue, owner))
            {
                Finish(ticket, KLEPRequestState.Stale);
                return false;
            }
            if (!Record(owner.StableId, ticket.Entry, ticket.Need.Circumstances, accept)) return false;
            Finish(ticket, accept ? KLEPRequestState.Accepted : KLEPRequestState.Refused);
            return true;
        }

        private KLEPCapability Held(KLEPNeuron owner, string contract)
        {
            if (!Active(owner) || !choices.TryGetValue((owner.StableId, contract), out var local) ||
                local.Refusal != null) return null;
            // A departed but still bound owner may independently forget. A same-name
            // foreign Neuron must not be able to remove that owner's local grant.
            if (local.Entry.Contract.Reach == KLEPReach.Communities && Catalogue.Roster != null &&
                !Catalogue.Roster.IsBound(owner.StableId, owner)) return null;
            return local.Entry;
        }

        public bool Forget(KLEPNeuron owner, string contract) => Held(owner, contract) != null &&
            choices.Remove((owner.StableId, contract));

        public bool CanUse(KLEPNeuron owner, string contract) =>
            Catalogue.Valid(Held(owner, contract), owner?.StableId, KLEPCommunityRight.Use, owner);

        /// <summary>Run on isolated state only. The host still owns Locks, choice and settlement.
        /// Never turn a failed trace into a physical result.</summary>
        public bool TryRun(KLEPNeuron owner, string contract, Func<bool> unlocked,
            KLEPProcedureTest actual, out KLEPProgramRun trace)
        {
            trace = null;
            var entry = Held(owner, contract);
            if (entry == null || actual == null || unlocked == null || !unlocked() ||
                !Catalogue.Valid(entry, owner.StableId, KLEPCommunityRight.Use, owner)) return false;
            var p = entry.Contract.Prompt;
            var test = new KLEPProcedureTest(() => KLEPCapabilityCatalogue.Guard(actual.Fresh(), p),
                actual.Target, actual.ProtectedFields.ToArray());
            if (p.Outputs.Any(n => !actual.Target.TryGetValue(n, out _)) ||
                !KLEPProcedure.Replay(entry.Code, test, out var run) ||
                !unlocked() || Held(owner, contract) != entry || !Catalogue.Valid(entry, owner.StableId, KLEPCommunityRight.Use, owner))
                return false;
            trace = run;
            return true;
        }

        /// <summary>For an unknown answer, supply a trusted postcondition such as conservation.
        /// Check current authority on both sides of the isolated computation.</summary>
        public bool TryEvaluate(KLEPNeuron owner, string contract, Func<bool> unlocked,
            Func<IKLEPFragmentWorld> fresh, Func<KLEPProgramRun, bool> accepts, out KLEPProgramRun trace)
        {
            trace = null;
            var entry = Held(owner, contract);
            if (entry == null || unlocked == null || !unlocked() || fresh == null || accepts == null ||
                !Catalogue.Valid(entry, owner.StableId, KLEPCommunityRight.Use, owner)) return false;
            var prompt = entry.Contract.Prompt;
            var device = KLEPCapabilityCatalogue.Guard(fresh(), prompt);
            if (device?.Observe() == null) return false;
            var run = entry.Code.Execute(device);
            if (!run.Passed || run.Calls.Count == 0 || prompt.Outputs.Any(n => !run.Final.TryGetValue(n, out _)) ||
                !accepts(run) || !unlocked() || Held(owner, contract) != entry ||
                !Catalogue.Valid(entry, owner.StableId, KLEPCommunityRight.Use, owner)) return false;
            trace = run;
            return true;
        }

        /// <summary>Ordinary contact with an actual holder. No World request or catalogue retrieval.</summary>
        public bool Teach(KLEPNeuron sender, KLEPNeuron receiver, string contract, string circumstances, bool accept)
        {
            var entry = Held(sender, contract);
            if (entry == null || !Active(receiver) || !BookFormat.Valid(circumstances) || !Room(receiver.StableId, contract) ||
                entry.Contract.Reach == KLEPReach.Requester || sender.StableId == receiver.StableId ||
                !policy.MayTeach(sender.StableId, receiver.StableId, entry.Contract) ||
                !Catalogue.Valid(entry, sender.StableId, KLEPCommunityRight.Teach, sender) ||
                !Catalogue.Valid(entry, receiver.StableId, KLEPCommunityRight.Teach, receiver)) return false;
            return Record(receiver.StableId, entry, circumstances, accept);
        }

        /// <summary>Retain an independently chosen, checked concatenation of held programs.
        /// Parent digests and all inherited guards survive compilation. No automatic public publication.</summary>
        public bool Compose(KLEPNeuron composer, KLEPContract result, string circumstances, params string[] contracts)
        {
            if (!Active(composer) || result == null || !BookFormat.Valid(circumstances) ||
                contracts == null || contracts.Length < 2 || contracts.Length > KLEPChunkSearch.MaxLength ||
                !Open(composer.StableId, result.Id, circumstances) || !Room(composer.StableId, result.Id) ||
                !Catalogue.Allows(composer.StableId, result, KLEPCommunityRight.Catalogue | KLEPCommunityRight.Propagate, composer) || result.Visibility != KLEPVisibility.OnRequest)
                return false;
            var parts = contracts.Select(c => Held(composer, c)).ToArray();
            if (parts.Any(e => !Catalogue.Valid(e, composer.StableId, KLEPCommunityRight.Use | KLEPCommunityRight.Propagate, composer) || !e.Contract.Covers(result)) ||
                !result.Dependencies.SequenceEqual(parts.Select(e => e.Id).Distinct().OrderBy(x => x, StringComparer.Ordinal)) ||
                parts.Sum(e => e.Code.Instructions.Count) > KLEPChunkSearch.MaxLength) return false;
            var code = new List<KLEPInstruction>();
            var guards = new HashSet<string>(StringComparer.Ordinal);
            foreach (var part in parts)
            {
                if (code.Count > 0 && part.Code.Instructions.Any(op => op.Op == KLEPChunk.Read))
                    code.Add(new KLEPInstruction(KLEPChunk.Observe));
                int offset = code.Count;
                foreach (var op in part.Code.Instructions)
                    code.Add(op.Op == KLEPChunk.Repeat ? new KLEPInstruction(op.Op, op.Id, offset + op.Operand) : op);
                guards.UnionWith(part.Code.CopyProtectedFields());
            }
            if (guards.Count > KLEPAssembledProgram.ProtectedFieldLimit || code.Count > KLEPChunkSearch.MaxLength)
                return false;
            var program = new KLEPAssembledProgram(code.ToArray(), guards.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            var entry = Catalogue.Store(result, program, composer.StableId, null, composer.StableId);
            if (entry == null)
            {
                // Two local inventors may independently construct identical content.
                // Compare their own complete program, never retrieve an unknown solution.
                var id = KLEPContract.Digest(w => { w.Write(result.Id); program.WriteTo(w); });
                entry = Catalogue.Resolve(id);
                if (!Catalogue.Valid(entry, composer.StableId, KLEPCommunityRight.Catalogue | KLEPCommunityRight.Propagate, composer)) return false;
            }
            return entry != null && Record(composer.StableId, entry, circumstances, true);
        }

        /// <summary>Trusted world checkpoint, including local grants, refusals and cooldowns.
        /// Jobs and offers are transient. No program is adopted during restore.</summary>
        public byte[] Save() => BookFormat.Save(12, w =>
        {
            w.Write(World);
            w.Write(Now);
            w.Write(Catalogue.Capacity);
            w.Write(limit);
            w.Write(concurrent);
            w.Write(lifetime);
            w.Write(cooldown);
            w.Write(Catalogue.Count);
            foreach (var entry in Catalogue.AdministrativeRecords) entry.Write(w);
            w.Write(last.Count);
            foreach (var pair in last.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                w.Write(pair.Key);
                w.Write(pair.Value);
            }
            w.Write(choices.Count);
            foreach (var pair in choices.OrderBy(x => x.Key.Owner, StringComparer.Ordinal)
                .ThenBy(x => x.Key.Contract, StringComparer.Ordinal))
            {
                w.Write(pair.Key.Owner);
                w.Write(pair.Value.Entry.Id);
                w.Write(pair.Value.Refusal ?? "");
            }
        });

        public static KLEPWorldNeuron Load(byte[] data, string world, KLEPWorldPolicy policy) =>
            BookFormat.Load(data, 12, r =>
            {
                if (BookFormat.Name(r) != world) throw new InvalidDataException("Different world.");
                long now = r.ReadInt64();
                var service = new KLEPWorldNeuron(world, policy, r.ReadInt32(), r.ReadInt32(),
                    r.ReadInt32(), r.ReadInt64(), r.ReadInt64());
                service.Advance(now);
                service.Catalogue.Restore(r);
                int clocks = r.ReadInt32();
                if (clocks < 0 || clocks > MaxOwners) throw new InvalidDataException("Invalid clock count.");
                for (int i = 0; i < clocks; i++)
                {
                    string id = BookFormat.Name(r);
                    long at = r.ReadInt64();
                    if (at < 0 || at > now || now - at >= service.cooldown)
                        throw new InvalidDataException("Invalid cooldown.");
                    service.last.Add(id, at);
                }
                int count = r.ReadInt32();
                if (count < 0 || count > MaxDecisions) throw new InvalidDataException("Invalid decision count.");
                for (int i = 0; i < count; i++)
                {
                    string owner = BookFormat.Name(r);
                    var entry = service.Catalogue.Resolve(BookFormat.Name(r));
                    string refusal = r.ReadString();
                    if (refusal.Length != 0 && !BookFormat.Valid(refusal)) throw new InvalidDataException("Invalid refusal.");
                    if (entry != null && (refusal.Length != 0 || service.Catalogue.Valid(entry, owner, KLEPCommunityRight.None)))
                        service.choices.Add((owner, entry.Contract.Id), (entry, refusal.Length == 0 ? null : refusal));
                }
                return service;
            });
    }
}
