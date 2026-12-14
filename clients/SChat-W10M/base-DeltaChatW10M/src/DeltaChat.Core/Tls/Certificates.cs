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

// Server certificate checks for the managed TLS client. The parts that do not depend
// on a root store are done here with BouncyCastle: the name, the validity dates and a
// path to one of the built-in anchors. When that path does not exist the host's
// verifier (Windows' chain engine on the phone, X509Chain on the desktop) gets a say.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.X509;

namespace DeltaChat.Core.Tls
{
    public interface ICertificateVerifier
    {
        // Full chain as sent by the server, leaf first. Returns null when the chain is
        // trusted for host, otherwise a short reason.
        Task<string> VerifyAsync(IList<byte[]> chainDer, string host);
    }

    public static class Certificates
    {
        public static async Task<string> VerifyServerAsync(IList<byte[]> chainDer, string host, ICertificateVerifier platform)
        {
            if (chainDer == null || chainDer.Count == 0) return "The server sent no certificate.";
            List<X509Certificate> chain = new List<X509Certificate>();
            X509CertificateParser parser = new X509CertificateParser();
            try { foreach (byte[] der in chainDer) chain.Add(parser.ReadCertificate(der)); }
            catch (Exception ex) { return "Unreadable certificate: " + ex.Message; }

            X509Certificate leaf = chain[0];
            DateTime now = DateTime.UtcNow;
            if (now < leaf.NotBefore.ToUniversalTime()) return "The certificate is not valid yet (" + leaf.NotBefore.ToUniversalTime().ToString("yyyy-MM-dd") + "); check the phone's clock.";
            if (now > leaf.NotAfter.ToUniversalTime()) return "The certificate expired on " + leaf.NotAfter.ToUniversalTime().ToString("yyyy-MM-dd") + ".";
            if (!MatchesHost(leaf, host)) return "The certificate is for " + Describe(leaf) + ", not for " + host + ".";

            string builtin = CheckBuiltinPath(chain, now);
            if (builtin == null) return null;
            if (platform != null)
            {
                string p;
                try { p = await platform.VerifyAsync(chainDer, host).ConfigureAwait(false); }
                catch (Exception ex) { p = ex.Message; }
                if (p == null) return null;
                return "Untrusted certificate for " + host + " (issuer " + Cn(leaf.IssuerDN) + "): " + p;
            }
            return "Untrusted certificate for " + host + " (issuer " + Cn(leaf.IssuerDN) + "): " + builtin;
        }

        // A path from the leaf to one of TrustAnchors, every signature checked. Null when
        // found, otherwise why not.
        static string CheckBuiltinPath(List<X509Certificate> chain, DateTime now)
        {
            List<X509Certificate> anchors = new List<X509Certificate>();
            X509CertificateParser parser = new X509CertificateParser();
            foreach (byte[] der in TrustAnchors.Der) anchors.Add(parser.ReadCertificate(der));

            X509Certificate current = chain[0];
            List<X509Certificate> unused = new List<X509Certificate>(chain);
            unused.RemoveAt(0);
            for (int depth = 0; depth < 8; depth++)
            {
                foreach (X509Certificate a in anchors)
                {
                    if (!a.SubjectDN.Equivalent(current.IssuerDN)) continue;
                    if (Signed(current, a)) return null;
                }
                X509Certificate issuer = null;
                foreach (X509Certificate c in unused)
                {
                    if (!c.SubjectDN.Equivalent(current.IssuerDN) || c == current) continue;
                    if (c.GetBasicConstraints() < 0) continue; // not a CA
                    if (now < c.NotBefore.ToUniversalTime() || now > c.NotAfter.ToUniversalTime()) continue;
                    if (Signed(current, c)) { issuer = c; break; }
                }
                if (issuer == null) return "no path to a known root";
                unused.Remove(issuer);
                current = issuer;
            }
            return "certificate path too long";
        }

        static bool Signed(X509Certificate cert, X509Certificate issuer)
        {
            try { cert.Verify(issuer.GetPublicKey()); return true; }
            catch (Exception) { return false; }
        }

        // RFC 6125: dNSName entries of subjectAltName, a single left-most wildcard label;
        // the CN only when there is no subjectAltName at all.
        public static bool MatchesHost(X509Certificate cert, string host)
        {
            host = host.TrimEnd('.').ToLowerInvariant();
            bool sawSan = false;
            ICollection sans = null;
            try { sans = cert.GetSubjectAlternativeNames(); } catch (Exception) { }
            if (sans != null)
            {
                foreach (object o in sans)
                {
                    IList entry = o as IList;
                    if (entry == null || entry.Count < 2) continue;
                    int tag = Convert.ToInt32(entry[0]);
                    if (tag == GeneralName.DnsName)
                    {
                        sawSan = true;
                        if (NameMatches(entry[1].ToString(), host)) return true;
                    }
                    else if (tag == GeneralName.IPAddress)
                    {
                        sawSan = true;
                        if (entry[1].ToString() == host) return true;
                    }
                }
            }
            if (sawSan) return false;
            foreach (object cn in cert.SubjectDN.GetValueList(X509Name.CN))
                if (NameMatches(cn.ToString(), host)) return true;
            return false;
        }

        static bool NameMatches(string pattern, string host)
        {
            pattern = pattern.TrimEnd('.').ToLowerInvariant();
            if (pattern == host) return true;
            if (!pattern.StartsWith("*.", StringComparison.Ordinal)) return false;
            int dot = host.IndexOf('.');
            if (dot < 0) return false;
            // The wildcard covers exactly one label and never a public suffix like "*.com".
            string rest = pattern.Substring(2);
            return rest.IndexOf('.') >= 0 && host.Substring(dot + 1) == rest;
        }

        static string Describe(X509Certificate cert)
        {
            List<string> names = new List<string>();
            try
            {
                ICollection sans = cert.GetSubjectAlternativeNames();
                if (sans != null)
                    foreach (object o in sans)
                    {
                        IList entry = o as IList;
                        if (entry != null && entry.Count >= 2 && Convert.ToInt32(entry[0]) == GeneralName.DnsName) names.Add(entry[1].ToString());
                        if (names.Count >= 3) break;
                    }
            }
            catch (Exception) { }
            if (names.Count == 0) names.Add(Cn(cert.SubjectDN));
            return string.Join(", ", names.ToArray());
        }

        static string Cn(X509Name name)
        {
            IList l = name.GetValueList(X509Name.CN);
            return l.Count > 0 ? l[0].ToString() : name.ToString();
        }
    }
}
