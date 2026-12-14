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

// deltachat-core's mimeparser: one incoming message taken apart. Decrypts a PGP/MIME
// message with the account key, lets the protected headers inside override the outer
// ones, and extracts what the receiver decides on: addresses, the Autocrypt header and
// any gossip, the chat headers, the text, the attachments, and the special forms - read
// receipts, reactions, setup messages.
using System;
using System.Collections.Generic;
using System.Text;
using DeltaChat.Core.Autocrypt;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Model;
using DeltaChat.Core.Pgp;

namespace DeltaChat.Core.Sync
{
    internal sealed class ParsedMail
    {
        public MimeEntity Outer;
        public MimeEntity Inner;                 // the decrypted entity, or Outer

        public MailAddress From;
        public List<MailAddress> Recipients = new List<MailAddress>();
        public string RfcMsgId = "";
        public string InReplyTo = "";
        public List<string> References = new List<string>();
        public DateTime Date;
        public string Subject = "";

        public bool Encrypted;
        public bool SignatureValid;
        public PgpKeyRing Signer;
        public string DecryptError;

        public bool IsChatMessage;
        public AutocryptHeader Autocrypt;        // outer header, address matching From
        public List<AutocryptHeader> Gossip = new List<AutocryptHeader>();

        public string Text = "";
        public string Footer;                    // after "-- "
        public List<MimeEntity> Attachments = new List<MimeEntity>();
        public bool IsForwarded;
        public string ForwardedFrom;

        public bool IsMdn;
        public string MdnOriginalMid;
        public bool IsReaction;
        public bool IsSetupMessage;
        public string SetupMessageText;          // the armored payload

        // The address a read receipt should go to, if one was requested.
        public string MdnTo;

        public string Header(string name)
        {
            string v = Inner != null ? Inner.Header(name) : null;
            if (v == null && Outer != null) v = Outer.Header(name);
            return v;
        }

        public string HeaderText(string name)
        {
            return MimeCodec.DecodeHeaderText(Header(name));
        }

        // Group id from the header or from a Gr.<id>.<x>@ message id.
        public string GroupId
        {
            get
            {
                string g = Header("Chat-Group-ID");
                if (!string.IsNullOrEmpty(g)) return g.Trim();
                foreach (string mid in MidCandidates())
                {
                    string grp = GrpIdFromMid(mid);
                    if (grp != null) return grp;
                }
                return null;
            }
        }

        IEnumerable<string> MidCandidates()
        {
            if (!string.IsNullOrEmpty(RfcMsgId)) yield return RfcMsgId;
            if (!string.IsNullOrEmpty(InReplyTo)) yield return InReplyTo;
            foreach (string r in References) yield return r;
        }

        public static string GrpIdFromMid(string mid)
        {
            if (mid == null || !mid.StartsWith("Gr.", StringComparison.Ordinal)) return null;
            int dot = mid.IndexOf('.', 3);
            if (dot < 0) return null;
            string g = mid.Substring(3, dot - 3);
            if (g.Length < 11 || g.Length > 32) return null;
            foreach (char c in g) if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-')) return null;
            return g;
        }

        // ------------------------------------------------------------- parse
        public static ParsedMail Parse(DcContext ctx, byte[] raw)
        {
            ParsedMail pm = new ParsedMail();
            pm.Outer = MimeParser.Parse(raw);
            pm.Inner = pm.Outer;
            pm.From = MailAddress.ParseOne(pm.Outer.Header("From"));
            pm.RfcMsgId = StripAngle(pm.Outer.Header("Message-ID"));

            // The Autocrypt header is only ever the outer one, and only counts when its
            // address is the sender's.
            foreach (string v in pm.Outer.AllHeaders("Autocrypt"))
            {
                AutocryptHeader h = AutocryptHeader.Parse(v);
                if (h != null && pm.From != null && h.Addr == pm.From.Addr) { pm.Autocrypt = h; break; }
            }

            pm.Decrypt(ctx);
            pm.ReadHeaders();
            pm.ReadBody();
            return pm;
        }

        static string StripAngle(string s)
        {
            if (s == null) return "";
            s = s.Trim();
            if (s.StartsWith("<", StringComparison.Ordinal) && s.EndsWith(">", StringComparison.Ordinal)) s = s.Substring(1, s.Length - 2);
            return s.Trim();
        }

