# RunicArtifex.Assets.Packer

`RunicArtifex.Assets.Packer` writes a directory, usually a frontend build output such
as Vite's `dist`, to a canonical Runic Artifex Assets archive. The archive format is
specified in [archive-v1](../../specs/assets/archive-v1.md).

Most applications never run the packer themselves. Set `RaxAssetsDist` in the
application project and `dotnet build` runs it and embeds the archive (see the
[RunicArtifex.Assets README](../../packages/dotnet/RunicArtifex.Assets/README.md#embed-a-vite-build)).
Run the packer directly only when the archive is produced in a separate step,
for example:

- a CI job that builds the frontend once and passes the archive to several
  .NET builds, which embed it with `RaxAssetsEmbeddedArchive`;
- an application that loads an archive file at run time with
  `AssetArchive.Read`;
- inspecting exactly what the build would embed.

The [Assets guide](https://docs.runic-artifex.eu/guides/assets/)
walks through embedding a frontend and serving it from ASP.NET Core or Runic Artifex
Desktop.

## Run it

Run it as `dotnet rax assets pack`, from the
[`RunicArtifex.Tool`](../RunicArtifex.Tool/README.md#pack-an-asset-archive) tool, which
compiles the same command: the same arguments, defaults, exit codes, `RAXAS1xxx`
codes and JSON payload. The JSON `command` is `assets pack` there.

```sh
dotnet rax assets pack Client.Web/dist artifacts/app.rax-assets --trusted-generated-output
```

The packer itself ships inside the `RunicArtifex.Assets` NuGet package and runs on the
.NET 10 runtime; the build runs this copy, so builds do not need `dotnet rax`.
After a restore it is in the NuGet package folder:

```sh
packer="$HOME/.nuget/packages/runicartifex.assets/<VERSION>/tools/net10.0/RunicArtifex.Assets.Packer.dll"
dotnet "$packer" Client.Web/dist artifacts/app.rax-assets --trusted-generated-output
```

Use the folder from `dotnet nuget locals global-packages --list` if
`NUGET_PACKAGES` points elsewhere. Inside this repository, build
`tools/RunicArtifex.Assets.Packer` and use
`tools/RunicArtifex.Assets.Packer/bin/<Configuration>/net10.0/RunicArtifex.Assets.Packer.dll`.
MSBuild finds the packaged copy itself; set `RaxAssetsPackerPath` to use
another build. The build passes `--entry-point $(RaxAssetsEntryPoint)`,
`--exclude $(RaxAssetsDistExclude)` (by default `rax-assets.zip`; setting
the property replaces that default, so list it again to keep it excluded, and
setting it empty in the project file passes no `--exclude`),
`--trusted-generated-output`, and `--no-default-excludes` when
`RaxAssetsDefaultExcludes` is `false`.

```text
RunicArtifex.Assets.Packer [pack] <source-directory> <destination-archive> [options]
```

`pack` is the default command and may be omitted.

| Argument or option | Meaning |
| --- | --- |
| `<source-directory>` | Directory to package. Every regular file below it becomes an asset, except the [default exclusions](#default-exclusions). |
| `<destination-archive>` | Archive to write. The packer writes a temporary file next to it and then replaces it. If the destination is inside the source directory, it is excluded automatically. |
| `--entry-point <path>` | Entry document relative to the source directory. Defaults to `index.html`. It must exist and must not be excluded. |
| `--exclude <paths>` | Asset paths to omit, separated by semicolons. Repeat the option to add more. Paths use `/` and are relative to the source directory. |
| `--trusted-generated-output` | Read the directory as output generated earlier in the same trusted build. See below. |
| `--no-default-excludes` | Also pack `.git` directories and `.env*` files. See [default exclusions](#default-exclusions). |
| `--format human\|json` | Output format. JSON writes one `rax.commandline/1` result with the `rax.assets.pack-result/1` payload `{ "archiveLength": <bytes> }`. `--output` is a hidden former name of this option and is accepted until 2.0. |
| `--help`, `--version` | Show help or the version. |

With `--format json` a successful run writes one line such as:

```json
{"protocol":"rax.commandline/1","requestId":"35dfb3b13110479eb58ca54afd4a51fd","command":"pack","success":true,"exitCode":0,"payloadType":"rax.assets.pack-result/1","payload":{"archiveLength":437},"fault":null,"diagnostics":[]}
```

A failure sets `success` to `false`, `exitCode` to one of the exit codes below
and `fault.code` to the `RAXAS` code. `fault.details` carries the source
directory, entry point or underlying reason. A value that looks like a home,
`/tmp` or `/root` path (`/home/`, `/Users/`, `/root/`, `/tmp/`), a drive or UNC
path, or exception text is shown as `[redacted]`; other absolute paths, such as
macOS `/var/folders/...` or `/srv/...`, are shown as they are. Human output
prints the full message.

The `rax.assets.pack-result/1` payload has one property, `archiveLength`, the
size of the written archive in bytes.

The archive is deterministic: the same files produce the same bytes, so it can
be cached or compared with `cmp`. Since 0.15 the packer reads the archive back
and checks every asset against its SHA-256 digest before it replaces the
destination, because `AssetArchive.ReadEmbedded` no longer checks digests at
run time.

## Verify an archive

```text
RunicArtifex.Assets.Packer verify <archive> [--format human|json]
```

Since 0.15, `verify` checks that an archive is a valid Assets archive
whose assets match their manifest's lengths and SHA-256 digests. The build runs
it on `RaxAssetsEmbeddedArchive` before embedding it (a failure is build
error `RAXAS2006`). It exits with 0 when the archive is valid, and with 1 and
`RAXAS1006` (no such file) or `RAXAS1007` (not a valid archive, with the reason)
otherwise. JSON output writes the `rax.assets.verify-result/1` payload
`{ "assetCount": <count> }`. `verify` is a command of the packer only, not of
`dotnet rax assets`.

## Default exclusions

Since 0.11 the packer leaves out, at any depth, `.git` directories and files
and files whose names start with `.env` (such as `.env`, `.env.local` and
`.envrc`), compared without case. Such files in a build output are usually
repository data or secrets that a build tool copied by accident. Human output
names how many entries were left out. Pass `--no-default-excludes`, or set
`RaxAssetsDefaultExcludes` to `false` in the project, to pack them. An entry
point that a default pattern matches is `RAXAS1002`.

A source map (`*.map`) is packed, because some applications ship them on
purpose, but the packer writes warning `RAXAS1005` with their count and the first
path to standard error, in MSBuild's canonical `warning RAXAS1005: …` form: a
build reports it as a build warning, and `<NoWarn>$(NoWarn);RAXAS1005</NoWarn>`
silences it. Leave the maps out with `--exclude` or `RaxAssetsDistExclude`,
or turn them off in the frontend build (Vite's `build.sourcemap`).

## `--trusted-generated-output`

Without this option the packer opens every directory and file through pinned
Linux handles. A file or directory that is swapped for a symbolic link while the
packer runs cannot redirect it outside the source directory. This mode requires
Linux; on other systems the packer fails with `RAXAS1004`.

With `--trusted-generated-output` the packer uses ordinary file APIs and works
on Linux, Windows and macOS. It still rejects symbolic links and reparse points
that it sees, but it assumes that nobody changes the directory while it runs.
The MSBuild integration always uses this mode, because the directory is output
of the same build.

Use the option when the source directory was produced by your own build or CI
job and no other process can write to it. Leave it off on Linux when the
directory can be modified by a less trusted process, such as a shared upload or
a directory another user can write.

## Exit codes and errors

| Exit code | Meaning |
| --- | --- |
| `0` | The archive was written (`verify`: the archive is valid). |
| `1` | The archive could not be packed: the source directory does not exist (`RAXAS1001`), the entry point does not exist or was excluded (`RAXAS1002`), packing failed (`RAXAS1003`), for example because of an invalid asset path, a symbolic link or an I/O error, or the pinned mode is unavailable on this OS (`RAXAS1004`). `verify`: the archive does not exist (`RAXAS1006`) or is not valid (`RAXAS1007`). |
| `2` | Usage or validation error: an invalid command line, such as a missing argument. |
| `3` | Internal failure. |
| `130` | Cancelled. |

Human output writes the result to standard output and the error message to
standard error. Warning `RAXAS1005` goes to standard error in both output
formats and does not change the exit code. A failed run leaves an existing destination archive unchanged.
