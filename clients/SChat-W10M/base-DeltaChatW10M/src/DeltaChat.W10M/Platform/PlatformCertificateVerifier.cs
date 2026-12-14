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

// Trust decisions for the library's own TLS 1.3, made by Windows' chain engine so that a
// server whose root the phone knows (Gmail, Yandex, ...) is accepted the same way the
// system TLS would. The name and dates are checked by the library; this only answers
// "does this chain end in a root the phone trusts". Let's Encrypt is handled by the
// library's built-in anchors before this is asked.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DeltaChat.Core.Tls;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.Certificates;

namespace DeltaChat.W10M.Platform
{
    sealed class PlatformCertificateVerifier : ICertificateVerifier
    {
        public async Task<string> VerifyAsync(IList<byte[]> chainDer, string host)
        {
            var leaf = new Certificate(CryptographicBuffer.CreateFromByteArray(chainDer[0]));
            var intermediates = new List<Certificate>();
            for (int i = 1; i < chainDer.Count; i++)
            {
                try { intermediates.Add(new Certificate(CryptographicBuffer.CreateFromByteArray(chainDer[i]))); }
                catch (Exception) { }
            }
            var parameters = new ChainBuildingParameters
            {
                RevocationCheckEnabled = false,
                AuthorityInformationAccessEnabled = false,
            };
            CertificateChain chain = await leaf.BuildChainAsync(intermediates, parameters);
            ChainValidationResult result = chain.Validate();
            if (result == ChainValidationResult.Success) return null;
            return result.ToString();
        }
    }
}
