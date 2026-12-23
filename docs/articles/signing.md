# Signed updates

> ¿Prefieres español? Lee la versión en [español](signing.es.md).

How the app knows an update was published by whoever maintains it, and what to do when the key that
proves it is lost, leaked or due to be replaced. The same key signs the file of
[announcements](announcements.md), which has [its own section](#signed-notices) below. Tracked in
[#33](https://github.com/JuanP-G/MC-ServerLauncher/issues/33).

## Why a checksum was not enough

The in-app updater downloads the package from the GitHub release and compares it with a checksum
(`SHA256SUMS.txt`, or `<package>.sha256`) that comes **from the same release**. That catches a damaged
or truncated download. It does not catch a compromised account or release: whoever can upload the
package can upload its hash too, and on Windows the installer then runs silently and elevated.

A signature closes that gap because the key that makes it **does not live on GitHub**.

## What is signed, and how it is checked

| | |
| --- | --- |
| Algorithm | ECDSA over P-256 with SHA-256 |
| What is signed | A short message with the format, the **version**, the **file name** and the package's SHA-256 (below), for the `.exe`, the `.AppImage` and each `.dmg` |
| Where the signature is | A `<package>.sig2` asset in the same release: the DER signature, in base64, as text |
| Where the public key is | In the app: `UpdateSignature.TrustedKeys` (SubjectPublicKeyInfo, base64) |
| Where the private key is | On the maintainer's machine, encrypted, outside the repository and outside GitHub |

ECDSA P-256 is what .NET ships, so the update path adds **no package of its own**, and it is what
`openssl` and `cosign` produce, so anyone can check a release by hand (below).

In `AppUpdateViewModel.UpdateNow`, through `AppUpdateCoordinator`, before anything is installed:

1. The checksum and the signature are read. **Both are mandatory**: if either is missing or unreadable
   the update is refused and the release page opens, as it already did for the checksum.
2. The package is downloaded and its checksum checked.
3. `UpdateSignature.Verify` checks the signature against every trusted key. If none accepts it, the
   package is deleted, the user is told, and the release page opens. Nothing is installed.

`Verify` never throws on bad input: a signature file is downloaded from the same place an attacker would
write to, and a crash would be a way around the check.

Verification happens when the package is downloaded, and the file then waits in a temporary folder the
user can write to. So the SHA-256 the signature covers travels with it (`VerifiedPackage`) and is checked
again at the moment the package runs: on Windows by `UpdateHelper`, which holds the installer open while it
hashes and starts it, and on Linux on the copy that is about to be installed. It is the signed hash and not
the one in the checksum file, which is not signed. The signature is not repeated there: it proves who
published the release, and the second check proves that the file that runs is the file that was proved. See
[Architecture](architecture.md).

### The signed message

The signature is not of the package bytes alone but of four lines, joined by `\n` with nothing after the
last (`UpdateSignature.SignedMessage` and `tools\signing\sign-package.ps1` build the same text):

```
mcsl-update-v1
1.21.2
MC-ServerLauncher-Setup-1.21.2.exe
<the package's SHA-256, lowercase>
```

With the version inside, an old release that was signed correctly in its day does not verify when it is
offered again under a newer tag (the tag is what a person with write access chooses), and with the file
name inside, the `.dmg`'s signature does not verify as the `.exe`'s. The first line names the format, so a
later layout cannot be mistaken for this one.

`sign-package.ps1` only signs what can be a package: before asking for the password it refuses a file
under 1 MB or one that starts with `mcsl-`, as the messages the app verifies do. With several files, one
refusal means none is signed.

### The older `.sig`

Apps on 1.21.1 read `<package>.sig`, a signature of the package bytes alone, and know nothing of `.sig2`.
Up to 1.24.0 every release published **both**, so those apps could still update. From the release after
1.24.0 on, only `.sig2` is published: an app still on 1.21.1 finds no `.sig`, refuses the silent install and
opens the release page, where the new version can be downloaded by hand. Apps newer than 1.21.1 read only
`.sig2` and never fall back to `.sig`: if they did, removing one asset would downgrade the check to the
weaker one.

## Publishing a release

1. `publish.ps1` builds the installer and, if the key exists, signs it: `dist/…Setup-X.Y.Z.exe.sig2`.
   Attach it to the release next to the `.exe` and `SHA256SUMS.txt`.
2. Publishing the release triggers the Linux and macOS workflows, which attach the AppImage, the two
   `.dmg`s and their `.sha256`. **They cannot sign**: that would put the key on GitHub.
3. When they finish, run `tools\signing\sign-release.ps1 -Tag vX.Y.Z`. It waits for the packages,
   downloads them, checks each one (below), prints the hashes, asks for the key's password once, signs
   them and uploads the `.sig2` files. With `-CheckOnly` it stops after the checks and signs nothing.

Before signing, the script requires of each package that it matches its `.sha256` (the download is whole)
**and** that its hash is in the log of the workflow that builds it, in a run of that tag or one started by
hand from `main`. The `.sha256` comes from the same release as the package, so on its own it would let a
file replaced on the release be signed. GitHub keeps logs for 90 days: after that a release cannot be
signed again without being rebuilt.

Between steps 2 and 3 (about five minutes) anyone who presses Update on Linux or macOS is sent to the
release page instead of being updated: the safe failure.

Both workflows build from the release's tag, also when run by hand (*Run workflow*, with the tag). They
**do not replace a signed package**: a new build would not match its signature. To rebuild one on
purpose, delete its `.sig2` (and its `.sig`, on releases up to 1.24.0) from the release, run the
workflow, and sign again.

This flow signs **what GitHub Actions built**. The log check does not help if the repository or a workflow
was tampered with at build time, so if you ever doubt the build, look at it before typing the password.

## Signed notices

The file the app reads its [announcements](announcements.md) from (`web/news.json`) is signed with the
**same key** and checked against the same `UpdateSignature.TrustedKeys`, but under a different header, so
a signature of an installer cannot pass as one of the file or the other way round:

```
mcsl-news-v1
<the file's SHA-256, lowercase>
```

`UpdateSignature.NewsMessage` and `tools\signing\sign-news.ps1` build the same two lines, joined by `\n`
with nothing after the last. The signature, in base64, is in `web/news.json.sig`. There is no version or
file name in it, because the file is not a package; what stops an old file being served again is the
`seq` number inside it, which the app never accepts lower than the highest it has seen.

What is signed is the **bytes as they are**, not the JSON read and written again. That is the one place
here where a signature can break with nobody touching the file: this repository's contributors may have
git convert line ends (`core.autocrlf`), and a signature made over a CRLF copy does not verify over the LF
one that is published. `.gitattributes` marks `web/news.json` and its `.sig` as `-text` so git leaves both alone, and
`sign-news.ps1` refuses a file with a carriage return or a byte-order mark.

The app checks the signature **before** it parses anything, and checks the saved copy again every time it
is read. What a notice can do is limited by design: it is text and a link to five hosts; it never runs or
downloads anything. The full list of what is checked is in [Announcements](announcements.md#how-it-is-checked).

There is no second key. When the key is [rotated](#rotating-it), sign the notices with the key that every
installed app trusts: during a rotation that is the **old** key until step 4, because apps older than
release N never learn the new one and would show *Could not check for notices*.

## The key

Create it once with `tools\signing\new-key.ps1`. It asks for a password (at least 12 characters), writes
the encrypted private key to `%USERPROFILE%\.mcsl-signing\` (or `MCSL_SIGNING_DIR`) and prints the public
key to paste into `UpdateSignature.TrustedKeys`.

Whoever copies that file can try passwords against it for as long as they like, so two things protect it.
Each try costs 600,000 rounds of PBKDF2 (OpenSSL's default is 2,048), and the password should be **random**:
one from a password manager, or five words picked at random. A longer but guessable one is not better.

A key made before this used the default. `tools\signing\reencrypt-key.ps1` moves it to 600,000 rounds
(`-NewPassword` changes the password too). The key itself does not change, so nothing has to be signed
again; replace your backup afterwards.

Keep a **backup outside the machine** (a password manager's attachment, an encrypted drive). If the key is
lost, every installed app still trusts it and nothing can be signed with it: nobody could update from
inside the app, and everyone would have to reinstall by hand.

### Rotating it

`TrustedKeys` is a list so a key can be replaced without stranding anyone. An installed app only trusts
the keys it shipped with, so the order matters:

1. Create the new key (in another `MCSL_SIGNING_DIR`; the script refuses to overwrite).
2. **Release N**: `TrustedKeys = [new, old]`, and the packages are signed with the **old** key, because
   the apps that will install N only trust that one.
3. **Release N+1**: signed with the **new** key. Apps on N trust both.
4. Once nobody is left on N−1 or older, drop the old key from the list.

### If the key leaks

Installed apps keep trusting it, so whoever has it can sign an update they would accept. The only fix is
a release that removes it from `TrustedKeys`, signed with the last use of the leaked key, so ship it
fast; publish a security advisory as well. This is why the key stays encrypted and off GitHub. Until then
the same holder could also sign false notices; they are text and a link to five hosts, which is far less
than an update, but they reach every installed app.

## What this does not cover

- **Versions before the first signed one** (1.21.1, published on 2026-10-24, is the first) do not
  check anything. The protection starts with the update *after* the one that carries the key;
  installing that first one still relies on the checksum.
- **Apps on 1.21.1** check the older `.sig`, which is tied to no version. Releases after 1.24.0 no longer
  publish it, so those apps cannot update by themselves any more (they open the release page), but an
  old release up to 1.24.0, correctly signed, would still pass for them. Apps that read `.sig2` are not
  affected.
- **Authenticode** (signing the Windows `.exe` with a code-signing certificate, which also removes the
  SmartScreen warning) is a separate, optional step and is **not done**. It needs a certificate that is
  not free, apart from programmes for open-source projects.
- **The macOS app is only ad-hoc signed**, as the workflow says; notarisation needs an Apple Developer
  account.
- **What the maintainer signs is what the build produced.** A signature proves who published it, not
  that the build was clean.
- **Freshness of the notices.** A signature proves who wrote `news.json`, not that it is the latest;
  `seq` stops an older file being served after a newer one was seen, but whoever can block the network
  can keep an app on the last one it saw.

## Verifying a release by hand

With the public key written as a PEM file (`BEGIN PUBLIC KEY`, the base64 from `UpdateSignature.cs`
wrapped at 64 columns, `END PUBLIC KEY`):

```bash
V=1.21.2; F=MC-ServerLauncher-x86_64.AppImage
printf 'mcsl-update-v1\n%s\n%s\n%s' "$V" "$F" "$(sha256sum "$F" | cut -d' ' -f1)" > message.txt
base64 -d "$F.sig2" > sig.der
openssl dgst -sha256 -verify public.pem -signature sig.der message.txt
```

It prints `Verified OK` when the package is the one that was signed, for that version and that name.

### Verifying the notices file by hand

The same public key, over the file exactly as the website serves it (download it with `curl -o`, which
changes nothing):

```bash
F=news.json
curl -fsS -o "$F" https://mc-server-launcher.vercel.app/news.json
curl -fsS -o "$F.sig" https://mc-server-launcher.vercel.app/news.json.sig
printf 'mcsl-news-v1\n%s' "$(sha256sum "$F" | cut -d' ' -f1)" > message.txt
base64 -d "$F.sig" > sig.der
openssl dgst -sha256 -verify public.pem -signature sig.der message.txt
```

Repeat it with `https://juanp-g.github.io/MC-ServerLauncher/news.json` after publishing a notice: both
addresses have to serve the same bytes, and a CRLF anywhere in the file shows up here as a failure.
