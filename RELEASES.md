# Releases

Every version is attached to a [GitHub Release](../../releases). Each release has:

- **Setup** — `Cars-Steam-Toolkit-vX.Y.Z-Setup.exe`. Installs for the current user only; no
  administrator rights. The app picks setup mode from the word "Setup" in its own filename, so keep
  it if you rename the file.
- **Portable** — `Cars-Steam-Toolkit-vX.Y.Z-Portable.zip`. Unzip anywhere and run; settings and
  backups stay in a `Data` folder beside the exe. The empty `Portable` file selects this mode.
- `SHA256SUMS.txt` — checksums of the uploaded files.

Setup and Portable contain the **same binary** under different filenames, so their hashes match.

Complete source for each version is the matching git tag (`git checkout v2.6.0`).

## Build stamps

Each build embeds the commit it was built from in its `ProductVersion` (shown in Windows file
properties as `2.6.0+<hash>`). Those hashes come from before this repository was published and
history was rewritten to remove personal information, so they no longer exist here. **The tags are
authoritative.** Mapping:

| Version | Stamp in the binary | Tag |
|---|---|---|
| 1.1.0 | none (predates stamping) | `v1.1.0` → `3ebfef8` |
| 2.0.0 | `c574005` | `v2.0.0` → `2a718fe` |
| 2.5.0 | `2a9c0f5` | `v2.5.0` → `ca0ea88` |
| 2.6.0 | `8eba5ea` | `v2.6.0` → `7deed4e` |

Tags `v2.0.0`–`v2.6.0` differ from the original commits only in author identity and in a few
machine-specific paths removed from scripts and docs; no source code was changed.

## Checksums (SHA-256)

### 2.6.0

    48d15dea73440d3d06afe273f90657328ee64b1f9d7cd9cd91ecc15b2e485d34  Cars-Steam-Toolkit-v2.6.0-Portable.zip
    06824e878677b3d0f8188ce2c3bd22b736aa5fe3d534d281643326a2eba2d57a  Cars-Steam-Toolkit-v2.6.0-Setup.exe

### 2.5.0

    c2b3bacc90fea863572f6e74a888cdf5729e42faf8a799b774ee9788307e28c2  Cars-Steam-Toolkit-v2.5.0-Portable.zip
    8af6023ccd573a7c4f30a44613b671f263e6b0a4eca7fb81edd9765e7eebe049  Cars-Steam-Toolkit-v2.5.0-Setup.exe

### 2.0.0

    422e04866ac4d6f5f88173e63e16fe54d3bde2be0ec249a6041f120d15ede563  Cars-Steam-Toolkit-v2.0.0-Portable.zip
    151cce4942346e5ffac03d9abe1f396d07905c5c2d1f83f50484c569021b3ada  Cars-Steam-Toolkit-v2.0.0-Setup.exe

### 1.1.0

    abece6f0918b03c1f681f12712fe42a43685c0ff4daeeb1ef167a117121e6819  SteamToolkitInstaller-v1.1.0.exe

## Note on 1.1.0

The 1.1.0 installer is the original build, published unmodified. Its debug header contains the
directory it was compiled in. It contains no account or personal data.