        void Decrypt(DcContext ctx)
        {
            MimeEntity enc = Outer.FirstPart("multipart", "encrypted");
            if (enc == null) return;
            string protocol = (enc.ContentParam("protocol") ?? "").ToLowerInvariant();
            if (protocol.Length > 0 && protocol != "application/pgp-encrypted") return;
            if (enc.Parts.Count < 2) { DecryptError = "Malformed encrypted message."; return; }

            MimeEntity payload = enc.Parts[1];
            Armor.Block block;
            try { block = Armor.Decode(Charsets.Latin1(payload.DecodedBody, 0, payload.DecodedBody.Length)); }
            catch (PgpException e) { DecryptError = e.Message; return; }
            if (block == null) { DecryptError = "No PGP message found."; return; }

            PgpSecretKeyRing own = ctx.SelfKey;
            if (own == null) { DecryptError = "No own key."; return; }

            List<PgpKeyRing> candidates = new List<PgpKeyRing>();
            if (From != null)
            {
                if (Autocrypt != null) candidates.Add(Autocrypt.Key);
                candidates.AddRange(PeerstateRules.AllKeys(ctx.Store.GetPeerstate(From.Addr)));
            }
            DecryptResult r;
            try { r = PgpMessage.Decrypt(block.Data, own, candidates); }
            catch (PgpException e)
            {
                // Not encrypted to our key. It may be a SecureJoin v3 handshake message,
                // symmetrically encrypted under a "securejoin/<fpr>/<auth>" shared secret.
                r = TrySecureJoinSymmetric(ctx, block.Data);
                if (r == null) { DecryptError = e.Message; return; }
            }
            catch (Exception e) { DecryptError = "Decryption failed: " + e.Message; return; }

            try
            {
                Encrypted = r.WasEncrypted;
                Inner = MimeParser.Parse(r.Plaintext);

                // Current Delta Chat sends its Autocrypt header only inside the encrypted
                // part. Read it from there, and let it verify the signature.
                if (Autocrypt == null && From != null)
                    foreach (string v in Inner.AllHeaders("Autocrypt"))
                    {
                        AutocryptHeader h = AutocryptHeader.Parse(v);
                        if (h != null && h.Addr == From.Addr) { Autocrypt = h; break; }
                    }
                if (!r.SignatureValid && Autocrypt != null) r.TryVerify(Autocrypt.Key);

                SignatureValid = r.SignatureValid;
                Signer = r.Signer;
                if (!SignatureValid && r.SignerKeyIds.Count > 0) SignerKeyIds = r.SignerKeyIds;
            }
            catch (Exception e) { DecryptError = "Decryption failed: " + e.Message; }
        }

        // Tries each outstanding SecureJoin shared secret against a message that is not
        // encrypted to our key; returns the first that decrypts, or null.
        static DecryptResult TrySecureJoinSymmetric(DcContext ctx, byte[] data)
        {
            foreach (string secret in ctx.SecureJoin.SharedSecrets())
            {
                try { DecryptResult r = PgpMessage.DecryptWithPassphrase(data, secret); if (r.WasEncrypted) return r; }
                catch (PgpException) { }
                catch (Exception) { }
            }
            return null;
        }

        public List<byte[]> SignerKeyIds = new List<byte[]>();

