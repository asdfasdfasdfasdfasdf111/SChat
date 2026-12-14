# A self-signed certificate to sign the package with, so it can be sideloaded onto a
# phone. The subject has to match the Publisher in Package.appxmanifest exactly.
$subject = 'CN=DeltaChatW10M'
$dir = (Resolve-Path (Join-Path $PSScriptRoot '..\src\DeltaChat.W10M')).Path
$pfx = Join-Path $dir 'DeltaChat.W10M_TemporaryKey.pfx'

if (Test-Path $pfx) {
    Write-Host "Already present: $pfx"
    exit 0
}

$cert = New-SelfSignedCertificate `
    -Type Custom `
    -Subject $subject `
    -KeyUsage DigitalSignature `
    -FriendlyName 'DeltaChat W10M test signing' `
    -CertStoreLocation 'Cert:\CurrentUser\My' `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')

# Exported with no password, which is what the .csproj expects of a temporary key.
[IO.File]::WriteAllBytes($pfx, $cert.Export('Pfx', ''))

Write-Host "Wrote $pfx  (thumbprint $($cert.Thumbprint))"
Write-Host 'Before the package will install, the phone has to trust this certificate:'
Write-Host 'open the .cer that is produced next to the .appx on the phone and install it.'
