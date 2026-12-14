// DeltaChat for Windows 10 Mobile - a Delta Chat client built on the Miranda NG DeltaChat protocol.
// Copyright (C) 2026
//
// This program is free software; you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation; either version 2 of the License, or (at your option) any later
// version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program; see the LICENSE file. If not, see <https://www.gnu.org/licenses/>.

// Autocrypt Level 1: the header (section 2.1), the peer state update rules (2.3) and the
// gossip carried inside encrypted group messages (2.2). What is remembered per address is
// in Model.Peerstate; this file holds the rules for changing it and for choosing the key
// to encrypt to.
using System;
using System.Collections.Generic;
using System.Text;
using DeltaChat.Core.Model;
using DeltaChat.Core.Pgp;

namespace DeltaChat.Core.Autocrypt
{
    public sealed class AutocryptHeader
    {
        public string Addr;
        public PreferEncrypt Prefer = PreferEncrypt.NoPreference;
        public byte[] KeyData;
        public PgpKeyRing Key;
        public bool Verified;                 // the _verified=1 gossip extension

        // addr=...; [prefer-encrypt=mutual;] keydata=<base64>. An unknown attribute whose
        // name does not start with "_" makes the header invalid, as the spec requires.
        public static AutocryptHeader Parse(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            AutocryptHeader h = new AutocryptHeader();
            foreach (string rawPart in value.Split(';'))
            {
                string part = rawPart.Trim();
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                if (eq <= 0) return null;
                string name = part.Substring(0, eq).Trim().ToLowerInvariant();
                string val = part.Substring(eq + 1).Trim();
                switch (name)
                {
                    case "addr":
                        h.Addr = Mime.MailAddress.Normalize(val);
                        break;
                    case "prefer-encrypt":
                        if (val.ToLowerInvariant() == "mutual") h.Prefer = PreferEncrypt.Mutual;
                        break;
                    case "keydata":
                        {
                            StringBuilder sb = new StringBuilder(val.Length);
                            foreach (char c in val) if (!char.IsWhiteSpace(c)) sb.Append(c);
                            try { h.KeyData = Convert.FromBase64String(sb.ToString()); }
                            catch (FormatException) { return null; }
                            break;
                        }
                    case "_verified":
                        h.Verified = val == "1";
                        break;
                    default:
                        if (!name.StartsWith("_", StringComparison.Ordinal)) return null;
                        break;
                }
            }
            if (string.IsNullOrEmpty(h.Addr) || h.KeyData == null || h.KeyData.Length == 0) return null;
            try
            {
                h.Key = PgpKeyRing.ParsePublic(h.KeyData);
                if (h.Key.GetEncryptionKey() == null) return null;      // a key we cannot use
            }
            catch (Exception) { return null; }
            return h;
        }

        public static string Format(string addr, bool preferMutual, byte[] keyData)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("addr=").Append(addr).Append(';');
            if (preferMutual) sb.Append(" prefer-encrypt=mutual;");
            sb.Append(" keydata=");
            // Broken into 76-character pieces so the folded header lines stay short.
            string b64 = Convert.ToBase64String(keyData);
            for (int i = 0; i < b64.Length; i += 76)
                sb.Append(' ').Append(b64, i, Math.Min(76, b64.Length - i));
            return sb.ToString();
        }

        public static string FormatGossip(string addr, byte[] keyData, bool verified)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("addr=").Append(addr).Append(';');
            if (verified) sb.Append(" _verified=1;");
            sb.Append(" keydata=");
            string b64 = Convert.ToBase64String(keyData);
            for (int i = 0; i < b64.Length; i += 76)
                sb.Append(' ').Append(b64, i, Math.Min(76, b64.Length - i));
            return sb.ToString();
        }
    }

    public static class PeerstateRules
    {
        // A message from the peer with a valid header (Autocrypt 2.3, "update rules").
        public static bool ApplyHeader(Peerstate p, AutocryptHeader h, DateTime effectiveDate)
        {
            if (effectiveDate <= p.LastSeenAutocrypt && p.PublicKey != null) return false;
            bool changed = false;
            if (effectiveDate > p.LastSeen) { p.LastSeen = effectiveDate; changed = true; }
            p.LastSeenAutocrypt = effectiveDate;
            if (p.Prefer != h.Prefer) { p.Prefer = h.Prefer; changed = true; }
            string fp = h.Key.FingerprintHex;
            if (p.PublicKey == null || p.PublicKeyFingerprint != fp || !Bytes.Equal(p.PublicKey, h.KeyData))
            {
                p.PublicKey = h.KeyData;
                p.PublicKeyFingerprint = fp;
                changed = true;
            }
            return changed;
        }

        // A message from the peer without a header: after the last one with a header, the
        // preference becomes "reset" - the peer may have moved to a client without Autocrypt.
        public static bool ApplyNoHeader(Peerstate p, DateTime effectiveDate)
        {
            if (effectiveDate <= p.LastSeen) return false;
            p.LastSeen = effectiveDate;
            if (effectiveDate > p.LastSeenAutocrypt && p.PublicKey != null && p.Prefer != PreferEncrypt.Reset)
            {
                p.Prefer = PreferEncrypt.Reset;
            }
            return true;
        }

        // Autocrypt-Gossip inside an encrypted message from someone else.
        public static bool ApplyGossip(Peerstate p, AutocryptHeader h, DateTime effectiveDate)
        {
            if (effectiveDate <= p.GossipTimestamp && p.GossipKey != null) return false;
            p.GossipTimestamp = effectiveDate;
            if (p.GossipKey == null || !Bytes.Equal(p.GossipKey, h.KeyData))
            {
                p.GossipKey = h.KeyData;
                p.GossipKeyFingerprint = h.Key.FingerprintHex;
                return true;
            }
            return false;
        }

        // The key to encrypt to this peer with, or null. In a protected chat only the
        // verified key counts; otherwise the directly announced key beats gossip.
        public static PgpKeyRing KeyForEncryption(Peerstate p, bool verifiedOnly)
        {
            if (p == null) return null;
            byte[] data = null;
            if (verifiedOnly) data = p.VerifiedKey;
            else data = p.PublicKey ?? p.VerifiedKey ?? p.GossipKey;
            if (data == null) return null;
            try
            {
                PgpKeyRing ring = PgpKeyRing.ParsePublic(data);
                return ring.GetEncryptionKey() != null ? ring : null;
            }
            catch (Exception) { return null; }
        }

        // Every key the peer is known by, for verifying signatures: verified, announced,
        // gossiped.
        public static List<PgpKeyRing> AllKeys(Peerstate p)
        {
            List<PgpKeyRing> list = new List<PgpKeyRing>();
            if (p == null) return list;
            foreach (byte[] data in new[] { p.VerifiedKey, p.PublicKey, p.GossipKey })
            {
                if (data == null) continue;
                try { list.Add(PgpKeyRing.ParsePublic(data)); } catch (Exception) { }
            }
            return list;
        }

        public static bool HasKey(Peerstate p)
        {
            return p != null && (p.PublicKey != null || p.VerifiedKey != null || p.GossipKey != null);
        }
    }
}
