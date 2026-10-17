# Security policy

## Reporting a vulnerability

Please **do not open a public issue** for a security problem.

Report it privately through GitHub: **[Security › Report a vulnerability](https://github.com/CarCar08/Cars-Steam-Toolkit/security/advisories/new)**.

Include what you found, the version (**About** in Settings, or `Ctrl+Shift+D`), and the steps to reproduce it. You'll get an acknowledgement, and the problem will be fixed and credited (if you wish) before it is disclosed.

## Supported versions

Only the **latest release** receives fixes.

## What counts

Anything that lets the app be used to harm the user beyond what it is documented to do: for example, deleting or overwriting files outside Steam's folders, reading Steam credentials, running code from untrusted input such as a crafted `libraryfolders.vdf`, or unexpected network access.

What the app **intentionally** does (ends Steam's processes, clears Steam's caches, edits Steam's configuration after a backup) is documented in [docs/security.md](docs/security.md) and is not a vulnerability.

## Not code-signed yet

Releases are not code-signed, so Windows SmartScreen warns on first run. Every release ships `SHA256SUMS.txt`; verify your download against it.