        void ReadHeaders()
        {
            // A protected From must agree with the outer one; otherwise it is ignored.
            MailAddress innerFrom = Inner != Outer ? MailAddress.ParseOne(Inner.Header("From")) : null;
            if (innerFrom != null && From != null && innerFrom.Addr == From.Addr && !string.IsNullOrEmpty(innerFrom.Name) && string.IsNullOrEmpty(From.Name))
                From.Name = innerFrom.Name;

            foreach (string name in new[] { "To", "Cc" })
            {
                string v = Outer.Header(name);
                if (Inner != Outer && Inner.Header(name) != null && !Inner.Header(name).Contains("hidden-recipients")) v = Inner.Header(name);
                if (v != null && v.IndexOf("hidden-recipients", StringComparison.OrdinalIgnoreCase) < 0) Recipients.AddRange(MailAddress.ParseList(v));
            }

            string innerMid = Inner != Outer ? StripAngle(Inner.Header("Message-ID")) : "";
            if (string.IsNullOrEmpty(RfcMsgId)) RfcMsgId = innerMid;

            InReplyTo = StripAngle(Header("In-Reply-To"));
            string refs = Header("References");
            if (!string.IsNullOrEmpty(refs))
                foreach (string r in refs.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    References.Add(StripAngle(r));

            DateTime d;
            if (MimeCodec.TryParseDate(Header("Date"), out d)) Date = d; else Date = DcContext.Now;
            if (Date > DcContext.Now.AddMinutes(1)) Date = DcContext.Now;

            Subject = HeaderText("Subject") ?? "";
            if (Inner != Outer && Inner.Header("Subject") != null) Subject = Inner.HeaderText("Subject");
            if (Subject == "[...]" || Subject == "...") Subject = "";

            IsChatMessage = Header("Chat-Version") != null;

            if (Encrypted && SignatureValid)
                foreach (string v in Inner.AllHeaders("Autocrypt-Gossip"))
                {
                    AutocryptHeader h = AutocryptHeader.Parse(v);
                    if (h != null) Gossip.Add(h);
                }

            string mdn = Header("Chat-Disposition-Notification-To");
            if (!string.IsNullOrEmpty(mdn))
            {
                MailAddress a = MailAddress.ParseOne(mdn);
                if (a != null && From != null && a.Addr == From.Addr) MdnTo = a.Addr;
            }

            IsSetupMessage = string.Equals((Header("Autocrypt-Setup-Message") ?? "").Trim(), "v1", StringComparison.OrdinalIgnoreCase);
        }

        void ReadBody()
        {
            // A read receipt: multipart/report with a disposition notification inside.
            MimeEntity report = Inner.FirstPart("multipart", "report");
            if (report != null && string.Equals(report.ContentParam("report-type"), "disposition-notification", StringComparison.OrdinalIgnoreCase))
            {
                MimeEntity dn = report.FirstPart("message", "disposition-notification");
                if (dn != null)
                {
                    MimeEntity fields = MimeParser.Parse(Bytes.Concat(dn.DecodedBody, Encoding.ASCII.GetBytes("\r\n\r\n")));
                    MdnOriginalMid = StripAngle(fields.Header("Original-Message-ID"));
                    IsMdn = true;
                    return;
                }
            }

            MimeEntity textPart = null;
            MimeEntity htmlPart = null;
            List<MimeEntity> leaves = new List<MimeEntity>();
            CollectLeaves(Inner, leaves);
            foreach (MimeEntity p in leaves)
            {
                if (p.IsText && !p.IsAttachment && p.Disposition != "reaction")
                {
                    if (p.ContentSubtype == "plain" && textPart == null) { textPart = p; continue; }
                    if (p.ContentSubtype == "html" && htmlPart == null) { htmlPart = p; continue; }
                }
                if (p.Disposition == "reaction" && p.IsText)
                {
                    IsReaction = true;
                    Text = p.Text.Trim();
                    return;
                }
                if (p.MediaType == "application/autocrypt-setup")
                {
                    SetupMessageText = p.Text;
                    IsSetupMessage = true;
                    continue;
                }
                if (p.MediaType == "application/pgp-encrypted" || p.MediaType == "application/pgp-signature") continue;
                if (p.IsMultipart) continue;
                if (p.ContentType == "text" && p.ContentSubtype == "calendar" && !p.IsAttachment) continue;
                if (p.ContentType == "text" && (p.ContentSubtype == "plain" || p.ContentSubtype == "html") && !p.IsAttachment) continue;
                if (p.DecodedBody.Length == 0) continue;
                Attachments.Add(p);
            }

            string text = textPart != null ? textPart.Text : htmlPart != null ? StripHtml(htmlPart.Text) : "";
            text = text.Replace("\r\n", "\n");

            // "-- " footer: the sender's status line. A bare "--" line is accepted too,
            // since a quoted-printable decoder is entitled to drop the trailing space.
            string[] footLines = text.Split('\n');
            for (int i = 0; i < footLines.Length; i++)
            {
                if (footLines[i] != "-- " && footLines[i] != "--") continue;
                Footer = string.Join("\n", footLines, i + 1, footLines.Length - i - 1).Trim();
                text = string.Join("\n", footLines, 0, i);
                break;
            }

            // Forwarded header lines.
            const string fwd = "---------- Forwarded message ----------\n";
            if (text.StartsWith(fwd, StringComparison.Ordinal))
            {
                IsForwarded = true;
                text = text.Substring(fwd.Length);
                if (text.StartsWith("From: ", StringComparison.Ordinal))
                {
                    int nl = text.IndexOf('\n');
                    ForwardedFrom = nl < 0 ? text.Substring(6) : text.Substring(6, nl - 6);
                    text = nl < 0 ? "" : text.Substring(nl + 1);
                }
                text = text.TrimStart('\n');
            }

            if (!IsChatMessage) text = RemoveQuotes(text);
            Text = text.Trim();
        }

        static void CollectLeaves(MimeEntity e, List<MimeEntity> list)
        {
            if (e.IsMultipart)
            {
                // Of an alternative, only the plain text (or html if that is all there is).
                if (e.ContentSubtype == "alternative")
                {
                    MimeEntity plain = null, html = null;
                    foreach (MimeEntity p in e.Parts)
                    {
                        if (p.IsText && p.ContentSubtype == "plain" && plain == null) plain = p;
                        else if (p.IsText && p.ContentSubtype == "html" && html == null) html = p;
                        else if (p.IsMultipart) CollectLeaves(p, list);
                    }
                    if (plain != null) list.Add(plain);
                    else if (html != null) list.Add(html);
                    return;
                }
                foreach (MimeEntity p in e.Parts) CollectLeaves(p, list);
                return;
            }
            if (e.IsMessage && e.Parts.Count > 0)
            {
                // A forwarded message as attachment: keep it as a file.
                list.Add(e);
                return;
            }
            list.Add(e);
        }

        // Quoted replies and the line introducing them, for classic mail only.
        static string RemoveQuotes(string text)
        {
            string[] lines = text.Split('\n');
            StringBuilder sb = new StringBuilder();
            int kept = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i];
                if (l.StartsWith(">", StringComparison.Ordinal))
                {
                    // Drop the "On ..., X wrote:" line right before the quote.
                    string prev = sb.ToString().TrimEnd();
                    int lastNl = prev.LastIndexOf('\n');
                    string prevLine = lastNl < 0 ? prev : prev.Substring(lastNl + 1);
                    if (prevLine.EndsWith(":", StringComparison.Ordinal) && prevLine.Length < 200)
                        sb.Length = Math.Max(0, lastNl < 0 ? 0 : lastNl + 1);
                    // Everything from here on is quote or signature; stop unless text follows.
                    bool textFollows = false;
                    for (int j = i + 1; j < lines.Length; j++)
                        if (lines[j].Trim().Length > 0 && !lines[j].StartsWith(">", StringComparison.Ordinal)) { textFollows = true; break; }
                    if (!textFollows) break;
                    continue;
                }
                sb.Append(l).Append('\n');
                kept++;
            }
            return kept == 0 ? text : sb.ToString();
        }

