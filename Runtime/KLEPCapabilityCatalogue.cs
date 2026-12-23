using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Community
{
    /// <summary>Trusted host metadata. Never use as the observer view or provider prompt.</summary>
    public sealed class KLEPCapability
    {
        public KLEPContract Contract { get; }
        public string Id { get; }
        public string Author { get; }
        public string RequestedBy { get; }
        public string ComposedBy { get; }
        internal KLEPAssembledProgram Code { get; }
        internal IReadOnlyList<KLEPCapability> Parents { get; }

        internal KLEPCapability(KLEPContract contract, KLEPAssembledProgram code, string author,
            string requester, string composer, IReadOnlyList<KLEPCapability> parents)
        {
            Contract = contract;
            Code = code;
            Author = KLEPContract.Name(author);
            RequestedBy = requester;
            ComposedBy = composer;
            Parents = parents;
            Id = KLEPContract.Digest(w => { w.Write(contract.Id); code.WriteTo(w); });
        }

        internal void Write(BinaryWriter w)
        {
            Contract.Write(w);
            Code.WriteTo(w);
            w.Write(Author);
            w.Write(RequestedBy ?? "");
            w.Write(ComposedBy ?? "");
            w.Write(Id);
        }
    }

    /// <summary>A bounded store in dependency order. Only World can issue offers.</summary>
    public sealed class KLEPCapabilityCatalogue
    {
        private readonly List<KLEPCapability> records = new();
        private readonly Dictionary<string, KLEPCapability> byContract = new();
        private readonly Dictionary<string, KLEPCapability> byContent = new();
        private readonly KLEPWorldPolicy policy;
        internal KLEPCommunityRoster Roster { get; }
        internal long Now { get; set; }
        private int bytes;
        public int Capacity { get; }
        public int Count => records.Count;
        public IReadOnlyList<KLEPCapability> AdministrativeRecords => records.AsReadOnly();

        internal KLEPCapabilityCatalogue(int capacity, KLEPWorldPolicy rules)
        {
            if (capacity < 1 || capacity > 4096) throw new ArgumentOutOfRangeException(nameof(capacity));
            Capacity = capacity;
            policy = rules;
            Roster = rules.Roster;
        }

        internal bool Allows(string actor, KLEPContract c, KLEPCommunityRight right = KLEPCommunityRight.Catalogue,
            KLEPNeuron neuron = null)
        {
            bool audience = c.Reach == KLEPReach.World ||
                (c.Reach == KLEPReach.Requester ? c.Audience[0] == actor :
                c.Audience.Any(group => Roster == null ? policy.Member(actor, group) :
                    (neuron == null || Roster.IsBound(actor, neuron)) && Roster.AllowsAt(group, actor, right, Now)));
            return audience && policy.Current(c) && policy.Permitted(actor, c);
        }

        internal KLEPCapability Find(string contract) =>
            byContract.TryGetValue(contract, out var entry) ? entry : null;
        internal KLEPCapability Resolve(string id) =>
            id != null && byContent.TryGetValue(id, out var entry) ? entry : null;

        // Check every ancestor once. A diamond must not multiply validation cost.
        internal bool Valid(KLEPCapability entry, string actor = null,
            KLEPCommunityRight right = KLEPCommunityRight.Catalogue, KLEPNeuron neuron = null)
        {
            if (entry == null) return false;
            var seen = new HashSet<string>();
            var stack = new Stack<KLEPCapability>();
            stack.Push(entry);
            while (stack.Count != 0)
            {
                var next = stack.Pop();
                if (!seen.Add(next.Id)) continue;
                var c = next.Contract;
                if (actor == null ? !policy.Current(c) : !Allows(actor, c, right, neuron)) return false;
                var p = c.Prompt;
                if (next.Code.Instructions.Any(op => op.Op == KLEPChunk.Read &&
                    !p.Inputs.Contains(op.Id) && !p.Outputs.Contains(op.Id))) return false;
                var tests = policy.Tests(c);
                if (!KLEPProcedure.Cases(tests) || tests.Any(t =>
                    p.Outputs.Any(name => !t.Target.TryGetValue(name, out _)))) return false;
                var checkedTests = tests.Select(t => new KLEPProcedureTest(
                    () => Guard(t.Fresh(), p), t.Target, t.ProtectedFields.ToArray())).ToArray();
                if (!KLEPProcedure.Validate(next.Code, p.Operations, checkedTests)) return false;
                foreach (var parent in next.Parents) stack.Push(parent);
            }
            return true;
        }

        // Effects are names of mutable readings. A hidden or undeclared change,
        // even if later undone, invalidates the staged computation.
        internal static IKLEPFragmentWorld Guard(IKLEPFragmentWorld isolated, KLEPDesignPrompt prompt) =>
            isolated == null ? null : new Device(isolated, prompt);

        private sealed class Device : IKLEPFragmentWorld
        {
            private readonly IKLEPFragmentWorld inner;
            private readonly KLEPDesignPrompt contract;
            private readonly KLEPKeyPayload initial;
            internal Device(IKLEPFragmentWorld inner, KLEPDesignPrompt contract)
            {
                this.inner = inner;
                this.contract = contract;
                initial = inner.Observe();
            }
            public KLEPKeyPayload Observe() => inner.Observe();
            public bool Invoke(string port, int argument)
            {
                if (initial == null || contract.Inputs.Any(n => !initial.TryGetValue(n, out _)) ||
                    !contract.Operations.Contains(port) || !inner.Invoke(port, argument)) return false;
                var after = inner.Observe();
                if (after == null) return false;
                foreach (var f in initial.Fields)
                    if (!contract.Effects.Contains(f.Name) &&
                        (!after.TryGetValue(f.Name, out var value) || !value.Equals(f.Value))) return false;
                return after.Fields.All(f => contract.Effects.Contains(f.Name) ||
                    initial.TryGetValue(f.Name, out _));
            }
        }

        internal bool DependenciesAllowed(KLEPContract contract, string actor,
            KLEPCommunityRight right = KLEPCommunityRight.Catalogue, KLEPNeuron neuron = null)
        {
            foreach (var id in contract.Dependencies)
            {
                var parent = Resolve(id);
                if (!Valid(parent, actor, right, neuron) || !parent.Contract.Covers(contract)) return false;
            }
            return true;
        }

        internal KLEPCapability Store(KLEPContract contract, KLEPAssembledProgram code,
            string author, string requestedBy, string composedBy, string expected = null)
        {
            if (code == null || Count >= Capacity || Find(contract.Id) != null ||
                !DependenciesAllowed(contract, null)) return null;
            var entry = new KLEPCapability(contract, code, author, requestedBy, composedBy,
                contract.Dependencies.Select(Resolve).ToArray());
            if (expected != null && expected != entry.Id) throw new InvalidDataException("Capability ID mismatch.");
            if (!Valid(entry)) return null;
            int size = BookFormat.Save(11, entry.Write).Length;
            if (size > BookFormat.Limit / 2 - bytes) return null;
            records.Add(entry);
            byContract.Add(contract.Id, entry);
            byContent.Add(entry.Id, entry);
            bytes += size;
            return entry;
        }

        internal void Restore(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > Capacity) throw new InvalidDataException("Invalid catalogue length.");
            var contracts = new HashSet<string>();
            for (int i = 0; i < count; i++)
            {
                var contract = KLEPContract.Read(reader);
                var code = KLEPAssembledProgram.ReadFrom(reader);
                string author = BookFormat.Name(reader), requester = reader.ReadString(), composer = reader.ReadString();
                string expected = BookFormat.Name(reader);
                if (!contracts.Add(contract.Id) || (requester.Length != 0 && !BookFormat.Valid(requester)) ||
                    (composer.Length != 0 && !BookFormat.Valid(composer)) || expected.Length != 64)
                    throw new InvalidDataException("Invalid capability metadata.");
                // Missing or revoked parents, changed host grants and incompatible
                // programs quarantine the entry by omitting it from the restored world.
                Store(contract, code, author, requester == "" ? null : requester,
                    composer == "" ? null : composer, expected);
            }
        }
    }
}
