using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace JpT.NuclearOption.VortexConventional
{
    // Immutable after construction. Only matching network content grants admission.
    // Diagnostics walk a single branch after rejection, never the full catalog.
    internal sealed class Fs20Manifest
    {
        const int Fanout = 16, Width = 32;
        internal const int PageSize = Fanout * Width;
        internal readonly byte[] Digest;
        readonly List<byte[][]> levels = new List<byte[][]>();
        readonly string[] labels;

        internal Fs20Manifest(List<KeyValuePair<string,string>> rows)
        {
            if (rows.Count == 0 || rows.Count > 65536) throw new InvalidOperationException("FS-20 network catalog outside diagnostic limits.");
            labels = new string[rows.Count];
            using (var sha = SHA256.Create())
            {
                var level = new byte[rows.Count][];
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    level[i] = sha.ComputeHash(Encoding.UTF8.GetBytes(row.Key + "\0" + row.Value));
                    labels[i] = Clean(row.Key, 91) + " #" + BitConverter.ToString(level[i], 0, 5).Replace("-", "");
                }
                for (int h = 0; h < 4; h++)
                {
                    levels.Add(level);
                    var up = new byte[(level.Length + Fanout - 1) / Fanout][];
                    for (int i = 0; i < up.Length; i++) up[i] = sha.ComputeHash(Page(h,i));
                    level = up;
                }
                Digest = level[0];
            }
        }

        // Never display rich text, paths, control characters or arbitrary peer data.
        internal static string Clean(string text, int limit)
        {
            var result = new StringBuilder();
            foreach (char ch in text)
            {
                if (result.Length >= limit) break;
                result.Append((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') ||
                    (ch >= '0' && ch <= '9') || " ._:-#()[]+".IndexOf(ch) >= 0 ? ch : '_');
            }
            return result.ToString();
        }

        internal string Describe(int index) => index >= labels.Length ? "end of catalog" : labels[index];

        byte[] Page(int height, int index)
        {
            var bytes = new byte[PageSize];
            var level = levels[height];
            for (int i = 0; i < Fanout && index * Fanout + i < level.Length; i++)
                Buffer.BlockCopy(level[index * Fanout + i], 0, bytes, i * Width, Width);
            return bytes;
        }

        internal sealed class Difference
        {
            readonly Fs20Manifest local;
            readonly byte[] nonce;
            int height = 3, index;
            internal bool Done => height < 0;
            internal string Label => Done ? local.Describe(index) : "comparison incomplete";
            internal Difference(Fs20Manifest local, byte[] nonce)
            {
                this.local = local;
                this.nonce = nonce;
            }

            VortexCompatibilityTransferRecordV01 Message(byte phase, byte[] extra) =>
                new VortexCompatibilityTransferRecordV01 { Protocol=Fs20NetworkPolicy.Protocol,
                    Phase=phase, Digest=local.Digest, Nonce=nonce, Detail=extra };

            bool Valid(VortexCompatibilityTransferRecordV01 message) =>
                message.Protocol == Fs20NetworkPolicy.Protocol && Fs20NetworkPolicy.Same(nonce, message.Nonce, 16) &&
                !Fs20NetworkPolicy.Same(local.Digest, message.Digest, 32);

            internal VortexCompatibilityTransferRecordV01 Query() =>
                Done ? Message(5, Encoding.ASCII.GetBytes(Label)) : Message(3, local.Page(height, index));

            internal bool Compare(VortexCompatibilityTransferRecordV01 query, out VortexCompatibilityTransferRecordV01 answer)
            {
                answer = default;
                if (!Valid(query) || Done || query.Phase != 3 || query.Detail?.Length != PageSize) return false;
                var ours = local.Page(height, index);
                int at = 0;
                while (at < PageSize && query.Detail[at] == ours[at]) at++;
                if (at == PageSize) return false;
                var child = (byte)(at / Width);
                index = index * Fanout + child;
                height--;
                var data = new byte[1 + (Done ? Label.Length : 0)];
                data[0] = child;
                if (Done) Encoding.ASCII.GetBytes(Label, 0, Label.Length, data, 1);
                answer = Message(4, data);
                return true;
            }

            internal bool Advance(VortexCompatibilityTransferRecordV01 answer, out string client)
            {
                client = null;
                if (!Valid(answer) || Done || answer.Phase != 4 || answer.Detail == null || answer.Detail.Length < 1 ||
                    answer.Detail.Length > 105 || answer.Detail[0] >= Fanout ||
                    ((height == 0) != (answer.Detail.Length > 1))) return false;
                index = index * Fanout + answer.Detail[0];
                height--;
                if (Done) client = Clean(Encoding.ASCII.GetString(answer.Detail, 1, answer.Detail.Length-1), 104);
                return true;
            }

            internal bool Finish(VortexCompatibilityTransferRecordV01 message, out string host)
            {
                host = null;
                if (!Valid(message) || !Done || message.Phase != 5 || message.Detail == null ||
                    message.Detail.Length < 1 || message.Detail.Length > 104) return false;
                host = Clean(Encoding.ASCII.GetString(message.Detail),104);
                return true;
            }
        }
    }
}

