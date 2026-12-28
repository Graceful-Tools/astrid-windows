# Packaging

`scripts/package.ps1` builds the MSIX packages and the bundle over them:

```powershell
powershell -File scripts/package.ps1 -Version 0.1.0.0
```

It publishes the app per architecture, lays each folder out with `AppxManifest.xml` and `Assets/`,
and calls `makeappx` — the Desktop Bridge shape, which is what a Win32 app with no packaged-only
APIs needs. There is no packaging project: the app is one SDK-style csproj, and a `.wapproj` would
mean a second build and a second place for the version number to be wrong.

**The output is unsigned.** Windows will not install an unsigned package, and signing is a
deliberate act with a real certificate — see the approvals section of `CLAUDE.md`.

## Test-installing it on this machine

`scripts/sign-local.ps1` signs a copy of the build with a self-signed test certificate so the
bundle can be installed and started here, which is the only way to know that it does:

```powershell
powershell -File scripts/package.ps1 -Version 0.1.0.0
# from an ELEVATED shell - see below for why -Install needs LocalMachine
powershell -File scripts/sign-local.ps1 -Version 0.1.0.0 -TrustScope LocalMachine -Install -Launch
```

**`-Install` needs `-TrustScope LocalMachine`, and therefore an elevated shell.** Windows validates
an MSIX signature with the AppX deployment service, which is a system service and does not read a
user's certificate store. A certificate trusted only in `Cert:\CurrentUser\TrustedPeople` signs the
package perfectly and then fails to install with `0x800B0109`, "the root certificate of the
signature ... must be trusted" - which reads like a signing fault and is not one. Microsoft's
sideloading instructions say Local Machine -> Trusted People for the same reason. The script refuses
the impossible combination up front rather than signing first and failing two minutes later; the
`CurrentUser` default is still right when you only want to sign.

It creates the certificate in the current user's personal store with the manifest's Publisher as
its Subject (MSIX refuses any mismatch), trusts the public half in the Trusted People store of
whichever `-TrustScope` was asked for, and writes the signed packages to `dist/signed-local/` — the unsigned outputs at the
top of `dist/` are what the Store takes and are never touched. With `-Install` it installs the
bundle and reports which architecture Windows chose; with `-Launch` it starts the app from its
packaged identity and checks the process is the packaged one.

**Install it and then START it.** An install proves almost nothing: the app is framework-dependent
on the Windows App SDK runtime, and until 2026-10-18 the manifest declared no `PackageDependency`
for it, so every package this repo had ever built installed perfectly and then died on the first
line of `Main` with `REGDB_E_CLASSNOTREG` — `AppInstance.GetCurrent()` cannot resolve inside a
package whose manifest does not name the runtime. Unpackaged builds reach it through the
bootstrapper instead, which is why `F5` and the UI smoke tests never saw it. `-Launch` is the
switch that would have caught it; `scripts/tests/packaging-manifest.Tests.ps1` now keeps the
manifest and the csproj's `Microsoft.WindowsAppSDK` version in step, in `predeploy`.

Adding a certificate to a machine's store is a change to the machine, not to this repository,
which is why it took a decision (Jon approved it on 2026-09-13, task edf273c3). The certificate
is named "Astrid local test signing" in certmgr, and `-RemoveCertificate` takes it out again;
`-Uninstall` removes the package.

## Certifying it before the first upload

`scripts/wack.ps1` runs the Windows App Certification Kit over the bundle. Partner Center runs the
same checks at submission, so this only ever buys time — a failure found here arrives in ten
minutes instead of days later, after certification. Worth doing once before the first upload;
unnecessary before every later one.

```powershell
powershell -File scripts/package.ps1 -Version 0.1.0.0
powershell -File scripts/wack.ps1 -Version 0.1.0.0     # from an ADMINISTRATOR shell
```

Elevation is not a policy of ours: the kit installs the package in order to drive it. The run takes
about ten minutes and moves the mouse, so leave the machine alone. The report lands at `wack.xml`
(gitignored) and opens in a browser.

**The kit is not part of the build tools.** The Windows SDK that comes with the VS Build Tools
component `Windows11SDK.26100` does not include `appcert.exe`; it is a feature of the standalone
SDK installer, so the directory exists holding only the SupportedAPIs XML. `wack.ps1` says so and
names the install command rather than letting Windows report a missing file.

## The identity

`store-identity.json` holds the two values Partner Center assigned when the name was reserved
(2026-09-13): the package name `GracefulToolsLLC.AstridTasks` and the publisher, a `CN=` GUID.
The reserved name is **Astrid Tasks** ("Astrid" was taken), so the manifest's
`Package/Properties/DisplayName` and the application's `VisualElements DisplayName` both say
that — the Store rejects a package whose display names are not reserved names. The tile's
`ShortName` and the `astrid://` protocol's display name stay "Astrid"; neither is checked against
the reservation. If Jon later reserves "Astrid" as an additional name, those two display names can
go back.

## The listing

`listing/store-listing.md` is the Partner Center listing, drafted 2026-09-13 (task f91d2f07) to
match the iOS App Store listing for Astrid Tasks: description, features, search terms, the
age-rating answers, and what to put in every other field.

**It is a template since task AWTD-1636; paste the filled copy, not the file.** `package.ps1` writes
`dist/<stem>-<version>.store-listing.md` beside the `.msixupload`, and
`powershell -File scripts/store-listing.ps1 [-Brand acme] [-Version 1.2.3.0]` writes it on its own,
without a publish. Identifying values are `{PLACEHOLDER}`s the brand profile fills (the name, the
upload's file name, the website, the support address, the privacy policy, the copyright holder);
prose that is hosted Astrid's own sits in `<!-- brand: astrid -->` / `<!-- brand: partner -->`
blocks, and a partner gets the second half — guidance and `[TO WRITE: ...]` holes, since their
marketing copy is theirs to write. A value the profile does not give is a `[TO FILL: ...]` hole,
never ours, and the script lists every hole as a warning. **With no profile the output is byte for
byte the listing hosted Astrid has always submitted**: `scripts/tests/store-listing.Tests.ps1`
holds it to a SHA-256, so a deliberate edit to the hosted listing updates that hash in the same
commit. `scripts/lib/store-listing.ps1` has the rules.

`listing/screenshots/` holds the seven
Store screenshots, 2538x1589 PNGs of the debug build showing a made-up person's tasks. No account
and no server are involved: `app/Astrid.App.UITests/StoreScreenshots.cs` invents the lists and
drives the app. Take new ones when the app changes, on an unlocked PC, and look at all seven:

```powershell
dotnet build app/Astrid.App/Astrid.App.csproj -c Debug -r win-arm64 --self-contained false
$env:ASTRID_STORE_SCREENSHOTS = "$PWD\packaging\listing\screenshots"
dotnet test app/Astrid.App.UITests -c Debug --filter StoreScreenshots
```

## The assets

`Assets/` holds three flat-colour PNGs, generated rather than drawn, so the package is valid and
the repository has no binary nobody can explain. They are placeholders: a real icon replaces them
without touching anything else.
