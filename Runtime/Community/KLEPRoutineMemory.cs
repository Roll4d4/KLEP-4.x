using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep
{
    public sealed partial class KLEPCharacter
    {
        /// <summary>Optional personal memory for portable, interpreted routines.</summary>
        public KLEPRoutineMemory Routines => Neuron.Routines;

        /// <summary>
        /// Supply a versioned vocabulary and the local controls that can implement it.
        /// Configure once, including in the factory passed to LoadLearning. The optional
        /// acceptance check must be pure and must not execute the program.
        /// </summary>
        public void ConfigureRoutines(string vocabulary, IEnumerable<KLEPFragmentPort> ports,
            int capacity = 64, Func<KLEPAssembledProgram, bool> accepts = null)
        {
            if (stepping || Routines != null)
                throw new InvalidOperationException("Configure routine memory once between decisions.");
            Neuron.Routines = new KLEPRoutineMemory(Neuron.StableId, vocabulary, ports, capacity, accepts);
        }
    }
}

namespace Roll4d4.Klep.Community
{
    /// <summary>
    /// Bounded storage owned by one character. A routine is the portable part of an
    /// Executable. Locks, scores, host devices and evidence of success stay local.
    /// There is no settlement-wide or process-wide lookup.
    /// </summary>
    public sealed class KLEPRoutineMemory
    {
        private readonly string owner;
        private readonly KLEPFragmentPort[] ports;
        private readonly Func<KLEPAssembledProgram, bool> accepts;
        private readonly SortedDictionary<string, KLEPAssembledProgram> programs =
            new SortedDictionary<string, KLEPAssembledProgram>(StringComparer.Ordinal);

        public string Vocabulary { get; }
        public int Capacity { get; }
        public int Count => programs.Count;
        public IReadOnlyList<string> Ids => Array.AsReadOnly(programs.Keys.ToArray());

        internal KLEPRoutineMemory(string owner, string vocabulary, IEnumerable<KLEPFragmentPort> controls,
            int capacity, Func<KLEPAssembledProgram, bool> accepts)
        {
            if (string.IsNullOrWhiteSpace(vocabulary) || vocabulary.Length > 256)
                throw new ArgumentException("Supply a versioned vocabulary.", nameof(vocabulary));
            if (controls == null) throw new ArgumentNullException(nameof(controls));
            if (capacity < 1 || capacity > 4096) throw new ArgumentOutOfRangeException(nameof(capacity));
            var names = new HashSet<string>(StringComparer.Ordinal);
            ports = controls.ToArray();
            foreach (var port in ports)
                if (string.IsNullOrWhiteSpace(port.Id) || !names.Add(port.Id))
                    throw new ArgumentException("Control names must be distinct and nonempty.", nameof(controls));
            this.owner = owner;
            this.accepts = accepts;
            Vocabulary = vocabulary;
            Capacity = capacity;
        }

        private bool Accepts(KLEPAssembledProgram program) =>
            program.Supports(ports) && (accepts == null || accepts(program));

        // Encode every instruction and protected field. IDs identify content
        // within its vocabulary, never authority to access somebody else's store.
        private string Identify(KLEPAssembledProgram program)
        {
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data, new UTF8Encoding(false, true), true);
            writer.Write(Vocabulary);
            program.WriteTo(writer);
            writer.Flush();
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(data.GetBuffer(), 0, (int)data.Length)).Replace("-", "");
        }

        /// <summary>Add a locally obtained program. Duplicate content occupies one slot.</summary>
        public string Remember(KLEPAssembledProgram program)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            if (!Accepts(program)) throw new ArgumentException("Incompatible routine.", nameof(program));
            if (!Store(program, out var id)) throw new InvalidOperationException("Routine memory is full.");
            return id;
        }

        public bool TryGet(string id, out KLEPAssembledProgram program)
        {
            program = null;
            return id != null && programs.TryGetValue(id, out program);
        }

        /// <summary>Optional admission after live execution. A local policy or a full
        /// catalogue may decline a working program without undoing the action.</summary>
        public bool TryRemember(KLEPAssembledProgram program, out string id)
        {
            id = null;
            if (program == null || !Accepts(program)) return false;
            return Store(program, out id);
        }

        private bool Store(KLEPAssembledProgram program, out string id)
        {
            id = null;
            string key = Identify(program);
            if (!programs.ContainsKey(key))
            {
                if (Count >= Capacity) return false;
                programs.Add(key, program);
            }
            id = key;
            return true;
        }

        public bool Forget(string id) => id != null && programs.Remove(id);

        /// <summary>
        /// Call when the host or Agent has selected sharing. The host must check
        /// this specific pair against its current world, clock and contact rules.
        /// The recipient obtains a separate program with no automatic execution.
        /// </summary>
        public bool TryShare(string id, KLEPCharacter recipient, Func<string, string, bool> inContact)
        {
            if (inContact == null) throw new ArgumentNullException(nameof(inContact));
            var target = recipient?.Routines;
            if (target == null || target.owner == owner || target.Vocabulary != Vocabulary ||
                !TryGet(id, out var program) || target.Count >= target.Capacity ||
                target.programs.ContainsKey(id) || !inContact(owner, target.owner)) return false;

            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, Encoding.UTF8, true)) program.WriteTo(writer);
            bytes.Position = 0;
            using var reader = new BinaryReader(bytes, Encoding.UTF8, true);
            var copy = KLEPAssembledProgram.ReadFrom(reader);
            if (!target.Accepts(copy) || target.Identify(copy) != id) return false;
            target.programs.Add(id, copy);
            return true;
        }

        internal void WriteLearning(BinaryWriter writer)
        {
            writer.Write(Vocabulary);
            writer.Write(Count);
            foreach (var pair in programs) pair.Value.WriteTo(writer);
        }

        internal void ReadLearning(BinaryReader reader)
        {
            if (Count != 0 || reader.ReadString() != Vocabulary)
                throw new InvalidDataException("Routine vocabulary or initial state mismatch.");
            int count = reader.ReadInt32();
            if (count < 0 || count > Capacity) throw new InvalidDataException("Invalid routine count.");
            for (int i = 0; i < count; i++)
            {
                var program = KLEPAssembledProgram.ReadFrom(reader);
                var id = Identify(program);
                if (!Accepts(program) || programs.ContainsKey(id))
                    throw new InvalidDataException("Incompatible or duplicate saved routine.");
                programs.Add(id, program);
            }
        }
    }
}
