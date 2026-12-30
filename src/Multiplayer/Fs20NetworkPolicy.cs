using System;

namespace JpT.NuclearOption.VortexConventional
{
    internal struct VortexCompatibilityTransferRecordV01
    {
        internal const int Length = 54;
        internal byte Protocol, Phase, Flaps;
        internal ushort Variants;
        internal bool Stock;
        internal byte[] Digest, Nonce, Detail;
        internal byte[] Encode()
        {
            if (Digest == null || Digest.Length != 32 || Nonce == null || Nonce.Length != 16 || Phase > 5 || Flaps > 3 || Variants > Fs20VariantPolicy.All)
                throw new FormatException("Invalid FS-20 compatibility packet.");
            var bytes = new byte[Length];bytes[0] = Protocol;bytes[1] = Phase;bytes[2] = Stock ? (byte)1 : (byte)0;bytes[3] = Flaps;
            bytes[52] = (byte)(Variants & 0xff);bytes[53] = (byte)(Variants >> 8);
            Buffer.BlockCopy(Digest, 0, bytes, 4, 32);Buffer.BlockCopy(Nonce, 0, bytes, 36, 16);
            return bytes;
        }
        internal static VortexCompatibilityTransferRecordV01 Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length != Length || bytes[1] > 5 || bytes[2] > 1 || bytes[3] > 3 || ((bytes[52] | (bytes[53] << 8)) & ~Fs20VariantPolicy.All) != 0)
                throw new FormatException("Invalid FS-20 compatibility packet.");
            var message = new VortexCompatibilityTransferRecordV01 { Protocol = bytes[0], Phase = bytes[1], Stock = bytes[2] != 0, Flaps = bytes[3], Variants = (ushort)(bytes[52] | (bytes[53] << 8)), Digest = new byte[32], Nonce = new byte[16] };
            Buffer.BlockCopy(bytes, 4, message.Digest, 0, 32);Buffer.BlockCopy(bytes, 36, message.Nonce, 0, 16);
            return message;
        }
    }

    internal static class Fs20NetworkPolicy
    {
        internal const byte Protocol = 7;
        internal const int TimeoutMilliseconds = 10000;
        internal const string Mismatch = "FS-20 compatibility mismatch. Match the family ZIP, Blueprinter, aircraft, weapons and load order.";
        internal static bool Same(byte[] a, byte[] b, int size)
        {
            if (a == null || b == null || a.Length != size || b.Length != size) return false;
            int difference = 0;
            for (int i = 0; i < size; i++) difference |= a[i] ^ b[i];
            return difference == 0;
        }

        internal sealed class Peer
        {
            private readonly byte[] signature;
            private byte[] challenge;
            private bool stock;
            private byte flaps;
            private ushort variants;
            internal bool HelloReceived { get; private set; }
            internal bool NativeAuthenticated { get; private set; }
            internal bool OfferSent { get; private set; }
            internal bool Accepted { get; private set; }
            internal string Failure { get; private set; }
            internal Peer(byte[] signature) { this.signature = (byte[])signature.Clone(); }
            internal bool Hello(byte protocol, byte[] remote)
            {
                if (Failure != null) return false;
                if (protocol != Protocol || !Same(signature, remote, 32)) return Reject(Mismatch);
                HelloReceived = true;
                return true;
            }
            internal void NativeResult(bool success)
            {
                if (!success) { Reject("Native game authentication failed."); return; }
                NativeAuthenticated = true;
            }
            internal bool Offer(byte[] nonce, bool sharedStock, byte flapMode, ushort variantMask = Fs20VariantPolicy.All)
            {
                if (Failure != null || !NativeAuthenticated || !HelloReceived || OfferSent || nonce == null || nonce.Length != 16 || flapMode > 3 || variantMask > Fs20VariantPolicy.All) return false;
                challenge = (byte[])nonce.Clone();stock = sharedStock;flaps = flapMode;variants = variantMask;OfferSent = true;
                return true;
            }
            internal bool Acknowledge(byte protocol, byte[] remote, byte[] nonce, bool sharedStock, byte flapMode, ushort variantMask = Fs20VariantPolicy.All)
            {
                if (Failure != null) return false;
                if (!NativeAuthenticated || !OfferSent || protocol != Protocol || !Same(signature, remote, 32) || !Same(challenge, nonce, 16) || stock != sharedStock || flaps != flapMode || variants != variantMask)
                    return Reject("FS-20 session acknowledgement is invalid.");
                Accepted = true;
                return true;
            }
            internal bool Reject(string reason) { Failure = reason;Accepted = false;return false; }
        }

        internal sealed class ClientPolicy
        {
            private byte[] signature;
            internal bool OfferReceived { get; private set; }
            internal bool Active { get; private set; }
            internal bool SharedStock { get; private set; }
            internal byte FlapMode { get; private set; }
            internal ushort Variants { get; private set; } = Fs20VariantPolicy.All;
            internal byte[] Nonce { get; private set; }
            internal void Begin(byte[] digest)
            {
                Reset();signature = (byte[])digest.Clone();
            }
            internal bool Offer(byte protocol, byte[] remote, byte[] nonce, bool stock, byte flaps, ushort variants = Fs20VariantPolicy.All)
            {
                if (Active || OfferReceived || protocol != Protocol || !Same(signature, remote, 32) || nonce == null || nonce.Length != 16 || flaps > 3 || variants > Fs20VariantPolicy.All) return false;
                Nonce = (byte[])nonce.Clone();SharedStock = stock;FlapMode = flaps;Variants = variants;OfferReceived = true;
                return true;
            }
            internal bool Authenticate(bool nativeSuccess)
            {
                Active = nativeSuccess && OfferReceived;
                return Active;
            }
            internal void Reset()
            {
                signature = null;Nonce = null;OfferReceived = Active = SharedStock = false;FlapMode = 0;Variants = Fs20VariantPolicy.All;
            }
        }
    }
}
