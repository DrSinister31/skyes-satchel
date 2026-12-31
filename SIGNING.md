# Signing

Release binaries must be re-signed with the owner's Microsoft code-signing certificate before distribution. CI uploads unsigned artifacts only.

Keep certificates, passwords, thumbprints, tenant IDs, and account IDs out of git. Copy `signing.local.json.example` to `signing.local.json` (gitignored) or set environment variables.

## Placeholder command

```bat
signtool sign /fd SHA256 /td SHA256 /tr http://timestamp.digicert.com /f CERT.pfx /p PASSWORD SkyesSatchel.exe skyes_satchel.dll
```

Replace `CERT.pfx` and `PASSWORD` locally. Prefer a password from the environment rather than typing it into a committed script:

```bat
signtool sign /fd SHA256 /td SHA256 /tr http://timestamp.digicert.com /f "%SIGNING_CERT_PATH%" /p "%SIGNING_CERT_PASSWORD%" SkyesSatchel.exe skyes_satchel.dll
```

`scripts/sign.ps1` reads `signing.local.json` or those environment variables and runs the same `signtool` command. It contains no real certificate values.
