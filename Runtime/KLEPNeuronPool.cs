using System;
using System.Collections.Generic;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Ethics;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    /// <summary>
    /// Bounded, single-threaded storage for simultaneous local decisions in one world.
    /// Each rental keeps a permanent identity. Learning belongs in the host's save.
    /// </summary>
    public sealed class KLEPNeuronPool
    {
        private readonly Stack<KLEPNeuron.WorkingStorage> idle = new Stack<KLEPNeuron.WorkingStorage>();
        private readonly HashSet<string> active = new HashSet<string>(StringComparer.Ordinal);

        public KLEPNeuronPool(int capacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            Capacity = capacity;
        }

        public int Capacity { get; }
        public int ActiveCount => active.Count;
        public int CreatedCount { get; private set; }
        public long ReuseCount { get; private set; }

        /// <summary>Reserve an exclusive slot. Never evicts another live individual.</summary>
        public KLEPNeuronLease Rent(string stableId)
        {
            if (string.IsNullOrWhiteSpace(stableId))
                throw new ArgumentException("Supply a stable identity.", nameof(stableId));
            if (active.Contains(stableId))
                throw new InvalidOperationException("This identity already has a live lease.");
            if (active.Count == Capacity)
                throw new InvalidOperationException("No free Neuron slot.");
            bool reused = idle.Count != 0;
            var working = reused ? idle.Pop() : new KLEPNeuron.WorkingStorage();
            var neuron = new KLEPNeuron(stableId, null, working);
            active.Add(stableId);
            if (reused) ReuseCount++;
            else CreatedCount++;
            return new KLEPNeuronLease(this, neuron);
        }

        internal void Return(KLEPNeuron neuron)
        {
            // Detach can refuse a live action. Keep the reservation intact on refusal.
            var working = neuron.Detach();
            active.Remove(neuron.StableId);
            idle.Push(working);
        }
    }

    /// <summary>
    /// One rental for one character. Save accepted learning explicitly before disposal.
    /// Do not release during a tick, appraisal or running action.
    /// </summary>
    public sealed class KLEPNeuronLease : IDisposable
    {
        private readonly KLEPNeuronPool pool;
        private KLEPNeuron neuron;
        private KLEPCharacter character;
        private bool attempted;
        private bool creating;

        internal KLEPNeuronLease(KLEPNeuronPool pool, KLEPNeuron neuron)
        {
            this.pool = pool;
            this.neuron = neuron;
        }

        /// <summary>
        /// Call once, directly or in the factory passed to KLEPCharacter.LoadLearning.
        /// Supply fresh private state and bind the same definitions used at save time.
        /// </summary>
        public KLEPCharacter CreateCharacter(
            IKLEPEthicsEvaluator<KLEPAgentTickTrace> ethics = null,
            float guidanceConfidenceThreshold = 0f,
            IKLEPGuidanceObserver observer = null,
            KLEPMemory memory = null,
            IEnumerable<KLEPPreference> preferences = null,
            IKLEPEthicsEvaluator<KLEPOutcome> outcomeEthics = null,
            bool enableExploration = false)
        {
            if (neuron == null) throw new ObjectDisposedException(nameof(KLEPNeuronLease));
            if (attempted) throw new InvalidOperationException("Use a fresh lease for each character.");
            attempted = creating = true;
            try
            {
                character = new KLEPCharacter(neuron, ethics, guidanceConfidenceThreshold, observer,
                    memory, preferences, outcomeEthics, enableExploration);
                return character;
            }
            finally { creating = false; }
        }

        public void Dispose()
        {
            if (neuron == null) return;
            if (creating || character?.IsStepping == true)
                throw new InvalidOperationException("Return a lease between completed character decisions.");
            pool.Return(neuron);
            character = null;
            neuron = null;
        }
    }
}