        public static string StripHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            StringBuilder sb = new StringBuilder(html.Length);
            bool inTag = false, inScript = false;
            string lower = html.ToLowerInvariant();
            for (int i = 0; i < html.Length; i++)
            {
                char c = html[i];
                if (c == '<')
                {
                    if (lower.Length >= i + 7 && (string.CompareOrdinal(lower, i, "<script", 0, 7) == 0 || string.CompareOrdinal(lower, i, "<style", 0, 6) == 0)) inScript = true;
                    if (lower.Length >= i + 9 && (string.CompareOrdinal(lower, i, "</script>", 0, 9) == 0 || string.CompareOrdinal(lower, i, "</style>", 0, 8) == 0)) inScript = false;
                    if (string.CompareOrdinal(lower, i, "<br", 0, 3) == 0 || string.CompareOrdinal(lower, i, "</p>", 0, 4) == 0 || string.CompareOrdinal(lower, i, "</div>", 0, 6) == 0 || string.CompareOrdinal(lower, i, "</tr>", 0, 5) == 0)
                        sb.Append('\n');
                    inTag = true;
                    continue;
                }
                if (c == '>') { inTag = false; continue; }
                if (inTag || inScript) continue;
                if (c == '\r' || c == '\n') { sb.Append(' '); continue; }
                sb.Append(c);
            }
            string s = sb.ToString()
                .Replace("&nbsp;", " ").Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">")
                .Replace("&quot;", "\"").Replace("&#39;", "'").Replace("&apos;", "'");
            // Collapse runs of blanks left by the markup.
            StringBuilder o = new StringBuilder(s.Length);
            int spaces = 0, newlines = 0;
            foreach (char c in s)
            {
                if (c == '\n') { newlines++; spaces = 0; if (newlines <= 2) o.Append('\n'); continue; }
                if (c == ' ' || c == '\t') { spaces++; if (spaces == 1 && newlines == 0) o.Append(' '); continue; }
                spaces = 0; newlines = 0;
                o.Append(c);
            }
            return o.ToString().Trim();
        }
    }
}
