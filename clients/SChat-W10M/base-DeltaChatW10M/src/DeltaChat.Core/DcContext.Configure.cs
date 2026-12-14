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

// dc_configure. The plugin hands over addr, mail_server/port/security and
// send_server/port/security from its account dialog and lets the core try them. Here the
// same keys are read; anything left empty is guessed - a small table of well-known
// providers, then the domain itself (which is how chatmail relays are reached), then the
// conventional imap./smtp./mail. names - and the first combination that signs in is kept
// under configured_*. Progress is reported as DC_EVENT_CONFIGURE_PROGRESS, 0 meaning
// failure with the reason in the text, 1000 success.
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Imap;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Model;
using DeltaChat.Core.Net;
using DeltaChat.Core.Smtp;

namespace DeltaChat.Core
{
    public sealed partial class DcContext
    {
        sealed class Server
        {
            public string Host;
            public int Port;
            public SocketSecurity Security;
            public Server(string h, int p, SocketSecurity s) { Host = h; Port = p; Security = s; }
            public override string ToString() { return Host + ":" + Port + " (" + Security + ")"; }
        }

        sealed class Provider
        {
            public string[] Domains;
            public Server Imap;
            public Server Smtp;
            public string Note;
        }

        static readonly Provider[] Providers =
        {
            new Provider { Domains = new[] { "gmail.com", "googlemail.com" }, Imap = new Server("imap.gmail.com", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.gmail.com", 465, SocketSecurity.Ssl), Note = "Gmail needs an app password (myaccount.google.com/apppasswords) and IMAP enabled." },
            new Provider { Domains = new[] { "outlook.com", "hotmail.com", "live.com", "outlook.de", "hotmail.de" }, Imap = new Server("outlook.office365.com", 993, SocketSecurity.Ssl), Smtp = new Server("smtp-mail.outlook.com", 587, SocketSecurity.StartTls) },
            new Provider { Domains = new[] { "yahoo.com", "yahoo.de", "ymail.com" }, Imap = new Server("imap.mail.yahoo.com", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.mail.yahoo.com", 465, SocketSecurity.Ssl), Note = "Yahoo needs an app password." },
            new Provider { Domains = new[] { "yandex.ru", "yandex.com", "ya.ru", "yandex.by", "yandex.kz" }, Imap = new Server("imap.yandex.ru", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.yandex.ru", 465, SocketSecurity.Ssl), Note = "Yandex needs an app password and IMAP enabled in the mail settings." },
            new Provider { Domains = new[] { "mail.ru", "bk.ru", "inbox.ru", "list.ru", "internet.ru" }, Imap = new Server("imap.mail.ru", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.mail.ru", 465, SocketSecurity.Ssl), Note = "Mail.ru needs an app password." },
            new Provider { Domains = new[] { "rambler.ru", "lenta.ru", "autorambler.ru", "myrambler.ru" }, Imap = new Server("imap.rambler.ru", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.rambler.ru", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "ukr.net" }, Imap = new Server("imap.ukr.net", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.ukr.net", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "gmx.net", "gmx.de", "gmx.at", "gmx.ch", "gmx.com" }, Imap = new Server("imap.gmx.net", 993, SocketSecurity.Ssl), Smtp = new Server("mail.gmx.net", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "web.de" }, Imap = new Server("imap.web.de", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.web.de", 587, SocketSecurity.StartTls) },
            new Provider { Domains = new[] { "t-online.de" }, Imap = new Server("secureimap.t-online.de", 993, SocketSecurity.Ssl), Smtp = new Server("securesmtp.t-online.de", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "posteo.de", "posteo.net", "posteo.eu" }, Imap = new Server("posteo.de", 993, SocketSecurity.Ssl), Smtp = new Server("posteo.de", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "mailbox.org" }, Imap = new Server("imap.mailbox.org", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.mailbox.org", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "fastmail.com", "fastmail.fm" }, Imap = new Server("imap.fastmail.com", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.fastmail.com", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "icloud.com", "me.com", "mac.com" }, Imap = new Server("imap.mail.me.com", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.mail.me.com", 587, SocketSecurity.StartTls) },
            new Provider { Domains = new[] { "aol.com" }, Imap = new Server("imap.aol.com", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.aol.com", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "zoho.com", "zohomail.com" }, Imap = new Server("imap.zoho.com", 993, SocketSecurity.Ssl), Smtp = new Server("smtp.zoho.com", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "disroot.org" }, Imap = new Server("disroot.org", 993, SocketSecurity.Ssl), Smtp = new Server("disroot.org", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "riseup.net" }, Imap = new Server("mail.riseup.net", 993, SocketSecurity.Ssl), Smtp = new Server("mail.riseup.net", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "systemli.org" }, Imap = new Server("mail.systemli.org", 993, SocketSecurity.Ssl), Smtp = new Server("mail.systemli.org", 465, SocketSecurity.Ssl) },
            new Provider { Domains = new[] { "protonmail.com", "proton.me", "pm.me" }, Imap = new Server("127.0.0.1", 1143, SocketSecurity.StartTls), Smtp = new Server("127.0.0.1", 1025, SocketSecurity.StartTls), Note = "Proton Mail only works through the Proton Bridge, which does not run on a phone." },
        };

        // One line out of the errors of all the candidates tried: the one from a host that
        // was actually reached says the most (a certificate, a refused password); the
        // guessed names that did not resolve come after it.
        static string Summarize(List<string> errors)
        {
            if (errors.Count == 0) return "";
            if (errors.Count == 1) return errors[0];
            string best = null;
            foreach (string e in errors)
            {
                string lower = e.ToLowerInvariant();
                bool unreachable = lower.Contains("could not reach") || lower.Contains("not found") || lower.Contains("timed out") ||
                    lower.Contains("no such host") || lower.Contains("refused") && lower.Contains("connection");
                if (!unreachable) { best = e; break; }
            }
            if (best == null) best = errors[0];
            StringBuilder sb = new StringBuilder(best);
            sb.Append(" (also tried:");
            foreach (string e in errors) if (e != best) sb.Append(' ').Append(e).Append(';');
            sb.Length--;
            sb.Append(')');
            return sb.ToString();
        }

        // dc_configure, as a task: true when signed in to both servers and configured=1.
        public async Task<bool> ConfigureAsync(CancellationToken ct)
        {
            string addr = MailAddress.Normalize(GetConfig("addr"));
            string pw = GetConfig("mail_pw") ?? "";
            if (!MailAddress.IsValid(addr)) return Fail("Please enter a valid e-mail address.");
            if (pw.Length == 0) return Fail("Please enter the password.");
            string domain = addr.Substring(addr.IndexOf('@') + 1);
            string user = string.IsNullOrEmpty(Store.GetConfig("mail_user")) ? addr : Store.GetConfig("mail_user");
            string sendUser = string.IsNullOrEmpty(Store.GetConfig("send_user")) ? user : Store.GetConfig("send_user");
            string sendPw = string.IsNullOrEmpty(Store.GetConfig("send_pw")) ? pw : Store.GetConfig("send_pw");

            Progress(100);
            Provider provider = null;
            foreach (Provider p in Providers)
                foreach (string d in p.Domains) if (d == domain) provider = p;
            if (provider != null && provider.Note != null) Info(provider.Note);

            // ---------------------------------------------------------- IMAP
            List<Server> imapCandidates = Candidates(Store.GetConfig("mail_server"), GetConfigInt("mail_port"),
                (SocketSecurity)GetConfigInt("mail_security"), provider == null ? null : provider.Imap, domain, "imap", 993, 143);
            Server imapOk = null;
            List<string> errors = new List<string>();
            int step = 0;
            foreach (Server s in imapCandidates)
            {
                ct.ThrowIfCancellationRequested();
                Progress(200 + Math.Min(step++ * 30, 250));
                Info("Trying IMAP " + s);
                using (ImapSession session = new ImapSession(Net))
                {
                    session.Log = Info;
                    string err = await session.ConnectAsync(s.Host, s.Port, s.Security, user, pw, ct).ConfigureAwait(false);
                    if (err == null)
                    {
                        imapOk = s;
                        await session.LogoutAsync().ConfigureAwait(false);
                        break;
                    }
                    errors.Add(s + ": " + err);
                    Info("IMAP " + s + ": " + err);
                    // A refused sign-in on a reachable server: the password is wrong, other
                    // hosts will not help.
                    if (err.StartsWith("Sign-in refused", StringComparison.Ordinal) && imapCandidates.Count > 1 && Store.GetConfig("mail_server") == null && provider != null) break;
                }
            }
            if (imapOk == null) return Fail("Cannot sign in to the IMAP server. " + Summarize(errors));
            Progress(500);

            // ---------------------------------------------------------- SMTP
            List<Server> smtpCandidates = Candidates(Store.GetConfig("send_server"), GetConfigInt("send_port"),
                (SocketSecurity)GetConfigInt("send_security"), provider == null ? null : provider.Smtp, domain, "smtp", 465, 587);
            // Whatever host IMAP worked on is a good SMTP guess too (chatmail, small servers).
            if (Store.GetConfig("send_server") == null)
            {
                smtpCandidates.Insert(provider == null ? 0 : 1, new Server(imapOk.Host, 465, SocketSecurity.Ssl));
                smtpCandidates.Add(new Server(imapOk.Host, 587, SocketSecurity.StartTls));
            }
            Server smtpOk = null;
            step = 0;
            errors.Clear();
            HashSet<string> tried = new HashSet<string>();
            foreach (Server s in smtpCandidates)
            {
                if (!tried.Add(s.ToString())) continue;
                ct.ThrowIfCancellationRequested();
                Progress(600 + Math.Min(step++ * 30, 250));
                Info("Trying SMTP " + s);
                using (SmtpSession smtp = new SmtpSession(Net))
                {
                    smtp.Log = Info;
                    try
                    {
                        await smtp.ConnectAsync(s.Host, s.Port, s.Security, sendUser, sendPw, ct).ConfigureAwait(false);
                        await smtp.QuitAsync().ConfigureAwait(false);
                        smtpOk = s;
                        break;
                    }
                    catch (Exception e) { errors.Add(s + ": " + e.Message); Info("SMTP " + s + ": " + e.Message); }
                }
            }
            if (smtpOk == null) return Fail("Cannot sign in to the SMTP server. " + Summarize(errors));
            Progress(900);

            using (Lock())
            {
                Store.SetConfig("configured_addr", addr);
                Store.SetConfig("configured_mail_server", imapOk.Host);
                Store.SetConfig("configured_mail_port", imapOk.Port.ToString());
                Store.SetConfig("configured_mail_security", ((int)imapOk.Security).ToString());
                Store.SetConfig("configured_mail_user", user);
                Store.SetConfig("configured_mail_pw", pw);
                Store.SetConfig("configured_send_server", smtpOk.Host);
                Store.SetConfig("configured_send_port", smtpOk.Port.ToString());
                Store.SetConfig("configured_send_security", ((int)smtpOk.Security).ToString());
                Store.SetConfig("configured_send_user", sendUser);
                Store.SetConfig("configured_send_pw", sendPw);
                Store.SetConfig("configured", "1");
                Contact self = Store.Contacts[ContactId.Self];
                self.Addr = addr;
                Store.PutContact(self);
            }
            Progress(950);
            // The key is made now rather than on first send, so the first message does not
            // stall on a phone's CPU.
            PgpSecretKeyRingTouch();
            Store.Flush();
            Progress(1000);
            return true;
        }

        void PgpSecretKeyRingTouch()
        {
            try { Pgp.PgpSecretKeyRing k = SelfKey; }
            catch (Exception e) { Error("Key generation failed: " + e.Message); }
        }

        static List<Server> Candidates(string explicitHost, int explicitPort, SocketSecurity explicitSecurity, Server provider, string domain, string prefix, int sslPort, int startTlsPort)
        {
            List<Server> list = new List<Server>();
            if (!string.IsNullOrEmpty(explicitHost) && explicitHost != "imap." && explicitHost != "smtp.")
            {
                string host = explicitHost.Trim();
                if (explicitPort > 0)
                {
                    SocketSecurity sec = explicitSecurity;
                    if (sec == SocketSecurity.Automatic) sec = explicitPort == sslPort ? SocketSecurity.Ssl : SocketSecurity.StartTls;
                    list.Add(new Server(host, explicitPort, sec));
                }
                else
                {
                    if (explicitSecurity == SocketSecurity.Automatic || explicitSecurity == SocketSecurity.Ssl) list.Add(new Server(host, sslPort, SocketSecurity.Ssl));
                    if (explicitSecurity == SocketSecurity.Automatic || explicitSecurity == SocketSecurity.StartTls) list.Add(new Server(host, startTlsPort, SocketSecurity.StartTls));
                    if (explicitSecurity == SocketSecurity.Plain) list.Add(new Server(host, startTlsPort, SocketSecurity.Plain));
                }
                return list;
            }
            if (provider != null) list.Add(provider);
            list.Add(new Server(domain, sslPort, SocketSecurity.Ssl));
            list.Add(new Server(prefix + "." + domain, sslPort, SocketSecurity.Ssl));
            list.Add(new Server("mail." + domain, sslPort, SocketSecurity.Ssl));
            list.Add(new Server(prefix + "." + domain, startTlsPort, SocketSecurity.StartTls));
            list.Add(new Server("mail." + domain, startTlsPort, SocketSecurity.StartTls));
            list.Add(new Server(domain, startTlsPort, SocketSecurity.StartTls));
            return list;
        }

        void Progress(int p) { Emit(DcEventId.ConfigureProgress, p, 0); }

        bool Fail(string why)
        {
            Error(why);
            Emit(DcEventId.ConfigureProgress, 0, 0, why);
            return false;
        }

        // Applies the credentials of a DCACCOUNT / chatmail "new account" reply or a
        // DCLOGIN code and configures.
        public Task<bool> ConfigureWithCredentialsAsync(string addr, string password, CancellationToken ct)
        {
            SetConfig("addr", addr);
            SetConfig("mail_pw", password);
            return ConfigureAsync(ct);
        }

        // dclogin:user@host?p=password&v=1&ih=...&ip=...&is=...&sh=...&sp=...&ss=...
        public bool ApplyLoginQr(string qr)
        {
            if (qr == null || !qr.StartsWith("dclogin:", StringComparison.OrdinalIgnoreCase)) return false;
            string rest = qr.Substring(8);
            int q = rest.IndexOf('?');
            string addr = q < 0 ? rest : rest.Substring(0, q);
            SetConfig("addr", Uri.UnescapeDataString(addr));
            if (q < 0) return true;
            foreach (string kv in rest.Substring(q + 1).Split('&'))
            {
                int eq = kv.IndexOf('=');
                if (eq <= 0) continue;
                string k = kv.Substring(0, eq), v = Uri.UnescapeDataString(kv.Substring(eq + 1).Replace('+', ' '));
                switch (k)
                {
                    case "p": SetConfig("mail_pw", v); break;
                    case "ih": SetConfig("mail_server", v); break;
                    case "ip": SetConfig("mail_port", v); break;
                    case "is": SetConfig("mail_security", SecurityFromLogin(v)); break;
                    case "iu": SetConfig("mail_user", v); break;
                    case "sh": SetConfig("send_server", v); break;
                    case "sp": SetConfig("send_port", v); break;
                    case "ss": SetConfig("send_security", SecurityFromLogin(v)); break;
                    case "su": SetConfig("send_user", v); break;
                    case "sw": SetConfig("send_pw", v); break;
                }
            }
            return true;
        }

        static string SecurityFromLogin(string v)
        {
            switch ((v ?? "").ToLowerInvariant())
            {
                case "ssl": return "1";
                case "starttls": return "2";
                case "plain": return "3";
                default: return "0";
            }
        }
    }
}
