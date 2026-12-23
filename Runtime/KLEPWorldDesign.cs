using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Community
{
    public enum KLEPRoute { Personal, Objects, Tools, Books, Peers, Communities, Search, Composition }
    public enum KLEPRouteResult { Unknown, Unavailable, Exhausted, Pending, CutShort, Solved }
    public enum KLEPGap { Unknown, MissingAbility, Stock, Lock, Progression, Forbidden, Solved }
    public enum KLEPReach { Requester, Communities, World }
    public enum KLEPVisibility { OnRequest, Immediate }

    /// <summary>Trusted local evidence only. This report never goes to the provider.</summary>
    public sealed class KLEPReview
    {
        public KLEPGap Gap { get; }
        public bool Legitimate { get; }
        public bool Voluntary { get; }
        private readonly Dictionary<KLEPRoute, (KLEPRouteResult Result, string Reason)> routes = new();

        public KLEPReview(KLEPGap gap, bool legitimate, bool voluntary)
        {
            Gap = gap;
            Legitimate = legitimate;
            Voluntary = voluntary;
        }

        public KLEPReview Record(KLEPRoute route, KLEPRouteResult result, string reason)
        {
            if (!Enum.IsDefined(typeof(KLEPRoute), route)) throw new ArgumentException(nameof(route));
            routes.Add(route, (result, KLEPContract.Name(reason)));
            return this;
        }

        public (KLEPRouteResult Result, string Reason) Evidence(KLEPRoute route) =>
            routes.TryGetValue(route, out var row) ? row : default;

        public bool Exhausted
        {
            get
            {
                if (Gap != KLEPGap.MissingAbility || !Legitimate || !Voluntary) return false;
                foreach (KLEPRoute route in Enum.GetValues(typeof(KLEPRoute)))
                {
                    var result = Evidence(route).Result;
                    if (result == KLEPRouteResult.Exhausted) continue;
                    if (result != KLEPRouteResult.Unavailable || route == KLEPRoute.Search ||
                        route == KLEPRoute.Composition || route == KLEPRoute.Personal) return false;
                }
                return true;
            }
        }
    }

    /// <summary>Only this immutable projection crosses the provider boundary.
    /// Field and operation names have semantics fixed by the design revision.</summary>
    public sealed class KLEPDesignPrompt
    {
        public string Ability { get; }
        public string Version { get; }
        public string Design { get; }
        public string Preprompt { get; }
        public IReadOnlyList<string> Inputs { get; }
        public IReadOnlyList<string> Outputs { get; }
        public IReadOnlyList<string> Effects { get; }
        public IReadOnlyList<string> Operations { get; }
        public string PrivateContext { get; }

        public KLEPDesignPrompt(string ability, string version, string design, string preprompt,
            string[] inputs, string[] outputs, string[] effects, string[] operations, string privateContext = null)
        {
            Ability = KLEPContract.Name(ability);
            Version = KLEPContract.Name(version);
            Design = KLEPContract.Name(design);
            Preprompt = Guidance(preprompt);
            Inputs = KLEPContract.Set(inputs);
            Outputs = KLEPContract.Set(outputs, true);
            Effects = KLEPContract.Set(effects);
            Operations = KLEPContract.Set(operations, true);
            PrivateContext = privateContext == null ? null : Guidance(privateContext);
        }

        private static string Guidance(string value) =>
            !string.IsNullOrWhiteSpace(value) && value.Length <= 4096 ? value : throw new ArgumentException(nameof(value));
    }

    /// <summary>One exact, canonical design request. Dependency IDs include the parent content and rights.</summary>
    public sealed class KLEPContract
    {
        public KLEPDesignPrompt Prompt { get; }
        public KLEPReach Reach { get; }
        public KLEPVisibility Visibility { get; }
        public IReadOnlyList<string> Audience { get; }
        public IReadOnlyList<string> Dependencies { get; }
        public string Id { get; }

        public KLEPContract(KLEPDesignPrompt prompt, KLEPReach reach, KLEPVisibility visibility,
            string[] audience = null, string[] dependencies = null)
        {
            Prompt = prompt ?? throw new ArgumentNullException(nameof(prompt));
            Reach = reach;
            Visibility = visibility;
            Audience = Set(audience ?? Array.Empty<string>());
            Dependencies = Set(dependencies ?? Array.Empty<string>());
            if (!Enum.IsDefined(typeof(KLEPReach), reach) || !Enum.IsDefined(typeof(KLEPVisibility), visibility) ||
                (reach == KLEPReach.Requester && Audience.Count != 1) ||
                (reach == KLEPReach.Communities && Audience.Count == 0) ||
                (reach == KLEPReach.World && Audience.Count != 0) ||
                (prompt.PrivateContext != null && reach != KLEPReach.Requester) ||
                Dependencies.Any(x => x.Length != 64))
                throw new ArgumentException("Invalid scope or dependency.");
            Id = Digest(Write);
        }

        internal bool Covers(KLEPContract child) =>
            Prompt.Design == child.Prompt.Design &&
            (Visibility == KLEPVisibility.Immediate || child.Visibility == KLEPVisibility.OnRequest) &&
            (Reach == KLEPReach.World || (Reach == child.Reach && child.Audience.All(Audience.Contains)));

        internal static string Name(string name) =>
            BookFormat.Valid(name) ? name : throw new ArgumentException("Invalid or missing name.");

        internal static IReadOnlyList<string> Set(string[] names, bool required = false)
        {
            if (names == null || names.Length > 64 || (required && names.Length == 0))
                throw new ArgumentException("Invalid list length.");
            var sorted = names.Select(Name).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (sorted.Distinct().Count() != sorted.Length) throw new ArgumentException("Duplicate name.");
            return Array.AsReadOnly(sorted);
        }

        internal static string Digest(Action<BinaryWriter> write)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(BookFormat.Save(10, write))).Replace("-", "");
        }

        internal void Write(BinaryWriter writer)
        {
            void List(IReadOnlyList<string> names)
            {
                writer.Write((byte)names.Count);
                foreach (var name in names) writer.Write(name);
            }
            var p = Prompt;
            writer.Write(p.Ability);
            writer.Write(p.Version);
            writer.Write(p.Design);
            writer.Write(p.Preprompt);
            List(p.Inputs);
            List(p.Outputs);
            List(p.Effects);
            List(p.Operations);
            writer.Write(p.PrivateContext ?? "");
            writer.Write((byte)Reach);
            writer.Write((byte)Visibility);
            List(Audience);
            List(Dependencies);
        }

        internal static KLEPContract Read(BinaryReader r)
        {
            string[] List() => Enumerable.Range(0, r.ReadByte()).Select(_ => BookFormat.Name(r)).ToArray();
            string ability = BookFormat.Name(r), version = BookFormat.Name(r), design = BookFormat.Name(r);
            string preprompt = r.ReadString();
            var inputs = List();
            var outputs = List();
            var effects = List();
            var operations = List();
            var context = r.ReadString();
            return new KLEPContract(new KLEPDesignPrompt(ability, version, design, preprompt,
                inputs, outputs, effects, operations, context.Length == 0 ? null : context),
                (KLEPReach)r.ReadByte(), (KLEPVisibility)r.ReadByte(), List(), List());
        }
    }

    public sealed class KLEPNeed
    {
        public KLEPNeuron Requester { get; }
        public string Owner => Requester.StableId;
        public string Goal { get; }
        public string Circumstances { get; }
        public KLEPContract Contract { get; }

        public KLEPNeed(KLEPNeuron requester, string goal, string circumstances, KLEPContract contract)
        {
            Requester = requester ?? throw new ArgumentNullException(nameof(requester));
            KLEPContract.Name(Owner);
            Goal = KLEPContract.Name(goal);
            Circumstances = KLEPContract.Name(circumstances);
            Contract = contract ?? throw new ArgumentNullException(nameof(contract));
        }
    }

    /// <summary>All callbacks are trusted, synchronous and side-effect free. Fail closed on unknown facts.
    /// Review must inspect local, permitted evidence anew. Approve applies the exact preprompt and game rules.</summary>
    public abstract class KLEPWorldPolicy
    {
        public abstract KLEPReview Review(KLEPNeed need, long now);
        public abstract bool Approve(KLEPNeed need, KLEPReview review, long now);
        public abstract bool Current(KLEPContract contract);
        public abstract bool Permitted(string owner, KLEPContract contract);
        public abstract IReadOnlyList<KLEPProcedureTest> Tests(KLEPContract contract);
        /// <summary>Opt in to a shared, live membership authority. Use it for every
        /// Community scope. A null roster preserves the previous Member callback.</summary>
        public virtual KLEPCommunityRoster Roster => null;
        public virtual bool Member(string owner, string community) => false;
        /// <summary>Explicitly permit a minimal fact from this member and community.
        /// This callback is independent of contract and catalogue permissions.</summary>
        public virtual bool MayDisclose(string owner, string community, KLEPWorldFact fact) => false;
        public virtual bool MayTeach(string sender, string receiver, KLEPContract contract) => false;
    }
}
