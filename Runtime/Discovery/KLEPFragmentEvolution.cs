using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // Both independent sampling and evolution use this grammar, compiler,
    // model and fitness. Only the choice of parents differs. No new opcodes.
    internal sealed class KLEPFragmentEvolution
    {
        private const int Population = 24, MaxGenes = 6;
        private static readonly string[] Tests = { "ne", "eq", "lt", "gt" };
        private static readonly string[] NoFields = Array.Empty<string>();
        private readonly Random random;
        private readonly KLEPWitnessModel model;
        private readonly KLEPSearchWork work;
        private readonly KLEPFragmentPort[] ports;
        private readonly (string a,string b)[] pairs;
        private readonly KLEPDiscoveryPlan.StateComparer same = new KLEPDiscoveryPlan.StateComparer();

        // A gene describes one typed invocation, optionally conditioned by
        // current readings, and an optional relative jump after the invocation.
        private struct Gene
        {
            internal int Port, Sign, ArgumentPair, ConditionPair, Test, Back;
        }

        private sealed class Candidate
        {
            internal Gene[] Genes;
            internal KLEPInstruction[] Code;
            internal int Matches, Calls, Consistent, Finished;
            // A shared residual suggests the same further edit could finish
            // multiple examples. Only exact endpoints admit a complete draft.
            internal int Rank => Math.Max(Matches,Consistent-1);
            internal ulong Coverage;
        }

        internal KLEPFragmentEvolution(IReadOnlyList<KLEPProgramRun> traces,
            IReadOnlyList<KLEPFragmentPort> controls, KLEPSearchWork work, int attempt)
        {
            this.work = work;
            random = new Random(unchecked(work.Limits.Seed + 7919 * attempt));
            model = new KLEPWitnessModel(traces);
            work.Cases = model.Cases.Count;
            work.BestMatches = 0;
            var observed = new HashSet<string>(traces.SelectMany(t=>t.Calls).Select(c=>c.Port));
            ports = controls.Where(p=>observed.Contains(p.Id)).ToArray();
            var fields = traces[0].States[0].Fields;
            var changed = new HashSet<string>(traces.SelectMany(run=>run.States[0].Fields
                .Where(field=>run.States.Skip(1).Any(state=>state.TryGetValue(field.Name,out var after) &&
                    !field.Value.Equals(after))).Select(field=>field.Name)));
            pairs = (from a in fields from b in fields
                     where string.CompareOrdinal(a.Name,b.Name)<0 && a.Value.Kind==b.Value.Kind &&
                         (changed.Contains(a.Name) || changed.Contains(b.Name)) &&
                         (a.Value.Kind==KLEPKeyValueKind.Integer || a.Value.Kind==KLEPKeyValueKind.Boolean)
                     select (a.Name,b.Name)).ToArray();
        }

        private int Pair() => pairs.Length==0 || random.Next(2)==0 ? -1 : random.Next(pairs.Length);
        private Gene Fresh()
        {
            int argument=Pair();
            int predicate=argument>=0 && random.Next(2)==0 ? argument : Pair();
            return new Gene
            {
                Port=random.Next(ports.Length), Sign=2*random.Next(2)-1, ArgumentPair=argument,
                ConditionPair=predicate, Test=random.Next(Tests.Length),
                Back=random.Next(2)==0 ? 0 : random.Next(MaxGenes)
            };
        }

        private Gene[] Sample()
        {
            int length=1;
            while (length<MaxGenes && random.Next(3)>0) length++;
            var genes = new Gene[length];
            for (int i=0;i<genes.Length;i++) genes[i]=Fresh();
            return genes;
        }

        private Gene[] Mutate(Gene[] parent)
        {
            work.Mutations++;
            var list = new List<Gene>(parent);
            int i=random.Next(list.Count);
            var g=list[i];
            switch (random.Next(9))
            {
                case 0 when list.Count<MaxGenes: list.Insert(random.Next(list.Count+1),Fresh()); return list.ToArray();
                case 1 when list.Count>1: list.RemoveAt(i); return list.ToArray();
                case 2: g.Sign = -g.Sign; break;
                case 3: g.ArgumentPair=Pair(); break;
                case 4: g.ConditionPair=Pair(); break;
                case 5: g.Test=random.Next(Tests.Length); break;
                case 6: g.Back=random.Next(MaxGenes); break;
                case 7: g.Port=random.Next(ports.Length); break;
                default: g=Fresh(); break;
            }
            list[i]=g;
            return list.ToArray();
        }

        private Gene[] Cross(Gene[] left, Gene[] right)
        {
            work.Crossovers++;
            int first = 1+random.Next(Math.Min(left.Length,MaxGenes-1));
            int last = 1+random.Next(Math.Min(right.Length,MaxGenes-first));
            return left.Take(first).Concat(right.Skip(right.Length-last)).ToArray();
        }

        private KLEPInstruction[] Compile(Gene[] genes)
        {
            var code = new List<KLEPInstruction>();
            var start = new int[genes.Length];
            void Compare(int pair)
            {
                if (code.Count>0) code.Add(new KLEPInstruction(KLEPChunk.Observe));
                code.Add(new KLEPInstruction(KLEPChunk.Read,pairs[pair].a));
                code.Add(new KLEPInstruction(KLEPChunk.Read,pairs[pair].b,1));
                code.Add(new KLEPInstruction(KLEPChunk.Compare));
            }
            for (int i=0; i<genes.Length; i++)
            {
                start[i]=code.Count;
                var g=genes[i];
                var port=ports[g.Port];
                if (port.Signed)
                {
                    if (g.ArgumentPair>=0) Compare(g.ArgumentPair);
                    code.Add(new KLEPInstruction(KLEPChunk.Transform,g.ArgumentPair<0 ? null : "sign",g.Sign));
                }
                code.Add(new KLEPInstruction(KLEPChunk.Bind,port.Id,port.Signed ? 1 : 0));
                code.Add(new KLEPInstruction(KLEPChunk.Invoke));
                if (g.ConditionPair>=0)
                {
                    Compare(g.ConditionPair);
                    code.Add(new KLEPInstruction(KLEPChunk.Repeat,Tests[g.Test],start[Math.Max(0,i-g.Back)]));
                }
                if (code.Count>KLEPChunkSearch.MaxLength) return null;
            }
            return code.ToArray();
        }

        private Candidate Evaluate(Gene[] genes)
        {
            var code=Compile(genes);
            if (code==null) return null;
            var candidate=new Candidate { Genes=genes, Code=code };
            var residuals = new Dictionary<(string,long),int>();
            for (int i=0; i<model.Cases.Count; i++)
            {
                var example=model.Cases[i];
                model.Reset(example.start);
                var frame=new KLEPAssembledProgram.Frame();
                var trace=new KLEPProgramRun(example.start);
                int before=work.Calls;
                var error=KLEPAssembledProgram.Advance(code,0,ref frame,trace,model,NoFields,work);
                candidate.Calls+=work.Calls-before;
                if (error!=null)
                {
                    if (work.Spent) return null;
                    continue;
                }
                candidate.Finished++;
                // Match all observed fields, including unchanged properties.
                if (!same.Equals(trace.Final,example.end))
                {
                    if (Residual(trace.Final,example.end,out var key))
                    {
                        residuals.TryGetValue(key,out int n);
                        residuals[key]=n+1;
                        candidate.Consistent=Math.Max(candidate.Consistent,n+1);
                    }
                    continue;
                }
                candidate.Matches++;
                candidate.Coverage |= 1UL<<i;
            }
            work.BestMatches=Math.Max(work.BestMatches,candidate.Matches);
            return candidate;
        }

        private static bool Residual(KLEPKeyPayload actual,KLEPKeyPayload target,out (string,long) key)
        {
            key=default;
            if (actual.Count!=target.Count) return false;
            foreach (var field in actual.Fields)
            {
                if (!target.TryGetValue(field.Name,out var desired)) return false;
                if (field.Value.Equals(desired)) continue;
                if (key.Item1!=null || !field.Value.TryGetInteger(out long a) || !desired.TryGetInteger(out long b))
                    return false;
                try { key=(field.Name,checked(b-a)); }
                catch (OverflowException) { return false; }
            }
            return key.Item1!=null;
        }

        private static int Compare(Candidate a,Candidate b)
        {
            int result=b.Rank.CompareTo(a.Rank);
            if (result==0) result=b.Matches.CompareTo(a.Matches);
            if (result==0) result=b.Finished.CompareTo(a.Finished);
            if (result==0) result=a.Calls.CompareTo(b.Calls);
            if (result==0) result=a.Code.Length.CompareTo(b.Code.Length);
            return result;
        }

        private bool Survives(Candidate candidate)
        {
            if (candidate==null || candidate.Matches!=model.Cases.Count) return false;
            foreach (var example in model.Challenges)
            {
                model.Reset(example.start);
                var frame=new KLEPAssembledProgram.Frame();
                var run=new KLEPProgramRun(example.start);
                var error=KLEPAssembledProgram.Advance(candidate.Code,0,ref frame,run,model,NoFields,work);
                if (error!=null || !same.Equals(run.Final,example.end))
                {
                    work.ChallengeFailures++;
                    return false;
                }
            }
            return true;
        }

        // Both samplers have the same chance to remove an unnecessary
        // instruction block. Shrinking counts against the same work caps.
        private KLEPAssembledProgram Shrink(Candidate winner)
        {
            for (int i=winner.Genes.Length-1; i>=0 && winner.Genes.Length>1 && !work.Spent; i--)
            {
                var smaller=Evaluate(winner.Genes.Where((_,index)=>index!=i).ToArray());
                if (Survives(smaller) && Compare(smaller,winner)<0) winner=smaller;
            }
            return new KLEPAssembledProgram(winner.Code,NoFields);
        }

        internal KLEPAssembledProgram Search()
        {
            if (model.Cases.Count==0 || ports.Length==0) return null;
            bool evolve=work.Limits.Strategy==KLEPFragmentSearch.Genetic;
            var parents=new List<Candidate>();
            Gene[] Select() => parents[Math.Min(random.Next(parents.Count),random.Next(parents.Count))].Genes;
            // Bound malformed/overlong genomes separately from the VM budget.
            int attempts=0;
            while (!work.Spent && attempts<work.Limits.Instructions)
            {
                work.Generations++;
                var pool=new List<Candidate>(parents);
                for (int i=0; i<Population && !work.Spent && attempts<work.Limits.Instructions; i++)
                {
                    attempts++;
                    Gene[] genes;
                    KLEPProposalSource source;
                    if (!evolve || parents.Count==0 || random.Next(5)==0)
                    {
                        source=KLEPProposalSource.Sample;
                        genes=Sample();
                    }
                    else if (random.Next(3)==0)
                    {
                        source=KLEPProposalSource.Crossover;
                        genes=Cross(Select(),Select());
                    }
                    else
                    {
                        source=KLEPProposalSource.Mutation;
                        genes=Mutate(Select());
                    }
                    work.Candidates++;
                    var candidate=Evaluate(genes);
                    if (candidate==null) continue;
                    if (Survives(candidate))
                    {
                        work.LastDraftSource=source;
                        return Shrink(candidate);
                    }
                    pool.Add(candidate);
                }
                if (!evolve) continue;
                pool.Sort(Compare);
                // Keep different successful subsets available for recombination.
                parents=pool.GroupBy(c=>c.Coverage).SelectMany(group=>group.Take(3))
                    .OrderByDescending(c=>c.Rank).Take(Population/2).ToList();
            }
            return null;
        }
    }
}
