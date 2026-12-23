using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Roll4d4.Klep.Memory;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Planning;

namespace Roll4d4.Klep
{
    public sealed partial class KLEPCharacter
    {
        private const string LearningFormat = "KLEP.learning";
        private const int LearningVersion = 7;
        private const int WithReplyArchive = 8;
        internal KLEPInquiryPortfolio SavedInquiries { get; set; }
        private const int DigestSize = 32;
        private const int MaxLearningBytes = 64 * 1024 * 1024;

        // A save is data only. The host supplies the same character definition,
        // registered behaviors and world Keys separately. No execution on load.
        public byte[] SaveLearning()
        {
            if (stepping || Neuron.CycleIndex != Memory.Tick)
                throw new InvalidOperationException("Save learning between completed character decisions.");
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data, new UTF8Encoding(false, true), true);
            writer.Write(LearningFormat);
            // Keep earlier formats byte-compatible for hosts using the original policies.
            var planner = Agent.GuidanceObserver as KLEPPlanner;
            bool plan = planner?.PersistsLearning == true;
            bool extended = plan || SavedInquiries != null || SearchReceipts>0;
            // Version 8 wraps an unchanged base layout, including its optional module flags.
            if (ReplyArchive != null) writer.Write(WithReplyArchive);
            writer.Write(SearchHistory.HasReviews ? LearningVersion : SearchHistory.HasSources ? 6 :
                SearchReceipts>0 ? 5 : extended ? 4 : Routines == null ? 2 : 3);
            writer.Write(Neuron.StableId);
            writer.Write(Desires.DefinitionFingerprint);
            writer.Write(Ethics.EvaluatorId);
            writer.Write(Ethics.EvaluatorVersion);
            writer.Write(OutcomeEthics.EvaluatorId);
            writer.Write(OutcomeEthics.EvaluatorVersion);
            writer.Write(UseRelativeDesireScores);
            writer.Write(Exploration != null);
            Exploration?.WriteLearning(writer);
            Agent.WriteLearning(writer);
            Memory.WriteLearning(writer);
            writer.Write(LastEmotion != null);
            if (LastEmotion != null) MemoryCodec.WriteEmotion(writer, LastEmotion);
            Neuron.KeyManager.WriteLearning(writer);
            WriteCrossings(writer);
            if (extended)
            {
                writer.Write(Routines != null);
                writer.Write(plan);
                writer.Write(SavedInquiries != null);
            }
            Routines?.WriteLearning(writer);
            if (plan) planner.WriteLearning(writer);
            SavedInquiries?.WriteLearning(writer);
            if (SearchReceipts>0) SearchHistory.Write(writer);
            ReplyArchive?.Write(writer);
            writer.Flush();
            if (data.Length > MaxLearningBytes - DigestSize) throw new InvalidDataException("Learning save too large.");
            using var hash = SHA256.Create();
            writer.Write(hash.ComputeHash(data.GetBuffer(), 0, (int)data.Length));
            writer.Flush();
            return data.ToArray();
        }

        public static KLEPCharacter LoadLearning(byte[] bytes, Func<KLEPCharacter> createFresh)
        {
            if (createFresh == null) throw new ArgumentNullException(nameof(createFresh));
            if (bytes == null || bytes.Length <= DigestSize || bytes.Length > MaxLearningBytes)
                throw new InvalidDataException("Invalid learning save size.");
            int length = bytes.Length - DigestSize;
            using var hash = SHA256.Create();
            var digest = hash.ComputeHash(bytes, 0, length);
            for (int i = 0; i < DigestSize; i++)
                if (bytes[length + i] != digest[i]) throw new InvalidDataException("Learning save checksum failed.");

            using var data = new MemoryStream(bytes, 0, length, false);
            using var r = new BinaryReader(data, new UTF8Encoding(false, true));
            if (r.ReadString() != LearningFormat)
                throw new InvalidDataException("Unsupported learning save format.");
            int version = r.ReadInt32();
            bool archived = version == WithReplyArchive;
            if (archived) version = r.ReadInt32();
            if (version < 1 || version > LearningVersion)
                throw new InvalidDataException("Unsupported learning save format.");
            var actor = createFresh() ?? throw new InvalidOperationException("No character supplied.");
            if (actor.stepping || actor.Memory.Tick != 0 || actor.Neuron.CycleIndex != 0)
                throw new InvalidOperationException("Restore learning into a fresh character.");
            if (r.ReadString() != actor.Neuron.StableId || r.ReadString() != actor.Desires.DefinitionFingerprint ||
                r.ReadString() != actor.Ethics.EvaluatorId || r.ReadString() != actor.Ethics.EvaluatorVersion ||
                r.ReadString() != actor.OutcomeEthics.EvaluatorId || r.ReadString() != actor.OutcomeEthics.EvaluatorVersion)
                throw new InvalidDataException("Character or policy mismatch.");
            actor.UseRelativeDesireScores = r.ReadBoolean();
            if (r.ReadBoolean() != (actor.Exploration != null))
                throw new InvalidDataException("Exploration configuration mismatch.");
            actor.Exploration?.ReadLearning(r);
            actor.Agent.ReadLearning(r);
            actor.Memory.ReadLearning(r, actor.Neuron.CycleIndex);
            if (r.ReadBoolean()) actor.body.RestoreLatest(MemoryCodec.ReadEmotion(r));
            if (version >= 2)
            {
                actor.Neuron.KeyManager.ReadLearning(r);
                actor.ReadCrossings(r);
            }
            var planner = actor.Agent.GuidanceObserver as KLEPPlanner;
            bool routines = version == 3;
            bool plan = false, evidence = false;
            if (version >= 4)
            {
                routines = r.ReadBoolean();
                plan = r.ReadBoolean();
                evidence = r.ReadBoolean();
                if ((version==4 && !plan && !evidence) || routines != (actor.Routines != null) ||
                    plan != (planner?.PersistsLearning == true) || evidence != (actor.SavedInquiries != null))
                    throw new InvalidDataException("Learning module configuration mismatch.");
            }
            if (routines)
            {
                if (actor.Routines == null)
                    throw new InvalidDataException("Configure routine memory before restoring this character.");
                actor.Routines.ReadLearning(r);
            }
            if (plan) planner.ReadLearning(r);
            if (evidence) actor.SavedInquiries.ReadLearning(r);
            if (version>=5) actor.SearchHistory.Read(r,actor.Memory.Tick,version>=6,version>=7);
            if (actor.ReplyArchive != null && !actor.ReplyArchive.Empty)
                throw new InvalidOperationException("Restore into an empty reply archive.");
            if (archived)
            {
                if (actor.ReplyArchive == null)
                    throw new InvalidDataException("Configure the same personal reply archive before restoring.");
                actor.ReplyArchive.Read(r);
            }
            if (data.Position != length || actor.body.Tick < actor.Memory.Tick)
                throw new InvalidDataException("Invalid learning save contents.");
            return actor;
        }
    }
}
