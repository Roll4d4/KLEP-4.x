using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Roll4d4.Klep.Discovery
{
    public sealed partial class KLEPAssembledProgram
    {
        // The character save owns versioning and the checksum. No device,
        // demonstrations, mutable interpreter frame or host callbacks are saved.
        private const int MaxProtected = 256, MaxIdBytes = 1024;
        private static readonly Encoding IdEncoding = new UTF8Encoding(false, true);

        // Matching a port permits a trial. Its effects still have to be observed.
        public bool Supports(IReadOnlyList<KLEPFragmentPort> ports)
        {
            if (ports == null) return false;
            foreach (var op in Instructions)
            {
                if (op.Op != KLEPChunk.Bind) continue;
                bool found = false;
                foreach (var port in ports)
                {
                    if (port.Id != op.Id) continue;
                    if (port.Signed != (op.Operand == 1)) return false;
                    found = true;
                }
                if (!found) return false;
            }
            return true;
        }

        internal void WriteTo(BinaryWriter w)
        {
            ValidateCode(Instructions);
            if (held.Length > MaxProtected) throw new InvalidDataException("Too many protected fields.");
            w.Write((ushort)held.Length);
            foreach (string name in held) WriteId(w, name);
            w.Write((byte)Instructions.Count);
            foreach (var op in Instructions)
            {
                w.Write((byte)op.Op);
                w.Write(checked((sbyte)op.Operand));
                if (op.Id == null) w.Write((ushort)0);
                else WriteId(w, op.Id);
            }
        }

        internal static KLEPAssembledProgram ReadFrom(BinaryReader r)
        {
            int count = r.ReadUInt16();
            if (count > MaxProtected) throw new InvalidDataException("Too many protected fields.");
            var fields = new string[count];
            for (int i = 0; i < count; ++i) fields[i] = ReadId(r, false);
            int length = r.ReadByte();
            if (length < 1 || length > KLEPChunkSearch.MaxLength)
                throw new InvalidDataException("Invalid program length.");
            var code = new KLEPInstruction[length];
            for (int i = 0; i < length; ++i)
            {
                var op = (KLEPChunk)r.ReadByte();
                int operand = r.ReadSByte();
                code[i] = new KLEPInstruction(op, ReadId(r, true), operand);
            }
            ValidateCode(code);
            return new KLEPAssembledProgram(code, fields);
        }

        private static void WriteId(BinaryWriter w, string id)
        {
            if (string.IsNullOrWhiteSpace(id) || IdEncoding.GetByteCount(id) > MaxIdBytes)
                throw new InvalidDataException("Invalid program identifier.");
            byte[] bytes = IdEncoding.GetBytes(id);
            w.Write((ushort)bytes.Length);
            w.Write(bytes);
        }

        private static string ReadId(BinaryReader r, bool optional)
        {
            int length = r.ReadUInt16();
            if (optional && length == 0) return null;
            if (length > MaxIdBytes) throw new InvalidDataException("Program identifier too long.");
            byte[] bytes = r.ReadBytes(length);
            if (bytes.Length != length) throw new InvalidDataException("Truncated program identifier.");
            string id = IdEncoding.GetString(bytes);
            if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Empty program identifier.");
            return id;
        }

        // Match KLEPChunkSearch.Options. A backward jump must include a call.
        // The interpreter still enforces its step and device limits at runtime.
        private static void ValidateCode(IReadOnlyList<KLEPInstruction> code)
        {
            if (code.Count < 1 || code.Count > KLEPChunkSearch.MaxLength)
                throw new InvalidDataException("Invalid program length.");
            bool a = false, b = false, compared = false, bound = false, signed = false, argument = false;
            int lastCall = -1;
            for (int i = 0; i < code.Count; ++i)
            {
                var op = code[i];
                int n = op.Operand;
                bool plain = op.Id == null && n == 0;
                switch (op.Op)
                {
                    case KLEPChunk.Read when op.Id != null && n == 0: a = true; break;
                    case KLEPChunk.Read when op.Id != null && n == 1 && a: b = true; break;
                    case KLEPChunk.Compare when plain && a && b: compared = true; break;
                    case KLEPChunk.Transform when (n == 1 || n == -1) &&
                        (op.Id == null || op.Id == "sign" && compared):
                        argument = true;
                        break;
                    case KLEPChunk.Bind when op.Id != null && (n == 0 || n == 1):
                        bound = true;
                        signed = n == 1;
                        break;
                    case KLEPChunk.Invoke when plain && bound && (!signed || argument): lastCall = i; break;
                    case KLEPChunk.Observe when plain && lastCall >= 0: break;
                    case KLEPChunk.Repeat when compared && n >= 0 && n <= lastCall &&
                        (op.Id is "ne" or "eq" or "lt" or "gt"): break;
                    default: throw new InvalidDataException("Invalid assembled instruction at " + i);
                }
            }
            var last = code[code.Count - 1].Op;
            if (last != KLEPChunk.Invoke && last != KLEPChunk.Repeat)
                throw new InvalidDataException("Incomplete assembled program.");
        }
    }
}
