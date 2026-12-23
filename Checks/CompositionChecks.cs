using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

public static class CompositionChecks
{
    private static readonly string[] Order = { "lift", "cut", "press", "seal" };
    private static readonly KLEPFragmentPort[] Ports = Order.Select(id => new KLEPFragmentPort(id, false)).ToArray();

    private static KLEPKeyPayload State(int step, int guardA = 1, int guardB = 1) =>
        new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue>
            { ["step"] = step, ["guardA"] = guardA, ["guardB"] = guardB });

    private sealed class Device : IKLEPFragmentWorld
    {
        private int step;
        private readonly int disturbAt;

        public Device(int step = 0, int disturbAt = -1)
        {
            this.step = step;
            this.disturbAt = disturbAt;
        }

        // Violate the other routine's protection for just one transition.
        public KLEPKeyPayload Observe() => State(step,
            step == 3 && disturbAt == 3 ? 0 : 1, step == 1 && disturbAt == 1 ? 0 : 1);

        public bool Invoke(string port, int argument)
        {
            if (argument != 0 || step == Order.Length || port != Order[step]) return false;
            ++step;
            return true;
        }
    }

    private static KLEPCharacter Person(string id)
    {
        var person = new KLEPCharacter(id);
        person.ConfigureRoutines("press.1", Ports);
        return person;
    }

    private static string Learn(KLEPCharacter teacher, int start, string guard)
    {
        var trial = new KLEPChunkSearch(new[] { State(start) }, _ => State(start + 2),
            Ports.Skip(start).Take(2).ToArray(), _ => new Device(start), new[] { guard });
        Check(trial.Program != null, "Each teacher must first construct its own two-step routine.");
        return teacher.Routines.Remember(trial.Program);
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        var first = Person("first");
        var second = Person("second");
        string a = Learn(first, 0, "guardA");
        string b = Learn(second, 2, "guardB");
        var person = Person("recipient");
        var offered = new[] { b, a };
        var none = Array.Empty<string>();
        int opened = 0;
        Device Fresh() { ++opened; return new Device(); }
        bool Contact(string from, string to) => to == "recipient";
        var choice = KLEPRoutineOption.InstallMultiComposition(person, "combine", offered, 2f,
            Fresh, State(4), none, 4);
        Check(first.Routines.TryShare(a, person, Contact) && !choice.Stage() &&
            KLEPRoutineComposition.Compose(person, offered, Fresh, State(4), none, 4).Search == null &&
            opened == 0, "A missing local parent must prevent all trials.");
        Check(second.Routines.TryShare(b, person, Contact) && choice.Stage() && opened == 0,
            "Offering a choice may not search.");
        Check(person.Routines.Forget(a) && person.Tick().Decision.SelectedExecutableId == "combine" &&
            !choice.Succeeded && opened == 0 && first.Routines.TryShare(a, person, Contact),
            "Recheck every parent at selection, even after a valid offer.");

        KLEPRoutineComposition Search(string[] ids, int target = 4, int steps = 4,
            int probes = 512, int instructions = 4096) =>
            KLEPRoutineComposition.Compose(person, ids, Fresh, State(target), none, steps, probes, instructions);

        Check(Search(new[] { a }).Program == null && Search(new[] { b }).Program == null &&
            new KLEPRoutineComposition(person, null, Fresh, State(4), none, 4).Program == null,
            "Neither parent alone nor the empty control set reaches the target.");
        var limited = Search(offered, probes: 1);
        Check(limited.Program == null && limited.Search.Probes == 1 &&
            Search(offered, instructions: 0).Program == null && Search(offered, steps: 3).Program == null,
            "Bound search probes, construction and expanded primitive calls separately.");

        var subset = Search(offered, target: 2);
        Check(subset.Program != null && subset.UsedRoutineIds.SequenceEqual(new[] { a }) &&
            subset.Program.Execute(new Device(disturbAt: 1)).Passed,
            "Unused parents contribute neither provenance nor protection.");
        var raw = KLEPRoutineComposition.Compose(person, offered, Fresh, State(1), Order.Take(1), 1);
        Check(raw.Program != null && !raw.UsedRoutine && raw.Search.Calls.Single() == Order[0],
            "An ordinary control can win even with both parents offered.");
        var legacy = new KLEPRoutineComposition(person, b, Fresh, State(4), Order.Take(2), 4);
        Check(legacy.Program != null && legacy.UsedRoutineIds.Single() == b &&
            legacy.Search.Calls.SequenceEqual(new[] { Order[0], Order[1], b }),
            "The single-parent constructor still combines controls and a held routine.");
        var result = Search(offered);
        Check(result.Program != null && result.UsedRoutineIds.SequenceEqual(new[] { a, b }) &&
            result.Search.Calls.SequenceEqual(new[] { a, b }) && result.Search.Steps.Count == 4 &&
            result.Search.Checks > result.Search.Probes && person.Routines.Count == 2,
            "Search must order both acquired parents and count their work without automatic retention.");
        foreach (int step in new[] { 1, 3 })
        {
            var blocked = KLEPRoutineComposition.Compose(person, offered, () => new Device(disturbAt: step),
                State(4), none, 4);
            Check(blocked.Search.Solved && blocked.Program == null && !blocked.UsedRoutine &&
                !result.Program.Execute(new Device(disturbAt: step)).Passed,
                "A valid outer trace must fail replay on a transient violation of either inherited guard.");
        }

        Check(choice.Stage() && person.Tick().Decision.SelectedExecutableId == "combine" && choice.Succeeded &&
            person.Routines.Count == 3 && choice.CreatedId == person.Routines.Remember(result.Program),
            "A selected search should retain exactly one verified child with a stable content ID.");
        string child = choice.CreatedId;
        Check(person.Routines.Forget(a) && person.Routines.Forget(b), "Remove both parents.");
        var saved = KLEPCharacter.LoadLearning(person.SaveLearning(), () => Person("recipient"));
        var next = Person("next");
        Check(saved.Routines.Ids.Single() == child && saved.Routines.TryShare(child, next, (_, __) => true) &&
            next.Routines.Ids.Single() == child, "The saved child must travel alone.");
        Check(next.Routines.TryGet(child, out var learned) && learned.Execute(new Device()).Passed &&
            learned.Execute(new Device()).Calls.Select(c => c.Port).SequenceEqual(Order) &&
            !learned.Execute(new Device(disturbAt: 1)).Passed && !learned.Execute(new Device(disturbAt: 3)).Passed,
            "A recipient must replay the original primitives and enforce both guards after a round trip.");
        Console.WriteLine("Multiple acquired routines passed. Two teachers, four primitive calls, two inherited guards.");
    }
}
