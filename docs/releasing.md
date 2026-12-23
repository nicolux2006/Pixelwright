# Releasing

1. Raise `Version` in `Directory.Build.props`, commit and push. Wait for CI.
2. Tag and push: `git tag v1.2.3 && git push origin v1.2.3`.
3. The release workflow tests, builds x64 and arm64 and creates a draft.
4. `build/Publish-Release.ps1 -Version 1.2.3` checks that all files are there, signs `SHA256SUMS` on your computer and publishes the draft. Installed copies find it within a day.

## Update signing key

Pixelwright installs an update only if `SHA256SUMS` is signed with the private key that belongs to `PublicKey` in `Updater.cs`.

- The private key is **not** in the repository and not on GitHub. It is stored only in `~/.pixelwright/update-signing-key.pem` on the maintainer's computer.
- **Keep a backup.** Without the key, existing copies cannot be updated any more.
- If it leaks, create a new one, change `PublicKey` and ask users to install the next version by hand.

## Local build and test

```powershell
build/Build-Release.ps1 -Arch x64   # installer and ZIP in dist/
build/Test-Update.ps1 -Build        # makes the test versions
build/Test-Update.ps1               # portable and only for me, updated from a local source
build/Test-Update.ps1 -ForAll       # for all users, needs an administrator
```

Only builds made for `Test-Update.ps1` accept a local source and another key. `Build-Release.ps1` stops if a release contains that code.
