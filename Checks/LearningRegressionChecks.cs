using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Discovery;

// Finite consumer checks adapted from C8 and C38. Physical counts,
// training orders, menus, prices and lesson permissions are host inputs.
public static class LearningRegressionChecks
{
    private static readonly string[] Controls = { "warp", "weft", "bind" };
    private static readonly KLEPFragmentPort[] Ports = Controls.Select(p => new KLEPFragmentPort(p, false)).ToArray();
    private static readonly int[] Sample = { 3, 3, 3, 3 };

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private sealed class Loom : IKLEPFragmentWorld
    {
        private readonly int[] board;
        private readonly int x, y;
        private int warp, weft;
        private bool spent;
        public bool Bound { get; private set; }
        public List<string> Calls { get; } = new List<string>();
        public Loom(int[] board, int x, int y) { this.board = board; this.x = x; this.y = y; }
        public static KLEPKeyPayload State(int[] b, int w, int t, bool done) => new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue>
        {
            ["a"] = b[0], ["b"] = b[1], ["c"] = b[2], ["d"] = b[3],
            ["warp"] = w, ["weft"] = t, ["bound"] = done
        });
        public KLEPKeyPayload Observe() => State(board, warp, weft, Bound);
        public bool Invoke(string port, int argument)
        {
            Calls.Add(port);
            if (spent || argument != 0 || Calls.Count > 9) return false;
            if (port == "warp" && warp < 4) { warp++; return true; }
            if (port == "weft" && weft < 4) { weft++; return true; }
            if (port != "bind") return false;
            spent = true;
            return Bound = warp == board[x] && weft == board[2 + y];
        }
        internal bool Hit(int job) => job == 0 ? warp == board[x] && weft == 0 && !spent :
            job == 1 ? weft == board[2 + y] && warp == 0 && !spent : Bound;
    }

    private static IEnumerable<int[]> Boards(int n = 4)
    {
        for (int a = 1; a <= n; a++)
        for (int b = 1; b <= n; b++)
        for (int c = 1; c <= n; c++)
        for (int d = 1; d <= n; d++) yield return new[] { a, b, c, d };
    }

    private static int[] Read(KLEPKeyPayload p) => new[] { "a", "b", "c", "d" }
        .Select(k => p.TryGetInteger(k, out long i) ? (int)i : throw new InvalidOperationException(k)).ToArray();

    private static KLEPAssembledProgram Learn(int side, int x, int y, bool reverse)
    {
        var material = Boards(3).Where(b => side == 0 ? b[2] == 2 && b[3] == 2 : b[0] == 2 && b[1] == 2);
        var search = new KLEPChunkSearch(material.Select(b => Loom.State(b, 0, 0, false)).ToArray(), p =>
        {
            var b = Read(p);
            return Loom.State(b, side == 0 ? b[x] : 0, side == 1 ? b[2 + y] : 0, false);
        }, reverse ? Ports.Reverse().ToArray() : Ports, p => new Loom(Read(p), x, y),
            Array.Empty<string>(), instructionBudget: 100000, probeBudget: 8192);
        Check(search.Program != null, "local curriculum did not produce a procedure");
        return search.Program;
    }

    private static KLEPCharacter Fresh(string id)
    {
        var p = new KLEPCharacter(id, enableExploration: false);
        p.ConfigureRoutines("loom.1", Ports, 16);
        return p;
    }

    private static KLEPCharacter Restore(string id, byte[] bytes)
    {
        var p = KLEPCharacter.LoadLearning(bytes, () => Fresh(id));
        Check(bytes.SequenceEqual(p.SaveLearning()), "personal learning round trip");
        return p;
    }

    private sealed class Work : KLEPExecutableBase
    {
        private readonly Func<bool> settle;
        internal Work(string id, float bid, Func<bool> settle) : base(new KLEPExecutableDefinition(id, id,
            KLEPExecutableKind.Action, baseAttractiveness: bid)) { this.settle = settle; }
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) => settle()
            ? KLEPExecutableTickStatus.Succeeded : KLEPExecutableTickStatus.Failed;
    }

    private static string Choose(KLEPCharacter owner, params Work[] work)
    {
        foreach (var option in work) owner.Neuron.RegisterExecutable(option);
        var trace = owner.Tick();
        var d = trace.Decision;
        Check(!trace.WasObserverConsulted && d.Fault == null && d.Candidates.Count == work.Length &&
            d.Executions.Single(s => s.Kind == KLEPExecutableStepKind.Solo).ExecutableStableId == d.SelectedExecutableId,
            "independent choice or dispatch missing");
        foreach (var option in work) owner.Neuron.RemoveExecutable(option.Definition.StableId);
        return d.SelectedExecutableId;
    }

    private static KLEPAssembledProgram Program(KLEPCharacter owner, string id)
    {
        Check(owner.Routines.TryGet(id, out var program), "missing personal method");
        return program;
    }

    // The native routine store identifies content. The host keeps this separate
    // lineage with the owner, immediate sender, and contributing source IDs.
    private sealed class Lineage
    {
        internal readonly string Method, Sender;
        internal readonly string[] Origins, Parents;
        internal Lineage(string method, string sender, string[] origins, string[] parents)
        {
            Method = method; Sender = sender; Origins = origins; Parents = parents;
        }
    }

    private static byte[] SaveLineage(KLEPCharacter owner, IEnumerable<Lineage> entries)
    {
        var lines = entries.OrderBy(l => l.Method, StringComparer.Ordinal).ToArray();
        Check(lines.Select(l => l.Method).SequenceEqual(owner.Routines.Ids), "host lineage and owner routine inventory differ");
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write(owner.Neuron.StableId);
        writer.Write(lines.Length);
        foreach (var line in lines)
        {
            writer.Write(line.Method);
            writer.Write(line.Sender);
            writer.Write(line.Origins.Length);
            foreach (string origin in line.Origins) writer.Write(origin);
            writer.Write(line.Parents.Length);
            foreach (string parent in line.Parents) writer.Write(parent);
        }
        writer.Flush();
        return data.ToArray();
    }

    private static Lineage[] RestoreLineage(KLEPCharacter owner, byte[] data)
    {
        using var stream = new MemoryStream(data);
        using var reader = new BinaryReader(stream);
        Check(reader.ReadString() == owner.Neuron.StableId, "host lineage assigned to another owner");
        string[] ReadIds() => Enumerable.Range(0, reader.ReadInt32()).Select(_ => reader.ReadString()).ToArray();
        var lines = Enumerable.Range(0, reader.ReadInt32()).Select(_ =>
            new Lineage(reader.ReadString(), reader.ReadString(), ReadIds(), ReadIds())).ToArray();
        Check(stream.Position == stream.Length && SaveLineage(owner, lines).SequenceEqual(data), "host lineage did not roundtrip");
        return lines;
    }

    // A lesson offer and accepted copy are distinct from physical work. The
    // teacher receives no episode generated by the learner and vice versa.
    private static string Teach(KLEPCharacter source, KLEPCharacter pupil, string method, bool allowed)
    {
        var teacher = source.Neuron.StableId;
        var student = pupil.Neuron.StableId;
        string before = string.Join(";", pupil.Routines.Ids);
        var sourceEpisodes = source.Memory.RecentCount;
        bool offered = false, copied = false;
        Check(Choose(source, new Work("show", .45f, () => { offered = true; return true; }),
            new Work("stock", .8f, () => true)) == "stock" && !offered, "teacher cannot decline");
        Check(Choose(source, new Work("show", .45f, () => { offered = true; return true; }),
            new Work("stock", .2f, () => true)) == "show" && offered, "voluntary lesson offer");
        var pupilEpisodes = pupil.Memory.RecentCount;
        var beforeAttend = Program(source, method);
        Check(Choose(pupil, new Work("attend", .45f, () => { copied = true; return true; }),
            new Work("stock", .8f, () => true)) == "stock" && !copied && string.Join(";", pupil.Routines.Ids) == before,
            "pupil cannot decline");
        Check(Choose(pupil, new Work("attend", .45f, () =>
        {
            copied = source.Routines.TryShare(method, pupil, (a, b) => allowed && a == teacher && b == student);
            return true;
        }), new Work("stock", .2f, () => true)) == "attend" && copied == allowed, "teaching permission");
        Check(source.Memory.RecentCount == sourceEpisodes + 2 && pupil.Memory.RecentCount == pupilEpisodes + 2,
            "cross-person episode leakage");
        if (copied)
        {
            Check(!ReferenceEquals(beforeAttend, Program(pupil, method)), "aliased private executable memory");
            return method;
        }
        Check(string.Join(";", pupil.Routines.Ids) == before, "denied lesson granted a procedure");
        return null;
    }

    private static long Use(KLEPCharacter worker, string id, Loom device, int job, float stock, bool expectUse)
    {
        int attempts = 0;
        var pick = Choose(worker, new Work("use", .7f, () =>
        {
            attempts++;
            return Program(worker, id).Execute(device).Passed && device.Hit(job);
        }), new Work("stock", stock, () => true));
        Check(pick == (expectUse ? "use" : "stock") && attempts == (expectUse ? 1 : 0), "use versus mere retention");
        if (expectUse) Check(worker.Memory.Recent(0).Action == "use" && device.Hit(job) &&
            worker.Memory.Recent(0).State == KLEPExecutableState.Succeeded, "physical paid result");
        else Check(device.Calls.Count == 0, "stock caused a physical use");
        return worker.Memory.Tick;
    }

    private static void C8LateUse()
    {
        var teacher = Fresh("source");
        var pupil = Fresh("recipient");
        var method = teacher.Routines.Remember(Learn(0, 0, 0, false));
        Use(teacher, method, new Loom(new[] { 4, 1, 2, 2 }, 0, 0), 0, .2f, true);
        Check(Teach(teacher, pupil, method, false) == null, "unpermitted transfer");
        Check(Teach(teacher, pupil, method, true) == method, "acquisition");
        var lineage = SaveLineage(pupil, new[] { new Lineage(method, "source", new[] { "source" }, Array.Empty<string>()) });
        long acquired = pupil.Memory.Tick;
        int teacherHistory = teacher.Memory.RecentCount;
        var withheld = new Loom(new[] { 4, 1, 2, 2 }, 0, 0);
        long declined = Use(pupil, method, withheld, 0, .9f, false);
        Check(declined > acquired && pupil.Routines.Ids.Contains(method) && teacher.Memory.RecentCount == teacherHistory,
            "retention and choice conflated");
        pupil = Restore("recipient", pupil.SaveLearning());
        Check(RestoreLineage(pupil, lineage).Single().Sender == "source", "lost lesson provenance");
        long first = Use(pupil, method, new Loom(new[] { 2, 4, 1, 2 }, 0, 0), 0, .2f, true);
        Choose(pupil, new Work("stock", .5f, () => true));
        long second = Use(pupil, method, new Loom(new[] { 4, 1, 2, 3 }, 0, 0), 0, .2f, true);
        Check(acquired < declined && declined < first && second > first + 1, "acquisition/use chronology");
        Check(teacher.Memory.RecentCount == teacherHistory && pupil.Routines.Forget(method) && !pupil.Routines.Ids.Contains(method),
            "independent forgetting");
        var rebuilt = pupil.Routines.Remember(Learn(0, 0, 0, false));
        Check(rebuilt == method, "exact local rediscovery");
        // Same content ID, a new independent local origin at this encounter.
        var localLineage = SaveLineage(pupil, new[] { new Lineage(rebuilt, "recipient", new[] { "recipient" }, Array.Empty<string>()) });
        Check(!localLineage.SequenceEqual(lineage), "reconstruction mistaken for another person's prior acquisition");
        Check(Use(pupil, rebuilt, new Loom(new[] { 3, 1, 1, 3 }, 0, 0), 0, .2f, true) > second,
            "later successful reuse after loss");
        Check(teacher.Routines.Ids.Contains(method), "recipient loss altered teacher");
        Console.WriteLine("C8 consumer: one rejected lesson, retained through one declined use and reload, two distinct later uses, local loss and rediscovery followed by a third use.");
    }

    private static KLEPRoutineComposition Compose(KLEPCharacter p, int x, int y) =>
        KLEPRoutineComposition.Compose(p, p.Routines.Ids, () => new Loom(Sample, x, y),
            Loom.State(Sample, 3, 3, true), Controls, 9, 8192, 100000);

    private static (int all, int hard) Survey(KLEPAssembledProgram program, int x, int y)
    {
        int all = 0, hard = 0;
        foreach (var material in Boards())
        {
            var physical = new Loom(material, x, y);
            if (!program.Execute(physical).Passed || !physical.Bound) continue;
            all++;
            if (material[0] != material[1] && material[2] != material[3]) hard++;
        }
        return (all, hard);
    }

    private static void C38TwoSources()
    {
        int cases = 0;
        for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
        foreach (bool reverse in new[] { false, true })
        {
            var sources = new[] { Fresh("warp-source"), Fresh("weft-source") };
            var ids = new[] { sources[0].Routines.Remember(Learn(0, x, y, reverse)),
                sources[1].Routines.Remember(Learn(1, x, y, reverse)) };
            var maker = Fresh("maker");
            var lineage = new List<Lineage>();
            foreach (int side in reverse ? new[] { 1, 0 } : new[] { 0, 1 })
            {
                Use(sources[side], ids[side], new Loom(new[] { 4, 1, 2, 3 }, x, y), side, .2f, true);
                Check(Survey(Program(sources[side], ids[side]), x, y).all == 0, "single source already bound cloth");
                Check(Teach(sources[side], maker, ids[side], true) == ids[side], "source provenance");
                string sender = sources[side].Neuron.StableId;
                lineage.Add(new Lineage(ids[side], sender, new[] { sender }, Array.Empty<string>()));
            }
            var saved = maker.SaveLearning();
            KLEPAssembledProgram intact = null;
            foreach (string arm in new[] { "intact", "cutWarp", "cutWeft", "cutBoth", "swapWarp", "swapWeft" })
            {
                var branch = Restore("maker", saved);
                for (int side = 0; side < 2; side++)
                {
                    if (arm != "cutBoth" && !arm.EndsWith(side == 0 ? "Warp" : "Weft", StringComparison.Ordinal)) continue;
                    Check(branch.Routines.Forget(ids[side]), "failed deletion intervention");
                    if (arm.StartsWith("swap", StringComparison.Ordinal))
                        Check(branch.Routines.Remember(Learn(side, 1 - x, 1 - y, reverse)) != ids[side], "same substituted lesson");
                }
                var composed = Compose(branch, x, y);
                var sample = new Loom(Sample, x, y);
                Check(composed.Program != null && composed.Program.Execute(sample).Passed && sample.Bound,
                    "sample failed, so missing knowledge comparison invalid");
                var coverage = Survey(composed.Program, x, y);
                var expected = arm == "intact" ? (256, 144) : arm == "cutBoth" ? (16, 9) :
                    arm.StartsWith("swap", StringComparison.Ordinal) ? (64, 0) : (64, 36);
                Check(coverage == expected, "C38 " + arm + " coverage " + coverage + " expected " + expected);
                if (arm == "intact")
                {
                    Check(composed.UsedRoutineIds.ToHashSet().SetEquals(ids), "both source lineages required");
                    intact = composed.Program;
                }
            }
            Check(saved.SequenceEqual(maker.SaveLearning()), "diagnostic branches contaminated maker");
            var child = maker.Routines.Remember(intact);
            var origins = lineage.SelectMany(l => l.Origins).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            lineage.Add(new Lineage(child, "maker", origins, ids));
            var makerLineage = SaveLineage(maker, lineage);
            maker = Restore("maker", maker.SaveLearning());
            var parentage = RestoreLineage(maker, makerLineage).Single(l => l.Method == child);
            Check(parentage.Parents.SequenceEqual(ids) && parentage.Origins.SequenceEqual(new[] { "warp-source", "weft-source" }),
                "lost two-source provenance");
            var pupil = Fresh("next-generation");
            var noRelay = Fresh("denied-generation");
            Check(Teach(maker, noRelay, child, false) == null && noRelay.Routines.Ids.Count == 0, "blocked onward transfer");
            Use(maker, child, new Loom(new[] { 4, 1, 2, 4 }, x, y), 2, .2f, true);
            Check(Teach(maker, pupil, child, true) == child && pupil.Routines.Ids.SequenceEqual(new[] { child }),
                "independent onward lineage");
            var nextLineage = SaveLineage(pupil, new[] { new Lineage(child, "maker", parentage.Origins.ToArray(), parentage.Parents.ToArray()) });
            pupil = Restore("next-generation", pupil.SaveLearning());
            var learned = RestoreLineage(pupil, nextLineage).Single();
            Check(learned.Sender == "maker" && learned.Parents.SequenceEqual(ids) && learned.Origins.SequenceEqual(origins),
                "onward origin attribution lost");
            int teacherHistory = maker.Memory.RecentCount;
            Use(pupil, child, new Loom(new[] { 1, 4, 4, 1 }, x, y), 2, .2f, true);
            Check(pupil.Routines.Forget(child) && maker.Routines.Ids.Contains(child) && maker.Memory.RecentCount == teacherHistory,
                "onward experience or forgetting leaked upstream");
            cases++;
        }
        Console.WriteLine("C38 consumer: " + cases + " calibration/order cases; each intact 256/256 (hard 144/144), either deletion 64/256 (36/144), both 16/256 (9/144), either substitution 64/256 (0/144); onward use after independent reload.");
    }

    public static void Run()
    {
        C8LateUse();
        C38TwoSources();
    }
}
