using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Roll4d4.Klep.Core
{
    public sealed partial class KLEPAgent
    {
        // The character owns the enclosing save format. Capture learning only.
        // The host rebuilds the catalog and presents current Keys after loading.
        internal void WriteLearning(BinaryWriter writer)
        {
            if (isTicking || activeRuns.Count != 0 || executableValues == null ||
                Neuron.CycleIndex != lastObservedNeuronCycle)
                throw new InvalidOperationException("Save Agent learning between completed Solo runs.");

            writer.Write(lastObservedNeuronCycle);
            writer.Write(agentTickOrdinal);
            writer.Write(Neuron.LocalKeyStore.CapturePendingCheckpoint().NextSequence);
            var runIndices = decisionRuntime.CaptureRunIndices();
            writer.Write(runIndices.Count);
            foreach (var pair in runIndices)
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value);
            }

            var environments = states.Keys.OrderBy(e => e).ToArray();
            writer.Write(environments.Length);
            foreach (var environment in environments)
            {
                writer.Write(environment.Entries.Count);
                foreach (var entry in environment.Entries)
                {
                    writer.Write((byte)entry.Scope);
                    writer.Write(entry.KeyId.Value);
                }
                writer.Write(states[environment].VisitCount);
            }

            writer.Write(knownFeatures.Count);
            foreach (var feature in knownFeatures.OrderBy(f => f.Item1).ThenBy(f => f.Item2)
                .ThenBy(f => f.Item3, IdComparer).ThenBy(f => f.Item4))
            {
                writer.Write((byte)feature.Item1);
                writer.Write(feature.Item2.Value);
                writer.Write(feature.Item3 ?? string.Empty);
                writer.Write((byte)feature.Item4);
            }

            writer.Write(executableValues.Actions.Count);
            foreach (var pair in executableValues.Actions.OrderBy(p => p.Key, IdComparer))
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value.QValue);
                writer.Write(pair.Value.SampleCount);
            }

            // Preserve the uncommitted reward, including any Feed/Hurt override.
            // The next regular observation consumes it exactly once.
            writer.Write(pendingOutcomes.Count);
            foreach (var pending in pendingOutcomes)
            {
                writer.Write(Array.IndexOf(environments, pending.Environment));
                writer.Write(pending.ExecutableStableId);
                writer.Write(pending.RunIndex);
                writer.Write(pending.ElapsedTicks);
                writer.Write((byte)pending.Outcome);
                writer.Write(pending.Reward);
            }
        }

        internal void ReadLearning(BinaryReader reader)
        {
            var store = Neuron.LocalKeyStore;
            if (isTicking || executableValues == null || Neuron.CycleIndex != 0 ||
                store.LastCommittedTick != -1 || store.CapturePendingCheckpoint().NextSequence != 0 ||
                states.Count != 0 || knownFeatures.Count != 0 || executableValues.Actions.Count != 0)
                throw new InvalidOperationException("Restore Agent learning before staging Keys on a fresh character.");

            int Count()
            {
                int value = reader.ReadInt32();
                if (value < 0 || value > 1_000_000)
                    throw new InvalidDataException("Invalid Agent record count.");
                return value;
            }

            string Id()
            {
                string value = reader.ReadString();
                if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("Missing Agent record ID.");
                return value;
            }

            KLEPKeyScope Scope()
            {
                var scope = (KLEPKeyScope)reader.ReadByte();
                if (scope != KLEPKeyScope.Local && scope != KLEPKeyScope.Global)
                    throw new InvalidDataException("Invalid Key scope in Agent learning.");
                return scope;
            }

            long cycle = reader.ReadInt64(), ordinal = reader.ReadInt64(), sequence = reader.ReadInt64();
            if (cycle < 0 || cycle == long.MaxValue || ordinal < 0 || ordinal > cycle ||
                sequence < 0 || sequence == long.MaxValue)
                throw new InvalidDataException("Invalid Agent clock or Key sequence.");

            string previous = null;
            for (int left = Count(); left > 0; left--)
            {
                string id = Id();
                long runs = reader.ReadInt64();
                if (runs <= 0 || runs == long.MaxValue || IdComparer.Compare(previous, id) >= 0)
                    throw new InvalidDataException("Invalid executable run counter.");
                decisionRuntime.RestoreRunIndex(id, runs);
                previous = id;
            }

            int environmentCount = Count();
            var environments = new List<KLEPKeyEnvironmentSignature>();
            for (int i = 0; i < environmentCount; i++)
            {
                var entries = new HashSet<KLEPKeyEnvironmentEntry>();
                for (int left = Count(); left > 0; left--)
                    if (!entries.Add(new KLEPKeyEnvironmentEntry(Scope(), new KLEPKeyId(Id()))))
                        throw new InvalidDataException("Duplicate Key in environment.");
                var environment = KLEPKeyEnvironmentSignature.FromEntries(entries);
                long visits = reader.ReadInt64();
                if (visits < 0 || visits > ordinal ||
                    !states.TryAdd(environment, new StateRecord(environment) { VisitCount = visits }))
                    throw new InvalidDataException("Invalid environment history.");
                environments.Add(environment);
            }

            for (int left = Count(); left > 0; left--)
            {
                var scope = Scope();
                var key = new KLEPKeyId(Id());
                string field = reader.ReadString();
                var kind = (KLEPKeyValueKind)reader.ReadByte();
                if (!Enum.IsDefined(typeof(KLEPKeyValueKind), kind) ||
                    (field.Length == 0 ? kind != KLEPKeyValueKind.None : string.IsNullOrWhiteSpace(field)) ||
                    !knownFeatures.Add((scope, key, field.Length == 0 ? null : field, kind)))
                    throw new InvalidDataException("Invalid learned Key feature.");
            }

            for (int left = Count(); left > 0; left--)
            {
                string id = Id();
                float q = reader.ReadSingle();
                long samples = reader.ReadInt64();
                if (!(q >= -1f && q <= 1f) || samples <= 0 || samples > ordinal ||
                    !executableValues.Actions.TryAdd(id, new ActionRecord { QValue = q, SampleCount = samples }))
                    throw new InvalidDataException("Invalid learned execution confidence.");
            }

            // A character completes at most one Solo in a decision. A
            // duplicated record here would apply the same reward twice.
            int pending = Count();
            if (pending > 1) throw new InvalidDataException("Multiple pending Solo rewards.");
            if (pending == 1)
            {
                int index = reader.ReadInt32();
                string id = Id();
                long run = reader.ReadInt64(), elapsed = reader.ReadInt64();
                var outcome = (KLEPAgentLearningOutcome)reader.ReadByte();
                float reward = reader.ReadSingle();
                if (index < 0 || index >= environments.Count || run <= 0 || elapsed <= 0 || elapsed > ordinal ||
                    (outcome != KLEPAgentLearningOutcome.Succeeded && outcome != KLEPAgentLearningOutcome.Failed) ||
                    (reward != 1f && reward != -1f))
                    throw new InvalidDataException("Invalid pending execution feedback.");
                pendingOutcomes.Add(new PendingOutcome(environments[index], id, run, elapsed, outcome, reward));
            }

            // Advance the empty local store without ticking or replaying any
            // behavior. Never reuse an occurrence ID retained in memory.
            store.RestorePendingCheckpoint(new KLEPKeyStore.PendingCheckpoint(store.StableId,
                Array.Empty<KLEPKeyFact>(), Array.Empty<KLEPKeyOccurrenceId>(), sequence));
            if (cycle > 0) store.CommitBoundary(cycle);
            Neuron.CycleIndex = lastObservedNeuronCycle = cycle;
            agentTickOrdinal = ordinal;
        }
    }
}
