# LocalExile-ShadowMods

Mods by ShadowGhost31 for [LocalExile](https://github.com/LocalExile/LocalExile), the local server for the Path of
Exile 3.29 client.

> These are community mods. They are maintained independently in this repository, not by the LocalExile project, and
> LocalExile does not review or support them. Report problems with them here.

## Mods

| Mod | Version | What it does | Status |
|---|---|---|---|
| [Atlas Ascendancy](mods/atlasascendancy/) (`atlasascendancy`) | 0.3.0 | A separate Atlas ascendancy with its own points, unlocked by completing the Atlas and socketing four Voidstones. Choose, allocate and refund on its own wheel in the Atlas passive tree or with /atlasasc; the effects apply to maps you open. | Released; needs the LECE build after 1.9.0 |

### Atlas Ascendancy status

- **Needs the next LECE build, newer than 1.9.0.** The Atlas ascendancy wheel, the choice window and the mod's own rows
  and node frames come from LocalExile-ClientExtender (LECE) pull request
  [#107](https://github.com/LocalExile/LocalExile-ClientExtender/pull/107). It is merged, but no LECE release has it yet;
  LECE 1.9.0 does not. Until that release, only a LECE built from its `main` branch can run the client half.
- **Needs LocalExile `v0.10.0-beta` or later.**
- **Client 3.29.3d only** for the wheel, the models and the vessel. The server half and `/atlasasc` work with any client
  ([mod README](mods/atlasascendancy/README.md)).

## Install

- **Waypoint:** install LECE first, in a version the mod accepts, then the mod's release ZIP. Waypoint refuses the mod
  while the installed LECE is too old.
- **By hand (server half only):** download `<id>-<version>.zip` from this repository's Releases and unpack its contents
  into `Mods/Binaries/<id>/` of your LocalExile install (`mod.json` directly inside that folder). In game, `/mod` lists
  the installed mods; `/mod_disable <id>` and `/mod_enable <id>` turn one off or on.

## Build

You need the .NET 10 SDK and a LocalExile checkout to compile against (by default `../LocalExile` next to this
repository; pass another with `-p:LocalExileRoot=`).

```powershell
# Server half
dotnet build mods/atlasascendancy/Server/atlasascendancy.csproj -c Release -p:LocalExileRoot=<LocalExile checkout> -p:ModReleaseOutput=<output folder> -p:Precompile=false
```

Without `-p:ModReleaseOutput=` the server half builds into `Mods/Binaries/<id>/` of the LocalExile checkout, where a
running Gateway loads it. The LocalExile projects it references (`GameServer.*`, the `Game` and `Atlas` modules) build
inside that checkout too, so do not point `LocalExileRoot` at a checkout whose Gateway is running unless that is what
you want.

```powershell
# Client half: needs LocalExile.Client.Sdk, from one of
#   -p:_LocalHostSdkPath=<LocalExile.Client.Sdk.dll>   a built SDK assembly (for example from a LECE host build)
#   -p:ClientSdkFeed=<folder>                          a folder holding the LocalExile.Client.Sdk .nupkg
#   -p:NativeModsRoot=<LECE checkout>                  builds the SDK project of a LocalExile-ClientExtender checkout
dotnet build mods/atlasascendancy/Client/AtlasAscendancy.Client.csproj -c Release -p:_LocalHostSdkPath=<LocalExile.Client.Sdk.dll> -p:ModClientOutput=<output folder>
```

Without any of the three, the client project builds nothing (no error).

## Release

`tools/package.py` builds both halves and writes the release ZIP and its `.sha256` file to `out/package/`:

```powershell
python -I tools/package.py atlasascendancy --localexile <LocalExile checkout> --client-sdk <LocalExile.Client.Sdk.dll> --archives <LocalExile/Archives checkout>
```

`--archives` runs the [LocalExile Archives](https://github.com/LocalExile/Archives) checker (`catalogue/discover.py`)
on the result; the Python that runs `package.py` then needs `jsonschema` (`catalogue/requirements.txt`). The checker
alone, from any folder:

```powershell
python -E -s <Archives>/catalogue/discover.py check --local mods/atlasascendancy --zip out/package/atlasascendancy-0.3.0.zip
```

A release is a normal (not draft, not pre-release) GitHub release tagged `<id>-v<version>` with `<id>-<version>.zip`
attached, for the commit whose `mod.json` and `mods.json` carry that version ([Archives author
guide](https://github.com/LocalExile/Archives/blob/main/catalogue/AUTHORS.md)). The `Check` workflow runs the same
checker on every push and pull request and builds each server half against LocalExile `v0.10.0-beta`; it publishes
nothing.

## Repository layout

```text
mods.json                   the mods in this repository (Archives collection index)
mods/Directory.Build.props  shared build settings of the server halves
mods/<id>/                  one mod: mod.json, Server/, Client/, client-assets/, README.md
tools/package.py            builds a mod's release ZIP
.github/workflows/check.yml checks on push and pull request
```

## License

Apache License 2.0 ([LICENSE](LICENSE)). Parts of `mods/atlasascendancy` and `mods/Directory.Build.props` are adapted
from [LocalExile-Mods](https://github.com/LocalExile/LocalExile-Mods), also Apache License 2.0; [NOTICE](NOTICE) lists
them. Every release ZIP carries both files.
