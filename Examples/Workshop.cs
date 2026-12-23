using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Examples
{
    /// <summary>A dyer finds a recipe, saves it and shows it to an apprentice.</summary>
    public static class Workshop
    {
        private const int Order = 11;
        private static readonly string[] Pumps = { "small", "large" };

        public static void Run(Action<string> log)
        {
            if (log == null) throw new ArgumentNullException(nameof(log));
            var dyer = Worker("dyer");
            var apprentice = Worker("apprentice");
            var vial = new Vial(12);

            // The host supplies controls, a target, fresh trials and a search budget.
            var recipe = new KLEPRoutineComposition(dyer, null, () => new Vial(vial.Capacity),
                Vial.Reading(Order), Pumps, maxSteps: 3, probeBudget: 32, instructionBudget: 256);
            Require(recipe.Program != null, recipe.Reason);
            Require(vial.Calls == 0 && dyer.Routines.Count == 0, "Search changed live state.");
            log($"Trial found {string.Join(" + ", recipe.Search.Calls)}. Live vial still empty.");

            // The host tries the proposal once and keeps it only on success.
            var batch = recipe.Program.Execute(vial);
            Require(batch.Passed && vial.Ml == Order && vial.Calls == 3, "First batch failed.");
            string id = dyer.Routines.Remember(recipe.Program);
            var save = dyer.SaveLearning();
            dyer = KLEPCharacter.LoadLearning(save, () => Worker("dyer"));
            Require(dyer.Routines.TryGet(id, out var restored) && !ReferenceEquals(restored, recipe.Program),
                "Missing independent recipe after reload.");
            log($"Dyer filled {vial.Ml} ml and recovered the recipe in a fresh character.");

            bool atBench = false;
            bool Together(string from, string to) => atBench && from == "dyer" && to == "apprentice";
            var teach = KLEPRoutineOption.InstallShare(dyer, "teach", id, 2f, apprentice, Together);
            bool available = teach.Stage();
            var apart = dyer.Tick().Decision;
            Require(!available && apart.SelectedExecutableId == "rest" && apprentice.Routines.Count == 0,
                "Unexpected handoff.");
            atBench = true;
            available = teach.Stage();
            Require(available && apprentice.Routines.Count == 0, "Staging should only permit a choice.");
            var encounter = dyer.Tick().Decision;
            Require(encounter.SelectedExecutableId == "teach" && teach.Succeeded &&
                apprentice.Routines.TryGet(id, out var copy) && !ReferenceEquals(copy, restored) &&
                dyer.Routines.Count == 1, "Each worker should own a recipe.");
            log("Apart, the dyer rested. At the bench, the apprentice received a private copy.");

            // The apprentice supplies a local device and judges the order's value per pump.
            var live = new Vial(10);
            float orderValue = 6f;
            var filled = new KLEPKeyDefinition(new KLEPKeyId("filled"), "Filled vial");
            var mix = KLEPRoutineOption.InstallUse(apprentice, "mix", id, 0f,
                () => new Vial(live.Capacity), () => live,
                run => run.Final.TryGetInteger("ml", out long ml) && ml == Order,
                run => orderValue / run.Calls.Count, filled);

            available = mix.Stage();
            var blocked = apprentice.Tick().Decision;
            Require(!available && !blocked.Candidates.Single(c => c.StableId == "mix").IsEligible &&
                blocked.SelectedExecutableId == "rest" && live.Calls == 0, "Failed trial opened the Lock.");
            log("10 ml vial. Mixing locked. Apprentice rested.");

            live = new Vial(12);
            orderValue = 1f;
            available = mix.Stage();
            Require(available && live.Calls == 0, "Expected an isolated, successful preview.");
            var declined = apprentice.Tick().Decision;
            Require(declined.Candidates.Single(c => c.StableId == "mix").IsEligible &&
                declined.SelectedExecutableId == "rest" && live.Calls == 0, "Expected rest to win.");
            log("12 ml vial, low value. Mixing eligible. Apprentice rested.");

            orderValue = 6f;
            available = mix.Stage();
            Require(available && live.Calls == 0, "Expected a fresh preview before mixing.");
            var chosen = apprentice.Tick().Decision;
            Require(chosen.SelectedExecutableId == "mix" && mix.Succeeded && live.Calls == 3 &&
                live.Ml == Order && chosen.Executions.SelectMany(e => e.Outputs).Any(o =>
                    o.KeyId == filled.Id && o.Payload.TryGetInteger("ml", out long ml) && ml == live.Ml),
                "Live batch and emitted Key must agree.");
            log($"12 ml vial, high value. Apprentice mixed {live.Ml} ml in {live.Calls} live calls.");
        }

        private static KLEPCharacter Worker(string name)
        {
            var person = new KLEPCharacter(name);
            person.ConfigureRoutines("dye.v1", Pumps.Select(p => new KLEPFragmentPort(p, false)));
            person.Neuron.RegisterExecutable(new Rest());
            return person;
        }

        private sealed class Rest : KLEPExecutableBase
        {
            public Rest() : base(new KLEPExecutableDefinition("rest", "Rest",
                KLEPExecutableKind.Action, baseAttractiveness: 1f)) { }
        }

        // Both disposable trials and actual batches obey these same rules.
        private sealed class Vial : IKLEPFragmentWorld
        {
            public int Capacity { get; }
            public int Ml { get; private set; }
            public int Calls { get; private set; }
            public Vial(int capacity) => Capacity = capacity;

            public static KLEPKeyPayload Reading(int ml) => new KLEPKeyPayload(
                new Dictionary<string, KLEPKeyValue> { ["ml"] = ml });
            public KLEPKeyPayload Observe() => Reading(Ml);

            public bool Invoke(string port, int argument)
            {
                Calls++;
                int dose = port == "small" ? 3 : port == "large" ? 5 : 0;
                if (argument != 0 || dose == 0 || Ml + dose > Capacity) return false;
                Ml += dose;
                return true;
            }
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
    }
}
