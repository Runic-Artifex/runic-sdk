# Diagnostics

Every diagnostic ID that a Runic Artifex SDK package reports has an entry here, except
the experimental API IDs, which [Experimental APIs](experimental.md) describes.
The [release policy](../eng/release/README.md#what-counts-as-breaking) lists the
families and what may change in them. Build errors, `dotnet rax`
failures, the asset packer and RunicArtifex.Create link to their entry at the release
tag of the package that reported them, so the text matches the version you use.
Change the tag in the address to read another release.

Each entry starts with what the ID means. **Fix** says what to change.

- [Bridge code generator (`RAXBRIDGE`)](#bridge-code-generator)
- [`dotnet rax` (`RAXTOOL`, `RAXDEV`, `RAXSIZE`, `RAXCLI`)](#dotnet-rax)
- [Asset packer and RunicArtifex.Assets build (`RAXAS`)](#asset-packer)
- [Runic Artifex Desktop build (`RAXDESK`)](#runic-artifex-desktop-build)
- [Application icon (`RAXICON`)](#application-icon)
- [Navigation ReactiveUI build (`RAXNAV`)](#navigation-reactiveui-build)
- [RunicArtifex.Create (`RAXCREATE`)](#runicartifexcreate)
- [Privileged actions (`RAXPA`)](#privileged-actions)
- [D-Bus source generator (`RAXDBUS`)](#d-bus-source-generator)
- [Privileged actions on Windows (`RAXEL`)](#privileged-actions-on-windows)
- [RunicArtifex.Platform analyzers (`RAXPLAT`)](#runicartifexplatform-analyzers)
- [Vite plugin (`RAXVITE`)](#vite-plugin)

## Bridge code generator

`RunicArtifex.Application.Views` generates the Bridge and the TypeScript clients after the
model assembly compiles. It reports every ViewModel's first problem in one
build. An error names the type and member, points at its source line when the
assembly has a portable PDB (the default), and ends with the link to its entry.
The `RunicArtifex.Application.Views` build targets report the codes that concern the
frontend and the build itself. Warnings don't fail the build unless the project
treats warnings as errors; the warnings the generator reports itself repeat on
builds that reuse the cached generation. Every other code fails the build, except
`RAXBRIDGE038`, which the runtime throws when an application runs Bridges
built against another Runic Artifex release. `RAXBRIDGE` errors
come from this post-compile step: they appear after a build, link to the source
line, and a warning is suppressed per project with `NoWarn`. Since 0.20 a Roslyn
analyzer in `RunicArtifex.Application.Views` also reports the errors that the source
alone shows, while you type, with code fixes for the mechanical ones, and some
warnings, which it then reports in the build too: see
[Errors and warnings while you type](#errors-and-warnings-while-you-type). The
[generator section](../packages/dotnet/RunicArtifex.Application.Views/README.md#generator-diagnostics)
of the RunicArtifex.Application.Views guide links here.

[`raxbridge-diagnostics.json`](raxbridge-diagnostics.json) lists the same
codes for tools: each with its `id`, `severity` (`error` or `warning`) and
`title`, the Problem column below. The generator writes it from its code table
(`--list-diagnostics`); `schemaVersion` 1 may gain members, and the sets of IDs
and severities are open.

| ID | Severity | Reported by | Problem |
| --- | --- | --- | --- |
| [`RAXBRIDGE001`](#raxbridge001) | Error | Generator, or the build targets when the generator is missing | Invalid generator invocation or build configuration, generated output that cannot be written, or a missing generator |
| [`RAXBRIDGE002`](#raxbridge002) | Error | Generator | A CommunityToolkit `ObservableValidator` ViewModel in a Native AOT publish |
| [`RAXBRIDGE003`](#raxbridge003) | Error | Generator; the analyzer while you type | A value type that is not a supported bridge value |
| [`RAXBRIDGE004`](#raxbridge004) | Error | Generator; the analyzer while you type | Two generated names collide, or a command's client member is reserved in TypeScript |
| [`RAXBRIDGE005`](#raxbridge005) | Error | Generator | An assembly, a Runic Artifex View or a bridged member's type could not be loaded |
| [`RAXBRIDGE006`](#raxbridge006) | Error | Generator; the analyzer while you type | No Window or View class, or an invalid class or View contract |
| [`RAXBRIDGE007`](#raxbridge007) | Error | Generator; the analyzer while you type | A ViewModel class has an unsupported shape |
| [`RAXBRIDGE008`](#raxbridge008) | Error | Generator; the analyzer while you type | A state property, ViewModel content member or append-only text has an unsupported shape |
| [`RAXBRIDGE009`](#raxbridge009) | Error | Generator; the analyzer while you type | A command has an unsupported name or shape |
| [`RAXBRIDGE010`](#raxbridge010) | Error | Generator; the analyzer while you type | A `[RaxCollection]` member is not a keyed collection of DTO rows |
| [`RAXBRIDGE011`](#raxbridge011) | Error | Generator; the analyzer while you type | A ReactiveUI interaction is not a get-only property |
| [`RAXBRIDGE012`](#raxbridge012) | Error | Generator; the analyzer while you type | A `[RaxFailure]` declaration is misplaced, repeated or names an unsupported type |
| [`RAXBRIDGE013`](#raxbridge013) | Warning | The analyzer, while you type and in the build; the generator without it | A ViewModel that a content slot admits has no View |
| [`RAXBRIDGE014`](#raxbridge014) | Error | Build targets | The frontend directory or its `package.json` is missing |
| [`RAXBRIDGE015`](#raxbridge015) | Warning | Build targets | A project declares Views, but generation is off |
| [`RAXBRIDGE016`](#raxbridge016) | Error | Build targets | The frontend install or build command failed without a located error |
| [`RAXBRIDGE017`](#raxbridge017) | Error | Build targets | A build property or item uses a former name |
| [`RAXBRIDGE018`](#raxbridge018) | Error | Build targets | A referenced assembly already declares the generated composition type |
| [`RAXBRIDGE019`](#raxbridge019) | Warning | Build targets | The build cannot tell which host's Views client to copy |
| [`RAXBRIDGE020`](#raxbridge020) | Warning | Generator | Types were skipped because an assembly they need could not be loaded |
| [`RAXBRIDGE021`](#raxbridge021) | Error | Build targets | The external `node_modules` could not be linked |
| [`RAXBRIDGE022`](#raxbridge022) | Error | Build targets | `NoBuild=true` finds no generated Bridge code to reuse |
| [`RAXBRIDGE023`](#raxbridge023) | Error | Build targets | The application references Runic Artifex ReactiveUI adapters of both ReactiveUI flavors |
| [`RAXBRIDGE024`](#raxbridge024) | Error | Generator, or the build targets when the generator fails without reporting an error | An internal generator error |
| [`RAXBRIDGE025`](#raxbridge025) | Error | Generator; the analyzer while you type | A ReactiveUI command or interaction without the Runic Artifex ReactiveUI adapter of its flavor |
| [`RAXBRIDGE026`](#raxbridge026) | Error | Build targets | The frontend, or its JavaScript workspace, declares dependencies but has no lock file for the default install |
| [`RAXBRIDGE027`](#raxbridge027) | Error | Generator; the analyzer while you type | A `[RaxCommandKey]` declaration is misplaced, or its resolver is missing or has an unsupported shape |
| [`RAXBRIDGE028`](#raxbridge028) | Warning | The analyzer, while you type and in the build; the generator without it | A `[RaxOperationRetirement]` declaration reaches no operation |
| [`RAXBRIDGE029`](#raxbridge029) | Warning | Build targets | `RaxApplicationFrontendPackageManager` is not `npm`, `pnpm` or `bun` |
| [`RAXBRIDGE030`](#raxbridge030) | Warning | Build targets | `RaxApplicationFrontendDelivery` is unknown, or Embedded cannot apply |
| [`RAXBRIDGE031`](#raxbridge031) | Warning | The analyzer, while you type and in the build; the generator without it | A type implements an IValidatableViewModel that is not ReactiveUI.Validation's |
| [`RAXBRIDGE032`](#raxbridge032) | Warning | The analyzer, while you type and in the build; the generator without it | An observable collection of DTO rows is not a `[RaxCollection]` |
| [`RAXBRIDGE033`](#raxbridge033) | Warning | Build targets | The .NET SDK or Bun is older than this release supports |
| [`RAXBRIDGE034`](#raxbridge034) | Warning | The analyzer, while you type and in the build; the generator without it | A `[RaxPresentationScoped]` declaration reaches no Bridge command |
| [`RAXBRIDGE035`](#raxbridge035) | Error | Generator; the analyzer while you type | A `ViewRequest` or `ViewQuestion` member is not a get-only property |
| [`RAXBRIDGE036`](#raxbridge036) | Error | Generator | A ViewModel does not publish a member of a `[RaxSharedClient]` interface alike, or the interface cannot have a shared client |
| [`RAXBRIDGE037`](#raxbridge037) | Error | Build targets | The build has no Runic Artifex Translations ESM for the page, or its directory holds other files |
| [`RAXBRIDGE038`](#raxbridge038) | Error | Runtime | Generated Bridges were built against another Runic Artifex release than the running runtime |
| [`RAXBRIDGE039`](#raxbridge039) | Warning | The analyzer, while you type and in the build; the generator without it | A `[RaxOperationClose]` declaration reaches no operation |
| [`RAXBRIDGE050`](#raxbridge050) | Error | Generator; the analyzer while you type | A `[RaxRowEditor]` method matches no single keyed collection or has an unsupported signature |
| [`RAXBRIDGE051`](#raxbridge051) | Error | Generator; the analyzer while you type | A keyed collection has more than one `[RaxRowEditor]` method |
| [`RAXBRIDGE052`](#raxbridge052) | Error | Generator; the analyzer while you type | The rows of a `[RaxRowEditor]` collection cannot be copied with one cell changed |
| [`RAXBRIDGE053`](#raxbridge053) | Warning | The analyzer, while you type and in the build; the generator without it | An object inside an editable row cannot be copied, so it has no fields below it |
| [`RAXBRIDGE060`](#raxbridge060) | Error | Generator; the analyzer while you type | A `RaxQueryCollection` member has an unsupported shape |
| [`RAXBRIDGE065`](#raxbridge065) | Error | Generator; the analyzer while you type | A RaxBlob is read from the page: a command input, an interaction result or a checked field |
| [`RAXBRIDGE070`](#raxbridge070) | Error | Generator; the analyzer while you type | A `[RaxRegionCollection]` is not on a get-only NavigationSelection property, or its content type is unsupported |
| [`RAXBRIDGE071`](#raxbridge071) | Error | Generator; the analyzer while you type | A region collection's select or close client method collides with another client member |
| [`RAXBRIDGE072`](#raxbridge072) | Warning | Generator | A `[RaxDevelopmentOnly]` declaration on an interaction or view request has no effect |
| [`RAXBRIDGE073`](#raxbridge073) | Error | Generator | A ReactiveUI interaction's `[RaxInteractionTimeout]` is not a timeout |
| [`RAXBRIDGE074`](#raxbridge074) | Error | Generator | A `[RaxInteractionTimeout]` is on a view question |
| [`RAXBRIDGE075`](#raxbridge075) | Warning | Build targets | `RaxDevelopmentOnlyViews` or `RaxBridgeBlobs` is neither auto nor true |
| [`RAXBRIDGE076`](#raxbridge076) | Warning | Generator | A generated client loses its declaration map or comments because an assembly has no PDB |
| [`RAXBRIDGE077`](#raxbridge077) | Error | Generator | A ViewModel property is marked both [RaxInclude] and [RaxIgnore] |
| [`RAXBRIDGE078`](#raxbridge078) | Warning | Generator | A [RaxInclude] declaration on a ViewModel member that the Bridge cannot publish has no effect |
| [`RAXBRIDGE079`](#raxbridge079) | Error | Generator | A RaxApplicationFrontendClientModule names an assembly that is not referenced or not built as a client library |
| [`RAXBRIDGE080`](#raxbridge080) | Error | Generator | A mapped client library's ViewModel also has Views in another assembly |
| [`RAXBRIDGE081`](#raxbridge081) | Error | Generator | A mapped client library's ViewModel presents content of another owner, or a shared client's implementers have different owners |
| [`RAXBRIDGE082`](#raxbridge082) | Error | Build targets; generator | A RaxApplicationFrontendClientModule item has no Specifier, a relative one, or a duplicate Include |
| [`RAXBRIDGE083`](#raxbridge083) | Warning | Generator | A mapped client library declares no View, so its RaxApplicationFrontendClientModule item does nothing |
| [`RAXBRIDGE084`](#raxbridge084) | Error | Build targets | The TypeScript emitter cannot run: no Node.js or Bun, or no emitter in the frontend's `@runic-artifex/views` |
| [`RAXBRIDGE085`](#raxbridge085) | Error | Build targets | A package of a former ID is in the package graph |
| [`RAXBRIDGE086`](#raxbridge086) | Error | Build targets | An environment variable of a former name is set |
| [`RAXBRIDGE087`](#raxbridge087) | Error | Build targets | The frontend is below a JavaScript workspace that does not list it |
| [`RAXBRIDGE088`](#raxbridge088) | Error | Build targets | A file that a frontend package exports does not exist after its build |
| [`RAXBRIDGE089`](#raxbridge089) | Warning | Build targets | A workspace member declares another package manager than its workspace |
| [`RAXBRIDGE090`](#raxbridge090) | Error | Build targets | The frontend's package manager or JavaScript runtime does not run |
| [`RAXBRIDGE091`](#raxbridge091) | Warning | Build targets | `RaxApplicationFrontendInstallMode` is not Auto, Always or Never |
| [`RAXBRIDGE092`](#raxbridge092) | Error | Build targets | A web bundle cannot be written for a project whose frontend build is off |
| [`RAXBRIDGE093`](#raxbridge093) | Error | Build targets | The prebuilt frontend directory has no usable entry for the project |
| [`RAXBRIDGE094`](#raxbridge094) | Error | Build targets | A prebuilt frontend was built from other Views than the build's |
| [`RAXBRIDGE095`](#raxbridge095) | Error | Build targets | A prebuilt frontend was built for another host |
| [`RAXBRIDGE096`](#raxbridge096) | Warning | Build targets | An optimized build takes a development build of a prebuilt frontend |
| [`RAXBRIDGE097`](#raxbridge097) | Error | Build targets | `dotnet tool restore` failed for the Runic Artifex Translations tool |

### Errors and warnings while you type

The generator runs after a build's bootstrap compile and is skipped in the
design-time builds that IDEs run, so on its own it reports these errors only
after a build. Since 0.20, `RunicArtifex.Application.Views` also ships Roslyn
analyzers that check the rules the source alone shows. Visual Studio, Rider and
VS Code's C# extension report them as you type, with the generator's ID,
message and help link, and offer a code fix where the fix is mechanical. A
project that references `RunicArtifex.Application.Views` through a host adapter gets
them too.

They check the ViewModels of the Windows and Views that the project declares,
in a project whose build generates its own Bridges
(`RaxApplicationFrontendGenerationEnabled`, without
`RaxApplicationFrontendModelAssembly`), as the generator does.

| ID | Reported while you type | Code fix |
| --- | --- | --- |
| `RAXBRIDGE004` | A command whose client member is reserved in TypeScript, such as `NewCommand` or `ThenCommand`; two ViewModels with the same Bridge name; two Views with the same presentation kind; two generated files whose names differ only in case, or a ViewModel named `TypesViewModel`; two state properties with one wire name (`[RaxAlias]`, `[JsonPropertyName]`); two generated client members of one name, such as `setCount` of a settable `Count` and a `SetCountCommand`, or `canReset` of a `CanReset` property and a `ResetCommand`; a state property named `validation` beside generated validation; two interactions of one name | Rename the command, or its CommunityToolkit `[RelayCommand]` method, to the suggested name |
| `RAXBRIDGE006` | A Window or View that is not public and top-level; a `[RaxViewContract]` name that is not letters and digits; a second View of a ViewModel with the same contract; a content slot with a contract that a ViewModel it admits has no View for | Make the class public |
| `RAXBRIDGE007` | A ViewModel that does not implement `INotifyPropertyChanged`, is not a public top-level class, or has no state, command or interaction | Make the class public |
| `RAXBRIDGE008` | A public setter on a `NavigationRegion<T>`, `NavigationSelection`, ViewModel content or ViewModel collection; a `NavigationRegion<object>`; a region whose content no ViewModel with a View has; a list of ViewModels that no View presents; a `[RaxAppendOnlyText]` member that is not a read-only `string`; a blank `[JsonPropertyName]` | Make the setter private |
| `RAXBRIDGE009` | A command whose name does not end with `Command`; a plain `ICommand` without `[RaxCommandInput]` or `[RaxCommandKey]`; `[RaxCommandResult]` on a command that is not a ReactiveUI command | Add the `Command` suffix |
| `RAXBRIDGE003` | A value the generator cannot bridge, in a state property, a command input, result, key or failure, an interaction or a view request, with the generator's path, such as `MainViewModel.Box.link: System.Uri is not an explicitly supported bridge value`: unsupported types, collections and dictionaries, recursive or empty DTOs, `[Flags]` enums, wire-name collisions, unions and codecs, and a DTO the page sends that has no usable constructor | None |
| `RAXBRIDGE010` | A `[RaxCollection]` with a public setter, of nullable or non-DTO rows, or whose key is not a nonnullable `string`, `Guid`, `Int32` or `Int64` row property | Make the setter private |
| `RAXBRIDGE011` | A ReactiveUI interaction with a public setter | Make the setter private |
| `RAXBRIDGE012`, `RAXBRIDGE027` | `[RaxFailure]` or `[RaxCommandKey]` on a ViewModel member that is not a Bridge command or its `[RelayCommand]` method, or on both the command property and its method | None |
| `RAXBRIDGE012` | A failure type that is `object`, an exception or `Nullable<T>` | None |
| `RAXBRIDGE027` | `[RaxCommandKey]` beside `[RaxCommandInput]` or on a command without a parameter; a resolver that is missing, overloaded, private or protected, takes other parameters than the key (and a `CancellationToken` when asynchronous), or does not return the command's parameter | None |
| `RAXBRIDGE025` | A ReactiveUI command or interaction without a Runic Artifex ReactiveUI adapter, or an interaction of the other flavor than the adapter's | None |
| `RAXBRIDGE035` | A `ViewRequest<T>` or `ViewQuestion<TInput, TOutput>` that is not get-only | Make the setter private |
| `RAXBRIDGE060` | A `RaxQueryCollection<TRow, TKey>` with a public setter, with `[RaxCollection]` or `[RaxAppendOnlyText]`, with a key that is not a `string`, `Guid` or `Int32`, or with rows that are no DTOs | Make the setter private |
| `RAXBRIDGE065` | A `RaxBlob` the page would send: a command input, an interaction result or a settable member | None |
| `RAXBRIDGE050`, `RAXBRIDGE051`, `RAXBRIDGE052` | A `[RaxRowEditor]` that matches no single keyed collection, names a query collection or has another signature than `void Edit(TKey key, TRow row)` (and `RaxRowEdit`); two editors of one collection; rows that cannot be copied with one cell changed | None |
| `RAXBRIDGE070` | `[RaxRegionCollection]` on a property that is not a `NavigationSelection`, on one with a public setter, with the content type `object`, or with content that no ViewModel with a View has | Make the setter private |
| `RAXBRIDGE071` | A region collection's `select{Name}` or `close{Name}` client method that another client member already uses | None |
| `RAXBRIDGE013` (warning) | A ViewModel without a View that a content slot or navigation region admits, at that ViewModel | None |
| `RAXBRIDGE028`, `RAXBRIDGE039` (warnings) | `[RaxOperationRetirement]` or `[RaxOperationClose]` that reaches no operation, or whose value is not one of the enum's | None |
| `RAXBRIDGE031` (warning) | The ViewModel or a type of its values implements an `IValidatableViewModel` that is not ReactiveUI.Validation's | None |
| `RAXBRIDGE032` (warning) | An observable collection of DTO rows that is not a `[RaxCollection]` | Declare `[RaxCollection(nameof(Row.Id))]` when the rows have a nonnullable `Id` or `Key` |
| `RAXBRIDGE053` (warning) | An object inside an editable row that cannot be copied, so it has no fields below it | None |
| `RAXBRIDGE034` (warning) | `[RaxPresentationScoped]` on a member that is not a Bridge command or its `[RelayCommand]` method, also in a base class | None |

A private setter keeps the property assignable from the ViewModel and takes it
off the page. A rename of a CommunityToolkit command renames its method, so the
generated command property changes its name too.

The generator stays the authority. It checks everything else after a build,
such as shared clients (`RAXBRIDGE036`, also their module names), Native AOT
(`RAXBRIDGE002`), types it cannot load, and the ViewModels of another
assembly, and it reports these errors as before. The analyzer builds each
value's graph from the source as the generator builds it from the assembly; a
message that names a constructed generic type, such as
``HashSet`1[[System.String, System.Private.CoreLib, ...]]``, may name another
assembly for a type argument that the runtime forwards, where the generator
names the one it loaded. A build reports each error once: the generator runs before the compiler
and stops the build at its first error for each ViewModel, so the compiler,
which runs the analyzer, never reaches them. The analyzer reports every problem
it finds at once, where the generator reports a ViewModel's first.

The warnings in the table are the analyzer's in the build too. When the
project's compile runs the analyzer, the generator leaves these warnings about
the project's own declarations to it, so the compiler reports each once, in the
build and while you type. Like any compiler warning they follow `NoWarn`,
`TreatWarningsAsErrors`, `WarningsAsErrors`, `.editorconfig` severities
(`dotnet_diagnostic.RAXBRIDGE013.severity = none`) and `#pragma warning
disable`, and they are reported only when the compiler runs, not on a build that
finds the project up to date. The generator reports them itself when analyzers
are off (`RunAnalyzers=false`, `RunAnalyzersDuringBuild=false`, or a build that
Visual Studio starts for running or testing), for a `RaxApplicationFrontendModelAssembly`
or a ViewModel of another assembly, and next to an error, which stops the build
before the compiler. Before 0.20 the generator reported them in every build,
and `TreatWarningsAsErrors`, `.editorconfig` and `#pragma` did not apply to
them. The generator's other warnings (`RAXBRIDGE020`, `072` and `076`) need the compiled
assembly and appear only after a build. They, and the build targets' warnings, are
MSBuild warnings: since 0.20 a project with `TreatWarningsAsErrors` makes them
errors too, unless `WarningsNotAsErrors` or `NoWarn` names them, and
`WarningsAsErrors` makes a named one an error as before. `.editorconfig` and
`#pragma` do not reach them.

### RAXBRIDGE001

The generator invocation or build configuration is invalid, the generator cannot
write its output, or the generator is missing from the `RunicArtifex.Application.Views`
package. An example is a malformed `RaxApplicationFrontendCompositionType`.
Before 0.10 this code also covered internal generator errors, which are now
[`RAXBRIDGE024`](#raxbridge024).

**Fix:** correct the build property, or make the generated directories
writable. A missing generator means an incomplete restore: restore the project
again.

### RAXBRIDGE002

A CommunityToolkit `ObservableValidator` ViewModel is in a Native AOT publish.
Its validation is not supported under Native AOT.

**Fix:** publish framework-dependent until its validation is verified under AOT.

### RAXBRIDGE003

A state, command or interaction value type is not a supported bridge value. The
message names the member path, for example `EditorViewModel.Current.value`.

**Fix:** use a supported scalar, collection, public DTO, `[RaxUnion]` or
`[RaxCodec]` type. Exclude computed DTO properties with
`[RaxIgnore]` or an unconditional `[JsonIgnore]`, or remove `[assembly: RaxIncludeJsonIgnored]`, as described under
[Shared DTO exclusions](../packages/dotnet/RunicArtifex.Application.Views/README.md#shared-dto-exclusions).
A `NavigationResult<T>` holds .NET content: return its `Outcome`, a
`NavigationOutcome`, instead.

### RAXBRIDGE004

Two generated names collide: ViewModel names, presentation kinds, state wire
names, the reserved `validation` field, interactions, view requests, client
members, or generated files (including a hand-written `types.ts`). Since 0.13 (Views
protocol 4) requests name their kind and member, so host route names no longer
collide, and a state member may be named `revision`. A
generated TypeScript module that declares one name twice would collide too.
Since 0.10 the generated C# bridges are in the
`RunicArtifex.Application.Views.Generated.Bridges` namespace, so a type of yours named
like one (`CounterBridge` beside `CounterViewModel`) no longer collides.

A command whose client member is reserved in a TypeScript object collides with
the object itself: `new` (a construct signature), `then` (a thenable client),
`constructor`, `__proto__`, `toJSON`, `toString` or `valueOf`.

A command without an argument publishes its availability as `canX` state, so a
state property of that wire name collides with it, unless the command declares
the property as its availability with CommunityToolkit's
`[RelayCommand(CanExecute = nameof(CanX))]`; then the property is written once,
as the availability.

The generator's own TypeScript bindings, such as the client's wire type,
runtime imports and page reference caches, never collide with names derived
from your types: when a ViewModel is named `WireViewModel` or `ViewViewModel`,
the module uses `_WireState` or imports `ViewClient as _ViewClient` instead.

A `[RaxSharedClient]` interface's shared client declares `{Name}PageReference`,
which every implementing ViewModel's module imports. When that is also the page
reference of a presentation kind, such as `OrdersPagePageReference` for the
shared client `OrdersPage` and `OrdersView` with `[RaxViewContract("Page")]`,
or `OrdersPageReference` for an interface `IOrders` beside `OrdersViewModel`,
the error asks for another name: set `[RaxSharedClient(Name = "…")]`.

**Fix:** rename one member or type, or set a wire name with `[RaxAlias]`.
Rename a reserved command; the message suggests a name, such as `CreateCommand`
for `NewCommand`.

### RAXBRIDGE005

The model assembly or one of its dependencies could not be loaded, a Runic Artifex View
could not be loaded, or a ViewModel member that the Bridge exposes has a type
from an assembly the generator cannot load. The generator runs on
Microsoft.NETCore.App and loads the shared frameworks that the build references,
such as Microsoft.AspNetCore.App, but never Microsoft.WindowsDesktop.App: types
that need WPF or Windows Forms are skipped unless they are Views, and a bridged
member with such a type is reported at that member.

**Fix:** mark a WPF- or Windows Forms-typed ViewModel member `[RaxIgnore]`, or
expose a Bridge value instead. Otherwise check the bootstrap output and that
every Runic Artifex package has the same version. `dotnet rax doctor` reports packages
from different releases.

### RAXBRIDGE006

A Window or View class, or its View contract, is invalid. The assembly has no
Window or View class (an error only when generation is required, see
[Build properties](../packages/dotnet/RunicArtifex.Application.Views/README.md#build-properties)),
one is not public, top-level, concrete and closed, or a View contract is
invalid, duplicated or missing.

**Fix:** make the class public and top-level. Give each `[RaxViewContract]` a
unique letters-and-digits name. When the assembly has no Window or View, declare
one, or, in a project that only uses another project's generated Bridges, turn
generation off with `<RaxApplicationFrontendGenerationEnabled>false</RaxApplicationFrontendGenerationEnabled>`.
A test project does not need this unless it sets one of the properties that
require generation: generation stays off in a project with `IsTestProject`
(Microsoft.NET.Test.Sdk and TUnit set it) and, since 0.14, in one that
references `RunicArtifex.Application.Testing` directly, such as a console test runner,
when it declares no Window or View of its own.

### RAXBRIDGE007

A ViewModel class has an unsupported shape. It does not implement
`INotifyPropertyChanged`, is not a public top-level class, or has no state,
command or interaction.

**Fix:** change the ViewModel declaration.

### RAXBRIDGE008

A state property or ViewModel content member has an unsupported shape. A state
property has no public getter or an empty wire name, ViewModel content, a
`NavigationRegion<TContent>` slot or a `NavigationSelection` slot has a public
setter, a ViewModel collection's item type has no registered View, or a region
slot is a `NavigationRegion<object>` or has no ViewModel with a registered View
that is a `TContent`, or a `[RaxAppendOnlyText]` member is not a read-only
`string` or `string?` state property.

**Fix:** add a getter, make content read-only to the web view (the web view
selects a `NavigationSelection`'s region through a command that calls
`SelectAsync`), register a View for the item or content type, give the region a
specific content interface or base class, or make an append-only text a
read-only `string` or `string?`, or remove the attribute.

### RAXBRIDGE009

A command has an unsupported name or shape. Its name does not end with
`Command`, its shape is unsupported, or a non-ReactiveUI command has
`[RaxCommandResult]`.

**Fix:** rename the command, or use a supported CommunityToolkit, ReactiveUI or
`[RaxCommandInput]` command.

### RAXBRIDGE010

A `[RaxCollection]` member is not a keyed collection of DTO rows: it is not a
read-only, non-nullable collection of DTO rows, or its key is not a non-nullable
`string`, `Guid` or `Int32` row property.

**Fix:** change the collection or its key.

### RAXBRIDGE011

A ReactiveUI interaction has no public getter or has a public setter. An
interaction's `[RaxInteractionTimeout]` that is not a timeout is
[`RAXBRIDGE073`](#raxbridge073).

**Fix:** expose the interaction as a get-only property.

### RAXBRIDGE012

A `[RaxFailure]` declaration is misplaced, repeated or names an unsupported
type. It is on a member that is not a Bridge command or its `[RelayCommand]`
method, is on both the property and the method, or names `object`, an
exception or `Nullable<T>`.

**Fix:** declare one failure type per command: any Bridge value type, typically
a DTO, an enum or a `[RaxUnion]`. A failure type the Bridge cannot encode is
`RAXBRIDGE003` at `{Model}.{Command}.failure`.

### RAXBRIDGE013

A warning. A public, concrete ViewModel in the application assembly fits a
ViewModel content property, ViewModel collection or `NavigationRegion<TContent>`
slot but has no View, and no View of a base class that the slot admits presents
it, so pushing or presenting it there throws `NotSupportedException` naming the
slot and the type. Broad slot types are not checked: framework types (System,
ReactiveUI, CommunityToolkit), a type the slot's owner or a Window's ViewModel
also derives from or implements, and a type that more than eight ViewModels
without a View could fill. The analyzer reports it at that ViewModel while you
type and in the build (see
[Errors and warnings while you type](#errors-and-warnings-while-you-type)).

**Fix:** add a View, such as
`public sealed partial class SettingsView : RaxView<SettingsViewModel>;`, with
the slot's `[RaxViewContract]` if it has one. If the type is never presented
there, suppress the warning with `<NoWarn>$(NoWarn);RAXBRIDGE013</NoWarn>`.

### RAXBRIDGE014

The `RunicArtifex.Application.Views` build targets report this error, not the generator. A
project declares Runic Artifex Views and builds its frontend, but `RaxApplicationFrontendDirectory`
does not exist or, with the default frontend build command, has no
`package.json`. The generated TypeScript client would have no package to build
in.

**Fix:** create the frontend in that directory, set
`RaxApplicationFrontendDirectory` to your frontend package directory, or set
`RaxApplicationFrontendBuildEnabled=false` when another tool builds the frontend.

### RAXBRIDGE015

A warning from the `RunicArtifex.Application.Views` build targets. A project declares a
Runic Artifex Window or View, but Bridge generation is off by default because it
references no host adapter (`RunicArtifex.Application.Views.Desktop`,
`RunicArtifex.Application.Views.CsWebUi` or `RunicArtifex.Application.Views.Wpf`) and does not
reference `RunicArtifex.Application.Views` directly. No bridge, `AddRaxViews()` or
TypeScript client is generated for it.

**Fix:** set `RaxApplicationFrontendGenerationEnabled=true` to generate in that
project, or `RaxApplicationFrontendGenerationEnabled=false` when another project
generates its Views, which also silences the warning.

### RAXBRIDGE016

The `RunicArtifex.Application.Views` build targets report this error, not the generator. The
frontend install or build command failed without reporting an error in the
canonical `file(line,column): error CODE: text` form (a Vite or package-manager
error, for example), or the install created no `node_modules` for declared
dependencies. The command's own output is printed above the error.

Errors that `tsc` and `vue-tsc` print are logged with their codes and
locations instead, and those of a failed `svelte-check` as
`file(line,column): error : text`, so an IDE links them to the source line.

**Fix:** fix the problem the command reports, or run `dotnet rax doctor` to
check the package manager and lock file.

### RAXBRIDGE017

An error from the `RunicArtifex.Application.Views` build targets. The project, one of
its imports (such as `Directory.Build.props`) or the command line sets a build
property or item by a former name, which no longer applies:

- the `RunicBridge*` and `RunicViewsWindowProject` names of 0.7.0-preview.6 and <!-- rax-rename: keep -->
  earlier; since 0.7.0-preview.7 every property of these targets starts with
  `RaxApplicationFrontend`. The
  [renamed-names table](../packages/dotnet/RunicArtifex.Application.Views/README.md#moved-and-renamed-since-070-preview6)
  lists every rename.
- `RunicApplicationId` without `ApplicationId`, and `RunicApplicationName`
  without `ApplicationTitle`, which the `runic-app` template of 0.8 and earlier <!-- rax-rename: keep -->
  declared. The application's identity is MSBuild's `ApplicationId` and
  `ApplicationTitle`, which the template sets since 0.9 and which
  `RunicArtifex.Platform.MacOS` and `RunicArtifex.Platform.Linux.Polkit` read.
- `RunicApplicationFrontendReactiveUiFlavor` (and its former name
  `RunicBridgeReactiveUiFlavor`), removed in 0.10. The build infers the
  ReactiveUI flavor from the Runic Artifex ReactiveUI adapter the project references:
  System.Reactive with `RunicArtifex.Application.Views.ReactiveUI.Reactive`, otherwise
  ReactiveUI.Primitives.

Until 0.9 this was a warning and the old name still applied. The message names
the new property. Since 0.24 the renamed names are the MSBuild list of the
old-name guards (D079.11, `RunicArtifex.Sdk.RenamedNames.targets`, generated from
`packages/dotnet/RunicArtifex.Application.Views/rename/old-names.json`), which
`RunicArtifex.Desktop` ships too; `RAXBRIDGE085` and `RAXBRIDGE086` report old
package IDs and environment variables.

**Fix:** remove `RunicApplicationFrontendReactiveUiFlavor`. Rename any other
property or item, for example
`<RunicBridgeFrontendDir>` to `<RaxApplicationFrontendDirectory>` or
`<RunicApplicationId>` to `<ApplicationId>`. A condition on
`RaxBridgeBootstrap` should read `RaxApplicationFrontendBootstrap`; the
bootstrap pass no longer sets the old name.

### RAXBRIDGE018

The `RunicArtifex.Application.Views` build targets report this error. A project
declares Views and generates its composition
(`RaxApplicationFrontendCompositionType`), but a referenced assembly already
declares a type of the same name. Both would define `AddRaxViews()`, so the
call would be ambiguous (`CS0121`). A typical case is a WPF application with a
separate model project: the WPF adapter generates in the application, whose
default composition name is `<RootNamespace>.RaxViewsComposition`, and the
model project uses that name for its own composition. A project without Views
of its own is not affected; its bootstrap build uses the referenced type.

**Fix:** set `RaxApplicationFrontendCompositionType` to another type name in
one of the two projects, and call `AddRaxViews()` of each composition.

### RAXBRIDGE019

A warning from the `RunicArtifex.Application.Views` build targets. The build cannot
tell which host's Views client to copy to `www/rax-views.js`, the
host-neutral script a page loads, and copies none, so a page that loads it gets
no Bridge. It is reported when an application references more than one host
adapter (`RunicArtifex.Application.Views.Desktop` or `RunicArtifex.Application.Views.Wpf`, and
`RunicArtifex.Application.Views.CsWebUi`) without `RaxApplicationHost` and a page it
copies to `www/` loads `rax-views.js`, or when `RaxApplicationHost` names a
host that the application does not reference. Libraries and test projects
report nothing.

Since 0.23 it is also reported when a page that the build copies to `www/`
loads `rax-desktop-views.js` or `rax-cswebui.js`, the host-named copies of
the client that 0.22 deprecated and 0.23 no longer copies (D072.11): the page
then gets a 404 for the script and no Bridge, whichever hosts the application
references. A frontend that ships its own file under that name reports nothing
for it.

**Fix:** set `RaxApplicationHost` to `desktop` or `cswebui` in the project or
on the command line, for example `dotnet run -p:RaxApplicationHost=desktop`,
to the host that the application runs on. For a page that loads a host-named
copy, load `rax-views.js` instead (`<script src="rax-views.js"></script>`
after `webui.js`).

### RAXBRIDGE020

A warning. The generator skipped types of the application assembly because an
assembly they need could not be loaded, and that assembly is not a Windows
Desktop (WPF or Windows Forms) one, whose types are skipped without a warning.
None of the skipped types is a Runic Artifex View, but the assembly may also be missing
when the application runs. The generator loads the assemblies of the shared
frameworks that the build references, such as Microsoft.AspNetCore.App. With
optional generation and no Views, it reports `RAXBRIDGE005` instead and keeps
the generated output. The warning repeats on builds that reuse the cached
generation.

**Fix:** reference the shared framework or package that contains the assembly,
or make the assembly available in the build output.

### RAXBRIDGE021

The `RunicArtifex.Application.Views` build targets report this error. The project sets
`RaxApplicationFrontendNodeModulesDirectory` to a `node_modules` that
something else installed, such as the Nix builder, so the build links the
frontend's `node_modules` to it instead of installing. The directory does not
exist, the frontend already has a `node_modules` that is not a symbolic link,
or the link could not be created. An installed `node_modules` is never
replaced.

**Fix:** install the dependencies in that directory, remove the frontend's own
`node_modules`, or unset the property to install with the frontend's package
manager.

### RAXBRIDGE022

The `RunicArtifex.Application.Views` build targets report this error. The project is
built with `NoBuild=true`, as by `dotnet publish --no-build`, which reuses the
Bridge code that the earlier build generated in `rax-bridge/` in the
project's `IntermediateOutputPath` (`obj/<Configuration>/<TargetFramework>/`, or
`obj/<Configuration>/<TargetFramework>/<RuntimeIdentifier>/` with a runtime
identifier) instead of running the generator. That code, or the composition that
`RaxApplicationFrontendCompositionType` names, is not there.

**Fix:** build the project first with the same `Configuration`,
`TargetFramework`, `RuntimeIdentifier` and `PublishAot`, then publish with `--no-build`, or publish
without `--no-build`.

### RAXBRIDGE023

The `RunicArtifex.Application.Views` build targets report this error. The project's
resolved references, direct or through another package or project, combine
Runic Artifex ReactiveUI adapters of both flavors: `RunicArtifex.Application.Views.ReactiveUI.Reactive`
or `RunicArtifex.Navigation.ReactiveUI.Reactive`, which use ReactiveUI's System.Reactive
flavor, with `RunicArtifex.Application.Views.ReactiveUI` or `RunicArtifex.Navigation.ReactiveUI`,
which use ReactiveUI.Primitives. An application uses one flavor. Until 0.9 the
`RunicArtifex.Application.Views.ReactiveUI.Reactive` targets checked only the project's
own references, and not `RunicArtifex.Navigation.ReactiveUI.Reactive` with
`RunicArtifex.Application.Views.ReactiveUI`.

**Fix:** keep one flavor: with the System.Reactive flavor, reference
`RunicArtifex.Application.Views.ReactiveUI.Reactive` and `RunicArtifex.Navigation.ReactiveUI.Reactive`;
otherwise `RunicArtifex.Application.Views.ReactiveUI` and `RunicArtifex.Navigation.ReactiveUI`.
The message names the pair; a reference that arrives through another project
or package is changed there.

### RAXBRIDGE024

The generator failed internally: it threw an exception that is not one of the
diagnostics above, or it exited with an error without reporting one, which the
`RunicArtifex.Application.Views` build targets then report. The message names the
ViewModel the generator was inspecting, when it knows it, and the exception
type; the stack trace follows on the next lines of the build output. Until 0.9
this was part of `RAXBRIDGE001`.

**Fix:** this is a bug in the generator. Report it with the ViewModel that
triggers it and the build output, including the stack trace. Until it is
fixed, changing the member the stack trace points at may avoid it.

### RAXBRIDGE025

A ViewModel exposes a ReactiveUI command (`IReactiveCommand<TParam, TResult>`)
or interaction (`ReactiveUI.Binding.IInteraction<TInput, TOutput>` or its
System.Reactive counterpart), but the project the Bridge is generated for
references no Runic Artifex ReactiveUI adapter, whose helpers the generated Bridge
calls. The build takes the ReactiveUI flavor from the adapter it references, so
the error also reports an interaction whose interface is of the other flavor
than the adapter. Until 0.9 both were C# compile errors in the generated code.

**Fix:** reference `RunicArtifex.Application.Views.ReactiveUI`, or
`RunicArtifex.Application.Views.ReactiveUI.Reactive` for ReactiveUI's System.Reactive
flavor, in the project that generates the Bridge. For a flavor mismatch, use
the interaction interface of the adapter's flavor
(`ReactiveUI.Binding.IInteraction` with `RunicArtifex.Application.Views.ReactiveUI`,
`ReactiveUI.Binding.Reactive.IInteraction` with
`RunicArtifex.Application.Views.ReactiveUI.Reactive`).

### RAXBRIDGE026

The `RunicArtifex.Application.Views` build targets report this error before the
frontend install runs. The frontend's `package.json` declares dependencies, the
build would install them with the default command, and the selected package
manager has no lock file: `package-lock.json` or `npm-shrinkwrap.json` for npm,
`pnpm-lock.yaml` for pnpm, `bun.lock` or `bun.lockb` for Bun. Without a lock
file every build, including CI, would resolve the declared version ranges afresh,
so a newly published version of a dependency, malicious or not, would run in the
frontend build. `--ignore-scripts` stops only install scripts, not a build plugin.
Until 0.10 the build fell back to an unlocked `npm install`.

Since 0.24 a frontend that is a member of a JavaScript workspace installs at the
workspace root, so the lock file is the root's: the message then names the
workspace (`…/App/Frontend is a member of the bun workspace at /repo, which has
no bun.lock`). See
[JavaScript workspaces](../packages/dotnet/RunicArtifex.Application.Views/README.md#javascript-workspaces).

**Fix:** run the package manager's install once (`npm install`, `pnpm install`
or `bun install`) and commit the lock file it writes: in the frontend's folder,
or, for a workspace member, in the workspace root. To install without a lock
file anyway, set `RaxApplicationFrontendAllowUnlockedInstall` to `true`, which
runs `npm install`, `pnpm install` or `bun install` with `--ignore-scripts`. A
project that sets `RaxApplicationFrontendInstallCommand`,
`RaxApplicationFrontendNodeModulesDirectory` or
`RaxApplicationFrontendInstallEnabled=false` is not checked.

### RAXBRIDGE027

A `[RaxCommandKey]` declaration (since 0.11) is misplaced, or its resolver
cannot be called the way the generated Bridge calls it:

- it is on a member that is not a Bridge command or its `[RelayCommand]` method,
  or on both the property and the method;
- the command takes no parameter (a ReactiveUI command whose input is `RxVoid`
  or `Unit`, a non-generic CommunityToolkit command);
- it is combined with `[RaxCommandInput]`;
- the named method does not exist on the ViewModel or its base classes, is
  overloaded, or is `private` or `protected`;
- the method does not take exactly the key (plus, when asynchronous, an optional
  `CancellationToken`), or does not return the command's parameter type, directly
  or as `Task<T>` or `ValueTask<T>`.

**Fix:** name one method of the ViewModel, `public` or `internal`, instance or
static, such as `Item? FindItem(ulong id)` or
`ValueTask<Item?> FindItemAsync(ulong id, CancellationToken cancellationToken)`,
and put the attribute on the command property or on its `[RelayCommand]` method
only. A plain `ICommand` takes `[RaxCommandKey]` instead of
`[RaxCommandInput]`. A key type that is not a Bridge value is
`RAXBRIDGE003` at `{Model}.{Command}.key`. See
[Commands whose parameter has no wire form](../packages/dotnet/RunicArtifex.Application.Views/README.md#commands-whose-parameter-has-no-wire-form).

### RAXBRIDGE028

A warning from the Bridge generator (since 0.11). A `[RaxOperationRetirement]`
declaration has no effect:

- it is on a ViewModel member that is not a Bridge command that starts an
  operation: a state property, a ReactiveUI interaction, or a synchronous
  command (a non-async CommunityToolkit command, a plain `ICommand`), which
  never runs as an operation;
- it is on a ViewModel class that has no asynchronous Bridge command;
- its value is not a `RaxOperationRetirement` member; the declaration is
  ignored.

The generated Bridge is the same as without the declaration.

**Fix:** put it on an asynchronous command property (for a CommunityToolkit
`[RelayCommand]` method, `[property: RaxOperationRetirement(...)]`), or on
the class whose operations it should cover, or remove it. See
[Operations and navigation entries](../packages/dotnet/RunicArtifex.Application.Views/README.md#operations-and-navigation-entries).

### RAXBRIDGE029

A warning from the `RunicArtifex.Application.Views` build targets.
`RaxApplicationFrontendPackageManager` has a value other than `npm`, `pnpm`
or `bun`, compared without case, such as `yarn`. The build then treats it as
npm: the default install and build commands are npm's (`npm ci` and
`npm run build`), and [`RAXBRIDGE026`](#raxbridge026) looks for
`package-lock.json`. It is reported for a frontend with a `package.json` that
the build installs or builds with a default command; a project that sets both
`RaxApplicationFrontendInstallCommand` and
`RaxApplicationFrontendBuildCommand`, or turns the frontend build off, is not
checked. An empty value selects the default and is not reported. Since 0.11;
earlier releases did not report the value.

**Fix:** set `RaxApplicationFrontendPackageManager` to `npm`, `pnpm` or
`bun`, or remove it to follow `packageManager` in `package.json`, then the lock
file. For another package manager, set `RaxApplicationFrontendInstallCommand`
and `RaxApplicationFrontendBuildCommand` to its commands.

### RAXBRIDGE030

A warning from the `RunicArtifex.Application.Views` build targets.
`RaxApplicationFrontendDelivery` cannot take effect, so the build copies the
frontend to the web root (`www/`), as `Files` does. It is reported when:

- the value is neither `Files` nor `Embedded`, compared without case;
- the value is `Embedded`, but the application runs on no single Desktop
  or CS-WebUI host (a project that references several hosts sets
  `RaxApplicationHost` to `desktop` or `cswebui`); before 0.15 the CS-WebUI
  host was reported too;
- the value is `Embedded`, but the project sets `RaxAssetsDist` or
  `RaxAssetsEmbeddedArchive` itself.

A build that does not copy the frontend (`RaxApplicationFrontendCopyEnabled=false`,
as `dotnet rax dev` sets it for a development server) uses `Files` without a
warning. Since 0.11.

**Fix:** set `RaxApplicationFrontendDelivery` to `Files` or `Embedded`. Use
`Embedded` with `RunicArtifex.Application.Views.Desktop` or
`RunicArtifex.Application.Views.CsWebUi`, and remove `RaxAssetsDist` and
`RaxAssetsEmbeddedArchive` from the project: `Embedded` sets them itself.
To serve another archive, set `RaxDesktopHostOptions.Assets` or
`RaxCsWebUiHostOptions.Assets`.

### RAXBRIDGE031

A warning from the generator. A ViewModel, or a type in its state graph,
implements an interface named `IValidatableViewModel` that is not the one of
`RunicArtifex.ReactiveUI.Validation` (`ReactiveUI.Validation.Abstractions`) or
of its System.Reactive flavor (`ReactiveUI.Validation.Reactive.Abstractions`).
The Bridge reads and observes only those flavors' `ValidationContext`, so the
type's validation reaches the page only through `INotifyDataErrorInfo`, and not
at all if it does not implement it. The warning names the ViewModel, the type
and the interface. Since 0.14.

**Fix:** use `RunicArtifex.ReactiveUI.Validation` or
`RunicArtifex.ReactiveUI.Validation.Reactive`, or implement
`INotifyDataErrorInfo` on the type. See
[Structured validation](../packages/dotnet/RunicArtifex.Application.Views/README.md#structured-validation).

### RAXBRIDGE032

A warning from the Bridge generator (since 0.14). A state property is an
observable collection of DTO rows, such as `ObservableCollection<Row>` or
`ReadOnlyObservableCollection<Row>`, but not a `[RaxCollection]`. Such a
member is published by comparison: each change of the collection, or of a row
the Bridge observes, encodes the whole list, compares it with what the page has
and sends it whole when it differs. At thousands of rows every edit costs
milliseconds and megabytes. A `[RaxCollection]` sends only the rows that
were added, removed, moved or replaced. A plain list or array, which the
ViewModel replaces, is not reported.

**Fix:** declare the key of the rows, for example
`[RaxCollection(nameof(Row.Id))]`, with a non-nullable `string`, `Guid` or
`Int32` row property that does not change during a row's lifetime (see
[`RAXBRIDGE010`](#raxbridge010)). For a list that stays small, suppress the
warning with `<NoWarn>$(NoWarn);RAXBRIDGE032</NoWarn>`.

### RAXBRIDGE033

A warning from the `RunicArtifex.Application.Views` build targets. The build runs on a
.NET 10 SDK whose runtime is older than 10.0.15, or builds a Bun frontend with a
Bun older than 1.4.4: the oldest versions that this release supports, with the
November 2026 .NET and October 2026 Bun security fixes, and that
`dotnet rax doctor` accepts. The .NET floor is the runtime that the SDK bundles
(`BundledNETCoreAppPackageVersion`), not the SDK version: an SDK's third number
is its feature band and patch, so SDK 10.0.115 (1xx band) and 10.0.404 (4xx band)
both bundle runtime 10.0.15 and pass, as does an SDK of a newer major version,
while a source-built 10.0.114 (runtime 10.0.14) warns. The SDK is checked on
every build; Bun when the build runs the frontend build of a project whose
package manager is Bun. Older ones still build, but a self-contained or
NativeAOT package embeds the runtime of the SDK. Under Nix,
`buildRunicArtifexApplication` uses your nixpkgs' `dotnetCorePackages.sdk_10_0` and
`bun` unless you pass `dotnet-sdk`, and the warning shows while nixpkgs still
packages older ones. Since 0.14; the .NET floor is runtime 10.0.15 in any
feature band since 0.25 (SDK 10.0.404 in 0.24, 10.0.403 before).

**Fix:** install a .NET 10 SDK with runtime 10.0.15 or later: 10.0.115+ or
10.0.404+, or the .NET 11 SDK with the .NET 10 runtime, and Bun 1.4.4 or a newer
1.x release, then rebuild and republish. `dotnet --version` shows the SDK and
`dotnet --list-runtimes` its runtime. Until you can, suppress the warning with
`<NoWarn>$(NoWarn);RAXBRIDGE033</NoWarn>`.

### RAXBRIDGE034

A warning from the Bridge generator (since 0.15). `[RaxPresentationScoped]`
is on a member that is not a Bridge command property or the CommunityToolkit
`[RelayCommand]` method of one, such as a state property, a helper method or a
base-class member the Bridge does not expose. The declaration has no effect: the
generated client sends no presentation epoch for anything it would have scoped.

**Fix:** put the attribute on the command property, or on the `[RelayCommand]`
method whose command the Bridge exposes. See
[Commands scoped to their presentation](../packages/dotnet/RunicArtifex.Application.Views/README.md#commands-scoped-to-their-page).

### RAXBRIDGE035

A `ViewRequest<T>` or `ViewQuestion<TInput, TOutput>` member of a ViewModel
(since 0.16) has no public getter or has a public setter. The generated Bridge
attaches the instance it reads when the ViewModel is presented, so a replaced
instance would never reach the page.

`[RaxInteractionTimeout]` on a view question is
[`RAXBRIDGE074`](#raxbridge074).

**Fix:** expose the member as a get-only property, such as
`public ViewRequest<FocusTarget> Focus { get; } = new();`. See
[View requests](../specs/application/README.md#view-requests).

### RAXBRIDGE036

An error from the Bridge generator (since 0.17). A ViewModel with a View
implements an interface marked `[RaxSharedClient]`, and the generator cannot
write the interface's shared client, because:

- the ViewModel does not publish a property of the interface: it implements it
  explicitly, inherits it from a base class, uses the interface's default
  implementation, marks it `[RaxIgnore]`, or publishes it under another
  member, such as the availability of a command;
- the ViewModel's property has other nullability than the interface's, such as
  `string` where the interface declares `string?`;
- its generated TypeScript differs from the other implementing ViewModels':
  another wire name (`[JsonPropertyName]`), command input (`[RaxCommandInput]`,
  `[RaxCommandKey]`) or declared failure (`[RaxFailure]`). The error names
  the ViewModel that differs from the most common declaration and shows both;
  a property of an interface that another `[RaxSharedClient]` interface
  extends is reported once;
- the property is settable in the interface, but the page cannot set it, or it
  is an interaction or a view request, which a shared client does not include;
- the interface is generic, declares a property name twice through the
  interfaces it extends, has a write-only property, or its `Name` is not a
  letter followed by letters and digits.

Without the attribute the build stays the same: an interface that is not marked
is never checked.

**Fix:** declare the property on the ViewModel class as a public property with
the interface's type and nullability and the same attributes as the other
implementing ViewModels, remove the member from the interface, or give a
generic interface a non-generic one for its shared client. See
[Shared clients](../packages/dotnet/RunicArtifex.Application.Views/README.md#shared-clients).

### RAXBRIDGE037

An error from the `RunicArtifex.Application.Views` build targets (since 0.17). The
project sets `RaxApplicationFrontendTranslations=true`, which keeps
`RaxApplicationFrontendTranslationsDirectory` (by default
`.rax/translations` in the frontend directory) equal to the ESM that
`RunicArtifex.Translations.Build` writes for the project's catalog, and one of these
holds:

- The build wrote no ESM: `RunicArtifex.Translations.Build` is not referenced, the
  project declares no `RaxTranslationProject`, or `RaxTranslationsEmitEsm`
  is not `true`. The page would import a missing catalog, or the one of an
  earlier build.
- The directory holds files but no Translations ESM (no
  `web-module-manifest-v*.json`). The build deletes the files there that the
  catalog does not have, so it stops instead.

A catalog with errors is not `RAXBRIDGE037`: the build reports the catalog's
errors and leaves the directory as it is.

**Fix:** reference `RunicArtifex.Translations.Build`, declare the catalog's
`rax.json` as a `RaxTranslationProject` and set
`<RaxTranslationsEmitEsm>true</RaxTranslationsEmitEsm>`; or point
`RaxApplicationFrontendTranslationsDirectory` at a directory of its own. A page
that gets the catalog from the Translations Vite plugin does not need
`RaxApplicationFrontendTranslations`. See
[Translated text](../packages/dotnet/RunicArtifex.Application.Views/README.md#translated-text).

### RAXBRIDGE038

An error of the `RunicArtifex.Application.Views` runtime (since 0.19), thrown as
`RaxBridgeContractException`, whose `AssemblyName` names the library. An
assembly's generated Bridges were built against another Runic Artifex release than the
running `RunicArtifex.Application.Views`, and the generated-code support API they call
has changed in between:

- The generated `AddRaxBridges()` (and `AddRaxViews()`, which calls it)
  checks the generated-code contract version that its generator wrote before it
  registers a Bridge. The version changes only when the support API breaks
  binary compatibility, in a major release (and in 0.19), so Bridges that an
  earlier minor release of the same major generated keep running.
- Bridges from before 0.19 make no such check. When the first Window or View
  attaches one, the host reports the `TypeLoadException` or
  `MissingMethodException` it throws as this error, with that exception as the
  inner exception.

It is common after an upgrade that rebuilt the application but not a library
it references: a separate `RaxApplicationFrontendModelAssembly`, or a
ViewModel library from another solution or a NuGet package.

**Fix:** rebuild the assembly the message names against the Runic Artifex release the
message names, which regenerates its Bridges, and use the same version of every
Runic Artifex package. A library built against a newer Runic Artifex needs the application's
Runic Artifex packages updated to that release instead. See
[From 0.18 to 0.19](migration-1.0.md#from-018-to-019).

### RAXBRIDGE039

A warning from the Bridge generator (since 0.19). A `[RaxOperationClose]`
declaration has no effect:

- it is on a ViewModel member that is not a Bridge command that starts an
  operation: a state property, a ReactiveUI interaction, or a synchronous
  command (a non-async CommunityToolkit command, a plain `ICommand`), which
  never runs as an operation;
- it is on a ViewModel class that has no asynchronous Bridge command;
- its value is not a `RaxOperationClose` member; the declaration is ignored.

The generated Bridge is the same as without the declaration.

**Fix:** put it on an asynchronous command property (for a CommunityToolkit
`[RelayCommand]` method, `[property: RaxOperationClose(...)]`), or on the
class whose operations it should cover, or remove it. See
[Operations that outlive a window](../packages/dotnet/RunicArtifex.Application.Views/README.md#operations-that-outlive-a-window).

### RAXBRIDGE050

An error from the Bridge generator (since 0.16). A `[RaxRowEditor]` method
must edit exactly one `[RaxCollection]` property of its ViewModel and have the
shape `void UpdateLine(TKey key, TRow row)`, optionally with a third parameter
`RaxRowEdit edit`: a public or internal instance method whose first parameter
is the collection's key type and whose second is its row type. A query
collection's rows cannot be edited yet. Without a collection name the attribute finds the collection by
the row type, so two collections of one row type need the name.

**Fix:** name the collection, as in `[RaxRowEditor(nameof(Lines))]`, put the
attribute on a collection that has `[RaxCollection]`, or change the method's
parameters and return type. See
[Editable rows and nested fields](../packages/dotnet/RunicArtifex.Application.Views/README.md#editable-rows-and-nested-fields).

### RAXBRIDGE051

An error from the Bridge generator (since 0.16). Two `[RaxRowEditor]` methods
edit the same collection, so the Bridge cannot tell which one applies a cell's
change.

**Fix:** keep one row editor per collection. See
[Editable rows and nested fields](../packages/dotnet/RunicArtifex.Application.Views/README.md#editable-rows-and-nested-fields).

### RAXBRIDGE052

An error from the Bridge generator (since 0.16). A cell write copies the row with
the one cell changed and passes the copy to the row editor. The copy must keep
everything the row holds, also what the page does not see, such as a
`[RaxIgnore]` database id, and a derived row's own members. The generator
copies a record or a struct with `with`, and a sealed class with its copy
constructor, its `Clone()` method, or, when every settable member is on the
wire, through its codec. A class that is not sealed, or a sealed class with
settable members the page does not see and no copy constructor or `Clone()`,
cannot be copied exactly.

**Fix:** make the row type a record, or seal it and add a copy constructor
(`public InvoiceLine(InvoiceLine other)`) or a `Clone()` method. See
[Editable rows and nested fields](../packages/dotnet/RunicArtifex.Application.Views/README.md#editable-rows-and-nested-fields).

### RAXBRIDGE053

A warning from the Bridge generator (since 0.16). An object member inside an
editable row, such as a line's `Product`, cannot be copied exactly for the
reasons of [`RAXBRIDGE052`](#raxbridge052), so its members get no fields of
their own. The member itself is still a field: a write replaces its whole value.

**Fix:** make its type a record, or seal it and add a copy constructor or a
`Clone()` method, or mark the member `[RaxNoField]`.

### RAXBRIDGE060

An error from the Bridge generator (since 0.16). A `RaxQueryCollection<TRow, TKey>`
ViewModel property cannot be bridged: it has a public setter, it also carries
`[RaxCollection]` or `[RaxAppendOnlyText]`, its key is not a `string`,
`Guid` or `Int32`, or its rows are not DTOs. RAXBRIDGE061 to RAXBRIDGE064
are reserved for query collections.

**Fix:** expose the collection as a get-only property of DTO rows with a
supported key, and remove the other collection attributes; the page changes
the query with `setQuery`. See
[Query collections](../packages/dotnet/RunicArtifex.Application.Views/README.md#query-collections).

### RAXBRIDGE065

An error from the Bridge generator (since 0.16). A `RaxBlob` is a value that
.NET serves to the page (feature `blobs/1`): it crosses as a URL, never as
bytes, so the page cannot send one back. This code reports a `RaxBlob` where
the page would supply it: a command input, an interaction result, or a member
of a DTO that is one. A state property that holds a `RaxBlob` is read-only
for the page whatever its setter, so it needs no change.

**Fix:** take a `RaxUpload` instead. The page uploads the file with
`client.upload(file)` and passes the resulting `BlobRef` to the command. See
[Blobs and uploads](../packages/dotnet/RunicArtifex.Application.Views/README.md#blobs-and-uploads).

### RAXBRIDGE070

An error from the Bridge generator (since 0.16). `[RaxRegionCollection]` is
on a property that is not a `NavigationSelection`, the property has a public
setter, the attribute's content type is `object`, or no ViewModel with a
registered View is assignable to the content type, so the region collection
could present nothing.

**Fix:** put the attribute on a get-only `NavigationSelection` property, which
its `Add`, `SelectAsync` and `RemoveAsync` change rather than the web view.
Name an interface or base class that the regions' ViewModels share as the
content type, and register a View for at least one ViewModel that implements
it. See
[Region collections](../packages/dotnet/RunicArtifex.Application.Views/README.md#region-collections).

### RAXBRIDGE071

An error from the Bridge generator (since 0.16). The generated client method
`select{Property}` or `close{Property}` of a region collection has the name of
another member of the generated client: a command's method or its `can…`,
`start…` or `recover…` method, a `set…` or `write…` method of a property, or
`snapshot`, `subscribe`, `dispose`, `interactions` or `fieldBaseline`. Without
`PageCanClose`, the collection has no `close…` method, so only its `select…`
method can collide.

**Fix:** rename the region collection property or the other member, such as a
`SelectDocuments` command beside a `Documents` region collection. See
[Region collections](../packages/dotnet/RunicArtifex.Application.Views/README.md#region-collections).

### RAXBRIDGE072

A warning from the Bridge generator (since 0.22). `[RaxDevelopmentOnly]` is on
a `ViewQuestion<TInput, TOutput>`, `ViewRequest<T>` or ReactiveUI interaction
member. Only a ViewModel, a state property or a command can be
development-only: an optimized trimmed or NativeAOT publish leaves those out. The
declaration has no effect, and the member stays in every publish.

**Fix:** mark the whole ViewModel when the interaction belongs to a development
tool, or remove the attribute. See
[Development-only views and members](packaging.md#development-only-views-and-members).

### RAXBRIDGE073

An error from the Bridge generator (since 0.23). A ReactiveUI interaction's
`[RaxInteractionTimeout]` is not a timeout: neither `Timeout.Infinite` nor 1
to 86 400 000 milliseconds (24 hours). The analyzer does not report it.

**Fix:** give `[RaxInteractionTimeout]` a timeout in that range, or
`Timeout.Infinite` for none. See
[Interaction lifetime](../packages/dotnet/RunicArtifex.Application.Views.ReactiveUI/README.md#interaction-lifetime).

### RAXBRIDGE074

An error from the Bridge generator (since 0.23). A
`ViewQuestion<TInput, TOutput>` member has `[RaxInteractionTimeout]`, which
applies to ReactiveUI interactions only. The analyzer does not report it.

**Fix:** remove the attribute, and give the view question its lifetime in its
constructor: `new ViewQuestion<Request, bool>(timeout: Timeout.InfiniteTimeSpan)`.
See [Interaction lifetime](../packages/dotnet/RunicArtifex.Application.Views.ReactiveUI/README.md#interaction-lifetime).

### RAXBRIDGE075

A warning from the `RunicArtifex.Application.Views` build targets (since 0.23).
`RaxDevelopmentOnlyViews` or `RaxBridgeBlobs` has a value other than `auto`
(the default, also when the property is empty) or `true`, compared without case,
such as `false` or a typo. The build goes on as `auto`: an optimized trimmed or
NativeAOT publish (`Optimize` `true`, as in Release) leaves development-only
views and members out, and a trimmed or NativeAOT publish leaves Bridge blobs and
uploads that no Bridge uses out; builds and untrimmed publishes keep both, and
unoptimized publishes, such as Debug ones, keep development-only views. There is
no `false`: neither can be left out of a build or an untrimmed publish.

**Fix:** remove the property for `auto`, or set `true` to keep them in every
publish. See [MSBuild properties](msbuild.md#runicartifexapplicationviews).

### RAXBRIDGE076

A warning from the Bridge generator (since 0.24; since the TypeScript emitter
writes the clients, from the build's emitter step). A generated client replaces a
file that has more: the new `<view>.contract.d.ts` has no declaration map, or
fewer members in it, or a generated module has fewer documentation lines, and an
assembly that declares the client's ViewModel or one of its base classes has no
PDB, for example a library with `<DebugType>none</DebugType>` in Release. The
generator finds member locations, and the `<summary>` of a partial property such
as `[Reactive] public partial string Name { get; set; }`, through the assembly's
PDB. Without one, the client is written without them, so clients committed to
source control change between a Debug and a Release build of the same source.
The warning names the file and the assemblies without a PDB. A first
generation, with no file to compare, does not warn.

**Fix:** give every assembly whose ViewModels the application presents a
portable or embedded PDB in every configuration, such as
`<DebugType>portable</DebugType>` in its project or a `Directory.Build.props`,
and build again; the clients then have their maps and comments again. A
project that does not commit its generated clients can suppress the warning with
`NoWarn`. See
[Commit generated clients](../packages/dotnet/RunicArtifex.Application.Views/README.md#commit-generated-clients).

### RAXBRIDGE077

An error from the Bridge generator (since 0.24). A ViewModel property has both
`[RaxInclude]` and `[RaxIgnore]`, on the property itself or on a base
property it overrides, so the generator cannot tell whether to publish it. It is
an error in either publication mode. The analyzer does not report it.

**Fix:** remove `[RaxIgnore]` to publish the member, or `[RaxInclude]` to
keep it on .NET. See
[Which members are published](../packages/dotnet/RunicArtifex.Application.Views/README.md#which-members-are-published).

### RAXBRIDGE078

A warning from the Bridge generator (since 0.24). `[RaxInclude]` is on a
member of a ViewModel class that the Bridge never publishes, in either
publication mode: a field, a static or non-public property, an indexer, the
ReactiveUI.Validation `ValidationContext`, which the Bridge publishes as the
validation state, or a property that a base class declares and the ViewModel
does not override, unless that base class is a generated ViewModel itself. The
declaration has no effect. The warning repeats on builds that reuse the cached
generation; a member of a base class shared by several ViewModels is reported
once. A field has no location in the PDB, so its warning points at the class.

**Fix:** move the attribute to a public instance property that the ViewModel
class declares. For a CommunityToolkit `[ObservableProperty]` field or a
`[RelayCommand]` method, write `[property: RaxInclude]`, which the toolkit
puts on the generated property. Override an inherited property in the
ViewModel, or remove the attribute. See
[Which members are published](../packages/dotnet/RunicArtifex.Application.Views/README.md#which-members-are-published).

### RAXBRIDGE079

An error from the Bridge generator (since 0.24). A
`RaxApplicationFrontendClientModule` item names an assembly that the
application cannot use as a client library: the assembly is not beside the
application's inspected assembly, so the application does not reference it (the
item's `Include` is the assembly's simple name, such as `SharedUi`, not a project
path), it is the application itself, or it was not built with
`RaxApplicationFrontendClientLibrary=true` and so does not carry the metadata
`RunicArtifex.Application.Views.ClientLibrary`. Such an assembly generates no module for
the application to import.

**Fix:** add a `ProjectReference` or `PackageReference` to the library, correct
the item's `Include`, or set `RaxApplicationFrontendClientLibrary` to `true` in
the library's project and build it again. See
[MSBuild properties](msbuild.md#runicartifexapplicationviews).

### RAXBRIDGE080

An error from the Bridge generator (since 0.24). A ViewModel whose Views a client
library declares, and that a `RaxApplicationFrontendClientModule` item maps,
also has Views in the application, or in a second mapped library. The assembly
that declares a ViewModel's Views owns its generated TypeScript, so all of its
Views must be in one assembly. This is typical after mapping a library: the
application still declares the Views that the library now declares, such as
`public sealed partial class AboutDialogView : RaxView<AboutDialogViewModel>;`.

**Fix:** delete the application's View declarations of the library's
ViewModels, or remove the item and keep generating the application's own
clients. See [MSBuild properties](msbuild.md#runicartifexapplicationviews).

### RAXBRIDGE081

An error from the Bridge generator (since 0.24). The client of a ViewModel that a
mapped client library owns comes from the library's generated module, which types
only the pages the library generates. The error names the case:

- a content slot, content collection or region collection of a library
  ViewModel admits a ViewModel whose client the application or another library
  owns, such as an application ViewModel that implements an interface the slot
  names;
- the ViewModels that implement a `[RaxSharedClient]` interface have clients of
  different owners, such as an application ViewModel that implements a library's
  shared client interface. A shared client's module is generated once.

**Fix:** declare the Views of the presented ViewModel, or of every implementer, in
the library, or present the ViewModel from one of the application's own
ViewModels instead. See [MSBuild properties](msbuild.md#runicartifexapplicationviews).

### RAXBRIDGE082

An error from the `RunicArtifex.Application.Views` build targets, and from the generator
when it is run without them (since 0.24). A `RaxApplicationFrontendClientModule`
item has no `Specifier` or a blank one, a relative one such as
`../shared-ui/src/generated/rax-clients.js`, which each generated module would
resolve from its own folder, or the same `Include` as another item.

**Fix:** set `Specifier` to the module specifier through which the frontend
imports the library's `rax-clients.ts`: a package export such as
`@acme/shared-ui/generated`, or an alias of the frontend's tsconfig `paths` and
bundler. Keep one item per assembly. See
[MSBuild properties](msbuild.md#runicartifexapplicationviews).
`dotnet rax doctor` resolves each `Specifier` from the frontend, as Vite
does, as its [`client-modules`](../tools/RunicArtifex.Tool/README.md#client-modules)
check.

### RAXBRIDGE083

A warning from the Bridge generator (since 0.24). A client library that a
`RaxApplicationFrontendClientModule` item maps declares no Runic Artifex Window or
View, so the application imports nothing from it and generates as without the
item. The warning repeats on builds that reuse the cached generation.

**Fix:** declare the Views of the library's ViewModels in the library, or remove
the item. See [MSBuild properties](msbuild.md#runicartifexapplicationviews).

### RAXBRIDGE084

An error from the `RunicArtifex.Application.Views` build targets (since 0.24). Since
0.24 the Views TypeScript emitter, `@runic-artifex/views/codegen`, writes the
generated clients from the contract IR that the generator writes in `obj`, and
Node.js or Bun runs it. The build reports this code when it cannot run the
emitter:

- neither `node` nor `bun` is on `PATH`, or the command that
  `RaxApplicationFrontendCodegenRuntime` names does not run;
- the frontend (a `package.json` in `RaxApplicationFrontendDirectory`) declares
  `@runic-artifex/views` in one of its dependency fields, but it is not installed,
  in its `node_modules` or one above it, after the install step (the install is
  disabled or failed), while the build builds the frontend;
- the frontend's `@runic-artifex/views` is older than 0.24 and has no emitter, or
  cannot read the IR of this `RunicArtifex.Application.Views`.

The emitter comes from the frontend's `@runic-artifex/views` when it is
installed, so the clients match the runtime they import. Otherwise the build uses
the copy bundled with `RunicArtifex.Application.Views`, which matches the generator's
version: for a project without a frontend, such as a library or a test project, a
frontend whose `package.json` does not declare `@runic-artifex/views`, and a build
that does not build the frontend (`RaxApplicationFrontendBuildEnabled=false`,
as the `rax-app` template's test project sets).

**Fix:** install Node.js or Bun, or set `RaxApplicationFrontendCodegenRuntime`
to a `node` or `bun` executable; add `@runic-artifex/views` of the same version
as `RunicArtifex.Application.Views` to the frontend's dependencies and install them,
or let the build install them (`RaxApplicationFrontendInstallEnabled`). Set
`RaxApplicationFrontendGenerationEnabled=false` in a project that another
project generates the Bridges for. See
[MSBuild properties](msbuild.md#runicartifexapplicationviews).

### RAXBRIDGE085

An error from the build targets of `RunicArtifex.Application.Views` and `RunicArtifex.Desktop`
(since 0.24): the project's package graph holds a package whose ID was renamed,
referenced by the project (`PackageReference`) or brought in by another package.
Packages of the old and the new IDs do not work together in one application:
the build would load their targets twice, and the Bridge would not recognise a
type that the old package declares under its old name. The message names the
new ID.

It is one of the old-name guards (D079.11), with `RAXBRIDGE017` for build
properties and items and `RAXBRIDGE086` for environment variables. They are
reported through 1.0.x and removed in 2.0. The list of old IDs is
`RunicArtifex.Sdk.RenamedNames.targets`, generated from
`packages/dotnet/RunicArtifex.Application.Views/rename/old-names.json`. 0.24 listed no
package; 0.25 lists the 41 package IDs that 0.24 published under the former names.

**Fix:** run `rax migrate` (`dnx RunicArtifex.Tool migrate` without a tool
manifest), which moves the project's references to the new IDs, or replace the
old `PackageReference` by hand. A package that another package brings in moves
with that package: update it to a release of the new names.

### RAXBRIDGE086

An environment variable of a former name is set, and its new name is not. 0.25
renamed the `RUNIC_*` variables to `RAX_*` (D079.25) and reads only the new names, <!-- rax-rename: keep -->
so the old one no longer applies; the message names the new one. It is one of the
old-name guards (D079.11), like `RAXBRIDGE085`, and reported for one minor (D079.25):

- **The build** (since 0.24): an error from the build targets of
  `RunicArtifex.Application.Views` and `RunicArtifex.Desktop`.
- **`rax`** (since 0.25): every command but `migrate` fails with exit code 2
  before it starts, and names `rax migrate`; `--help` and `--version` still run.
- **The hosts** (since 0.25): `RaxDesktopHost` and `RaxCsWebUiHost` log it once
  at startup, as event 1240 `RenamedEnvironmentVariableSet` at `Error` level and
  on standard error, and the application starts anyway.

The list is the 24 variables that 0.24's packages and tools read
(`rename/old-names.json` of `RunicArtifex.Application.Views`; its README names
those left out and why). A variable set beside its new name is not reported, since a
launcher that serves releases of both names sets both.

**Fix:** set the variable by its new name and remove the old one from the
environment, for example from a `launchSettings.json`, a CI workflow, an `.env`
file or a shell profile. `rax migrate --include-scripts` renames it in the
project's scripts, launch settings and CI workflows.

### RAXBRIDGE087

An error from the `RunicArtifex.Application.Views` build targets (since 0.24), before
the frontend install. The frontend has no lock file of its own and sits below a
folder that declares a JavaScript workspace (a `package.json` with
`workspaces`, or `pnpm-workspace.yaml`), but the workspace's patterns do not
include the frontend's folder. The build would install at the workspace root,
which does not install the frontend's dependencies.

**Fix:** add the frontend's folder to the root's `workspaces` (or to
`packages` in `pnpm-workspace.yaml`) and run the install at the root once, so
that its lock file covers the frontend. To install the frontend on its own
instead, set `RaxApplicationFrontendWorkspaceRoot` to `none` and commit a
lock file in the frontend's folder. See
[JavaScript workspaces](../packages/dotnet/RunicArtifex.Application.Views/README.md#javascript-workspaces).
`dotnet rax doctor` reports the same problem without a build, as its
[`frontend-workspace`](../tools/RunicArtifex.Tool/README.md#frontend-workspace) check.

### RAXBRIDGE088

An error from the `RunicArtifex.Application.Views` build targets (since 0.24). A
frontend package's `package.json` names a file in `exports`, `main`, `module` or
`types` that does not exist, so a frontend that imports the package would fail
to resolve it. It is reported in two places:

- **After a client library's package build** (or with the package current),
  naming the library project: its build script did not write the file.
- **Before an application's (or library's) own frontend build**, for each
  package that its frontend depends on: a library's package whose build is off
  (`RaxApplicationFrontendBuildEnabled=false`) or did not write the file, or a
  workspace package that no .NET project owns, which the build builds itself
  when it has a `build` script.

**Fix:** make the package's build script write the file, correct `exports` in
its `package.json`, or turn the owner's package build on. See
[Library packages](../packages/dotnet/RunicArtifex.Application.Views/README.md#library-packages).
`dotnet rax doctor` checks the packages' exports without a build, as its
[`frontend-dependencies`](../tools/RunicArtifex.Tool/README.md#frontend-dependencies) check.

### RAXBRIDGE089

A warning from the `RunicArtifex.Application.Views` build targets (since 0.24): the
frontend is a member of a JavaScript workspace and its `package.json` declares a
`packageManager` other than the workspace's, which comes from the root's
`packageManager` or lock file. The build installs and builds with the
workspace's manager: the member's would not read the root's lock file, as npm
fails on Bun's `workspace:*` protocol.

**Fix:** remove `packageManager` from the member's `package.json`, or make it
the workspace's. To choose the manager yourself, set
`RaxApplicationFrontendPackageManager`. `dotnet rax doctor` checks every
member and the packages that the page depends on, and the root's lock files,
as its [`package-manager-agreement`](../tools/RunicArtifex.Tool/README.md#package-manager-agreement) check.

### RAXBRIDGE090

An error from the `RunicArtifex.Application.Views` build targets (since 0.24): the
package manager that the frontend uses does not run, usually because it is not
installed or not on `PATH`. The build checks it before the frontend install
(`<manager> --version`), and when the frontend build exits with the shell's
"command not found" code (127, or 9009 on Windows). The message names the
manager and where it was declared: `RaxApplicationFrontendPackageManager`,
the `packageManager` of a `package.json`, a lock file, or npm as the default.
It is also reported when the JavaScript runtime that resolves a frontend
workspace, Bun for a Bun workspace and Node.js otherwise, does not run. Before
0.24 the same failure was `RAXBRIDGE016` with exit code 127.

**Fix:** install the package manager (Bun 1.4.4 or later, pnpm, or Node.js,
which includes npm) and make sure the build's environment finds it on `PATH`;
an IDE may start the build with another `PATH` than your shell. To use another
manager, set `RaxApplicationFrontendPackageManager`.

### RAXBRIDGE091

A warning from the `RunicArtifex.Application.Views` build targets (since 0.24):
`RaxApplicationFrontendInstallMode` is neither `Auto`, `Always` nor `Never`
(compared without case). The build installs as with `Auto`: when the lock file,
a `package.json` or the package manager changed, or `node_modules` is
incomplete.

**Fix:** set `Auto`, `Always` or `Never`, or remove the property. See
[Fast iteration](../packages/dotnet/RunicArtifex.Application.Views/README.md#fast-iteration).

### RAXBRIDGE092

An error from the `RunicArtifex.Application.Views` build targets (since 0.24):
`RaxApplicationFrontendBundleDirectory` asks for a web bundle, but the
project cannot write its entry. Either its frontend build is off in this
build (`RaxApplicationFrontendBuildEnabled=false`, or `dotnet rax dev`
serves its page), so the bundle would carry an old page or none, or
`RaxApplicationFrontendPrebuiltDirectory` is set too, and a build either
writes a bundle or takes its frontend from one. A frontend build that wrote no
files to its output directory is reported with this code by the generator.

**Fix:** write the bundle with a build that builds the frontend, such as
`dotnet build -c Release -p:RaxApplicationFrontendBundleDirectory=<dir>`
while `dotnet rax dev` does not run, and set only one of the two
directories. See [Building the frontend in another job](../packages/dotnet/RunicArtifex.Application.Views/README.md#building-the-frontend-in-another-job).

### RAXBRIDGE093

An error from the `RunicArtifex.Application.Views` build targets (since 0.24): a
build with `RaxApplicationFrontendPrebuiltDirectory` cannot use the web
bundle there for a project that declares Views. The folder has no
`web-bundle.json`, or one of another format; the manifest has no entry for the
project's assembly; or the entry's `www/` is not the one the bundle recorded
(its files' SHA-256 differs, as after a truncated download). It is also
reported for a `RaxApplicationFrontendPrebuiltCheck` other than `error` or
`warning`.

**Fix:** point the property at the whole downloaded bundle, written by a build
of the solution or project that builds the reported assembly, with the same
Runic Artifex release. See [Building the frontend in another job](../packages/dotnet/RunicArtifex.Application.Views/README.md#building-the-frontend-in-another-job).

### RAXBRIDGE094

An error from the `RunicArtifex.Application.Views` build targets (since 0.24): the
prebuilt frontend was built from other ViewModels than this build's. For each
View whose [fingerprint](../specs/application/contract-ir.md#fingerprint)
differs, or that only one side has, the message names the View and both
fingerprints, such as `Acme.App.CounterViewModel is 09A0D538… in this build and
2B0C9276… in the bundle`. Such a page would fail at run time: an operation
finds `unknown`, or members do not match.

**Fix:** write the bundle from the same commit as the publish. To publish
anyway, set `RaxApplicationFrontendPrebuiltCheck=warning`, which reports this
as a warning. See [Building the frontend in another job](../packages/dotnet/RunicArtifex.Application.Views/README.md#building-the-frontend-in-another-job).

### RAXBRIDGE095

An error from the `RunicArtifex.Application.Views` build targets (since 0.24): the
prebuilt frontend was built for another host (`RAX_APPLICATION_HOST`, from
`RaxApplicationHost`) than this build runs it on.

**Fix:** write the bundle with the same `RaxApplicationHost`, or set
`RaxApplicationFrontendPrebuiltCheck=warning` to publish anyway. See [Building the frontend in another job](../packages/dotnet/RunicArtifex.Application.Views/README.md#building-the-frontend-in-another-job).

### RAXBRIDGE096

A warning from the `RunicArtifex.Application.Views` build targets (since 0.24): an
optimized build (Release, `dotnet publish`) takes a prebuilt page that was not
built with `NODE_ENV=production`, so it carries the development builds of
`@runic-artifex/views` and its framework.

**Fix:** write the bundle with `-c Release`. See [Building the frontend in another job](../packages/dotnet/RunicArtifex.Application.Views/README.md#building-the-frontend-in-another-job).

### RAXBRIDGE097

An error from the `RunicArtifex.Application.Views` build targets (since 0.25). The
project declares a `RaxTranslationProject`, and its nearest tool manifest
(`.config/dotnet-tools.json` or `dotnet-tools.json`) lists
`RunicArtifex.Translations.Tool`, which `RunicArtifex.Translations.Build` and the
Translations Vite plugin run with `dotnet tool run`. The build runs
`dotnet tool restore` before it uses the tool, so a fresh clone builds with
`dotnet build` alone, and that restore failed: for example, no package source
has the manifest's version, or the machine is offline and the tool was never
restored. The restore's output is above the error.

**Fix:** run `dotnet tool restore` in the project directory to see the cause,
fix the manifest or the package sources, and build again. Set
`RaxApplicationToolRestoreEnabled=false` when something else restores the
tools, such as a CI step or an offline Nix build.

## dotnet rax

`dotnet rax` reports these codes as the fault of a failed command, except
`RAXCLI8101` and `RAXCLI8102`, which mark individual doctor checks. Human
output prints the link to the entry after the fault line; JSON output carries
the code in `fault.code` and, since 0.11, the link in `fault.helpUri`. Since
0.20, `dev` also prints its fault as one line in MSBuild's canonical form,
`<project> : error RAXDEV1007: <message>`, which IDE problem matchers such as
VS Code's `$msCompile` read like a build error (see
[IDE contract](../tools/RunicArtifex.Tool/README.md#ide-contract)). Input
of the wrong shape (a usage or validation error, the same whatever the project)
exits with code 2; a failure on what the command found, such as a missing
project, an invalid project setting or a failed step, exits with code 1. A
cancelled command reports `RAXCLI4000` and exits with code 130. An
unexpected internal failure reports `RAXCLI5000`, exits with code 3 and prints the
exception to standard error; include it when you report the problem. See
[Output and exit codes](../tools/RunicArtifex.Tool/README.md#output-and-exit-codes).
`dotnet rax support` moved to `rax-translations support` in 0.9; its
`RAXSUP` codes are in the Translations catalog as `RAXTRSUP`.

### RAXBUNDLE1001

The output directory of `dotnet rax bundle` holds files other than a web
bundle, which `bundle` would mix into the manifest or delete. Exit code 2. Since
0.24.

**Fix:** choose a new or empty directory with `--output-directory`, or one that
an earlier `dotnet rax bundle` wrote.

### RAXBUNDLE1002

The build that writes the web bundle failed. The output above names the error.
Since 0.24.

**Fix:** fix the build error; `dotnet build -c Release` reports the same.

### RAXBUNDLE1003

The build succeeded, but the web bundle is missing or does not check, as
`dotnet rax doctor --bundle` checks it. A project whose frontend build is off
writes no entry (`RAXBRIDGE092` stops the build first). Since 0.24.

**Fix:** turn the frontend build on for the bundle's build, and build from an
empty output directory.

### RAXBUNDLE1004

A `--property` or `-p:` value of `bundle` is not `NAME=VALUE`, or sets
`Configuration`, `RaxApplicationFrontendBundleDirectory` or
`RaxApplicationFrontendPrebuiltDirectory`, which `bundle` sets itself or which
would build a bundle from another bundle. Exit code 2. Since 0.24.

**Fix:** use `--configuration` and `--output-directory`.

### RAXTOOL1000

The `dev` or `size` command did not complete successfully. The output above the
fault names the step that failed.

**Fix:** correct the failure that the output reports, then run the command
again. `dotnet rax doctor` checks the prerequisites.

### RAXTOOL1003

MSBuild returned project configuration that is not valid JSON.

**Fix:** run `dotnet build` on the project to see the MSBuild error, and check
that every Runic Artifex package has the same version.

### RAXTOOL1008

The command could not read or write a required local file, such as the
project, the frontend directory or the report.

**Fix:** check that the path exists and that you can read and write it.

### RAXTOOL1009

Doctor checks reached the `--fail-on` threshold. JSON output maps each check
that warned or failed to `fail` or `warn` in `fault.details`. A check that a
prebuilt frontend makes unnecessary, such as `javascript-runtime` with
`doctor --bundle` or `RaxApplicationFrontendPrebuiltDirectory`, is skipped
and never reaches the threshold (0.24).

**Fix:** follow the remediation of each failing check in the report. See
[Doctor JSON output](../tools/RunicArtifex.Tool/README.md#doctor-json-output) for
`--fail-on` and exit codes.

### RAXTOOL1010

`--fail-on` has a value other than `never`, `fail` or `warn`.

**Fix:** pass one of those values.

### RAXTOOL1011

`doctor` target options are invalid: the runtime identifier is malformed, or
`--aot`, `--no-aot`, `--self-contained` or `--no-self-contained` is used
without `--runtime`.

**Fix:** pass a runtime identifier such as `linux-x64`, `win-x64` or
`osx-arm64` with `--runtime`.

### RAXTOOL1012

`dotnet rax support`, the former name of `rax-translations support`, found
no Translations tool to forward to: no `RAX_TRANSLATIONS_TOOL`, local tool
manifest that lists `RunicArtifex.Translations.Tool`, `node_modules/.bin/rax-translations`
or `rax-translations` on `PATH`.

**Fix:** install the tool, for example with `dotnet tool install
RunicArtifex.Translations.Tool`, and run `rax-translations support
preview|collect|remove`. See
[Support envelopes](../tools/RunicArtifex.Tool/README.md#support-envelopes).

### RAXTOOL1013

`dotnet rax translations` found no Translations tool to run: no
`RAX_TRANSLATIONS_TOOL`, local tool manifest that lists
`RunicArtifex.Translations.Tool`, `node_modules/.bin/rax-translations` or
`rax-translations` on `PATH`. Exit code 1. The message names the command
that installs the tested release.

**Fix:** run the printed `dotnet tool install RunicArtifex.Translations.Tool
--version …` command, then the command again. See
[Tool extensions](../tools/RunicArtifex.Tool/README.md#tool-extensions).

### RAXTOOL1014

`dotnet rax translations` found the Translations tool but could not start
it, for example because `RAX_TRANSLATIONS_TOOL` names a file that does not
exist or is not executable. The message names the program and where it was
found. Exit code 1.

**Fix:** correct or unset `RAX_TRANSLATIONS_TOOL`, or reinstall the tool.

### RAXTOOL1015

`dotnet rax migrate` found uncommitted changes in the Git work tree: changed,
staged or untracked files. Exit code 1. Since 0.25.

**Fix:** commit or stash them first, so that `migrate`'s changes can be reviewed
and undone on their own, or pass `--force`. See [Migrate a
project](../tools/RunicArtifex.Tool/README.md#migrate-a-project-to-the-runic-artifex-names).

### RAXTOOL1016

`dotnet rax migrate` ran in a folder outside a Git work tree, or Git is not on
`PATH`, so its changes could not be reviewed or undone with Git. Exit code 1.
Since 0.25.

**Fix:** commit the project to Git first, or pass `--force`.

### RAXTOOL1017

`dotnet rax migrate` could not run Git to list, move or remove a file (`git
ls-files`, `git mv`, `git rm`); the local detail has Git's output. Exit code 1.
Since 0.25. Files rewritten before the failure stay rewritten.

**Fix:** correct what Git reports, for example a locked index, then run
`migrate` again: it continues where it stopped.

### RAXDEV1002

The project cannot be selected: the given project does not exist or is not a
`.csproj`, or the directory has no `.csproj` or several. Exit code 1. From a
solution root, `dev`, `doctor`, `size` and `package` take the solution's one
Window project (since 0.24); they report this code when the directory holds
several solutions, or when the solution has no Window project or several, which
the message lists.

**Fix:** pass the project with `--project`, for example
`dotnet rax dev --project Acme.App/Acme.App.csproj`.

### RAXDEV1003

MSBuild could not evaluate the project. Exit code 1.

**Fix:** run `dotnet build` on the project and fix the error it reports.

### RAXDEV1004

A required program could not be started, for example `dotnet`, Node.js, Bun or
the package manager. Exit code 1.

**Fix:** install the program and make sure it is on `PATH`.
`dotnet rax doctor` lists the runtime and package manager the project needs.
On Windows the tool finds a program through `PATH` and `PATHEXT`, as the shell
and `doctor` do, so `npm.cmd` and `pnpm.cmd` count. A batch file cannot receive
an argument with a line break; the message says so.

### RAXDEV1005

The project is not a Views Window project that `dev` can run, or its
frontend configuration is invalid. Examples: the project does not set
`RaxApplicationFrontendWindowProject=true`, has no `RaxApplicationFrontendDirectory` with a
`package.json`, names an unsupported package manager or development server, or
a Vite input or development document lies outside the web root. Exit code 1.

**Fix:** set the property or fix the configuration that the message names.
`dev` runs CS-WebUI and Desktop Window projects only.

### RAXDEV1006

A restore, frontend install, frontend compiler or build step failed. The output
above the fault contains the step's own errors.

**Fix:** fix those errors. `dotnet rax doctor` checks the lock file and that
every package belongs to one release.

### RAXDEV1007

The Window process or the frontend development server exited unexpectedly,
did not become ready in time, or did not serve a page that the native window
loads. The message names the page and the server's response.

**Fix:** read the process output above the fault. For a development server,
check that the configured dev script starts with the frontend's own command,
such as `npm run dev`.

Since 0.24, `dev` stops waiting at once when Vite answers the application entry
with HTTP 500 twice, such as for an import that Vite cannot resolve, and the
message carries Vite's own error. When the import names a frontend package that the
page depends on, it also says whether that package has been built. A server that
exits before it is ready reports the first error line of its output.
`dotnet rax doctor` resolves the page's imports of library and workspace
packages without starting Vite, as its
[`client-modules`](../tools/RunicArtifex.Tool/README.md#client-modules) check, and
its [`views-dedupe`](../tools/RunicArtifex.Tool/README.md#views-dedupe) check asks
for `resolve.dedupe` of `@runic-artifex/views` when a linked package imports it.

A terminal Ctrl+C reaches the development server too, which can exit before
`dev` handles the signal. Since 0.24, `dev` treats an exit with a stop signal's
code (130 for SIGINT, 143 for SIGTERM, 129, 131, or Windows' Ctrl+C status) as
its own stop when its signal follows within 2 seconds, and ends with 130.
Such an exit without the signal to `dev`, and every other exit, is
`RAXDEV1007`.

For Vite, the application entry must come back as a JavaScript module. Vite
answers a path that is not below its `root` with its `index.html` fallback, so
`dev` stops at once when the entry's content type is not JavaScript (since
0.24). Set `RaxApplicationFrontendViteDevServerEntry` to the module's path
below Vite's root, and `RaxApplicationFrontendViteRoot` when the Vite
configuration sets `root`; `dotnet rax doctor` then checks the same path.

With `rax()` from `@runic-artifex/vite-plugin-rax` in the Vite
configuration, or for Angular with the plugin in `package.json`,
the server is ready only when `/__rax/state` confirms the session that `dev`
started it with (since 0.11). A message that names the session confirmation
means that the plugin is older than `RunicArtifex.Tool`, that an Angular serve
target's `proxyConfig` does not include `raxDevSessionProxy()`, or that
another process answered on the port.

**Fix:** use `@runic-artifex/vite-plugin-rax` from the release of
`RunicArtifex.Tool`; `dotnet rax doctor` reports packages from another release.
For Angular, spread `raxDevSessionProxy()` into the proxy configuration, as
the `rax-app` template's `proxy.conf.mjs` does
([`dotnet rax dev`](../tools/RunicArtifex.Tool/README.md)).

`dotnet rax dev` picks a free loopback port for the development server, and
another process can take it before the server binds it. When the server exits
reporting that its port is in use, the command starts it again on a new port,
up to three times, and fails with this diagnostic only if every port was taken.

### RAXDEV1008

`--no-restore` was given but the frontend packages are not installed, or
`--no-build` was given and no build has installed them yet (since 0.24 the build
installs them, and `--no-build` runs no build). A `node_modules` at the
JavaScript workspace root above the frontend counts. Exit code 1.

**Fix:** install them with the frontend's package manager (at the workspace
root in a workspace), build the project once, or omit the option.

### RAXDEV1009

A Window entry page does not exist: a Vite build input or the configured
development document names a file that is missing. Exit code 1.

**Fix:** create the page or remove it from `build.rolldownOptions.input`. See
[A Window with its own page](../packages/dotnet/RunicArtifex.Application.Views/README.md#a-window-with-its-own-page).

### RAXDEV1010

`dev` could not read the build inputs from the Vite configuration.

**Fix:** check that `vite build` works in the frontend directory.

### RAXDEV1011

A `dev -e` value is not `NAME=VALUE`: it has no `=`, an empty name or a
name with spaces. Exit code 2. Since 0.11.

**Fix:** pass each variable as `-e NAME=VALUE`; the value may be empty.

### RAXDEV1012

`dev -e` names a variable that `dev` sets for the Window itself:
`RAX_APPLICATION_VITE_*`, `RAX_APPLICATION_FRONTEND_*`,
`RAX_APPLICATION_DEV_PROJECT` or `RAX_APPLICATION_DEVELOPMENT_ASSETS`.
Exit code 2. Since 0.11.

**Fix:** remove the variable; `dev` describes the development server and the
frontend output to the Window with them.

### RAXDEV1013

The application that `dev` built needs a .NET runtime that is not installed,
such as the .NET 10 runtime of a `net10.0` application built with the .NET 11
SDK. `dev` reads the build's `runtimeconfig.json` and the output of
`dotnet --list-runtimes` before it starts the application, which would
otherwise exit with code 150 ("You must install or update .NET"). The message
names the missing runtime and the installed versions. Exit code 1. Since 0.18.

**Fix:** install that runtime next to the SDK, for example the .NET 10 runtime
with `dotnet-install --runtime dotnet --channel 10.0` (add `--runtime aspnetcore`
for Desktop on Kestrel) or your package manager, or install a .NET 10 SDK
with runtime 10.0.15 or later (10.0.115+ or 10.0.404+), which includes it. `dotnet rax doctor` reports the
same problem in its `dotnet-runtime` check.

### RAXDEV1014

`dev --no-window` was combined with an option that only describes how `dev`
starts the Window or that stops the frontend from being served:
`--no-frontend-watch`, `--no-dotnet-watch`, `--launch-profile`,
`--no-launch-profile` (since 0.24), `-e` or
application arguments after `--`. With `--no-window` the IDE starts the Window.
Exit code 2. Since 0.20.

**Fix:** drop the option. The IDE starts the Window: put Debug-only arguments
in the project's `StartArguments`, and the launch profile, its arguments and
environment in `Properties/launchSettings.json`, which the IDEs and `dev` read
([Arguments for Debug builds](debugging.md#arguments-for-debug-builds)). See
[Debug the Window in your IDE](../tools/RunicArtifex.Tool/README.md#debug-the-window-in-your-ide).

### RAXDEV1015

`dev --no-window` found no frontend to run: the project has neither a Vite or
Angular development server nor a frontend watcher (the frontend's `dev` script
or `RaxApplicationFrontendDevWatchTarget`). Exit code 1. Since 0.20.

**Fix:** run `dotnet rax dev` without `--no-window`, or give the frontend a
development server or a `dev` script.

### RAXDEV1016

`dev --browser` could open no loopback port for the address that sends a browser
to the Window: neither 9224 nor any free port. Exit code 1. Since 0.21.

**Fix:** check that the machine allows listening on `127.0.0.1`, for example in a
sandbox or container. See
[Debug the page in Chrome](../tools/RunicArtifex.Tool/README.md#debug-the-page-in-chrome---browser).

### RAXDEV1017

`dev --no-window` on Linux could not open Runic Artifex's CDP adapter on port 9222,
which the IDE's attach configuration names (the template's
`Attach to the page (JavaScript)`): another process holds it, often another
`dotnet rax dev` session or a browser with remote debugging. Without
`--no-window`, `dev` moves the adapter to a free port and names it instead.
Exit code 1. Since 0.21.

**Fix:** stop the process that holds 9222, or run `dev` with
`--no-debug-endpoint`. See
[Debug the page's JavaScript on Linux](../tools/RunicArtifex.Tool/README.md#debug-the-pages-javascript-on-linux).

### RAXDEV1018

A frontend package that the page depends on failed (since 0.24): a client
library's package, or a workspace package that no .NET project owns.

- **At the start**, `dev` stops with exit code 1 when the package's build fails in
  its initial build. The message quotes the build's error, such as
  `shared-ui/src/index.ts(3,1): error TS1005`. It also stops when a compiled
  package's exported file is missing after the build. The message names the file
  and the reason: the package's build is off in its project
  (`RaxApplicationFrontendBuildEnabled=false`), its build did not write the file,
  or `--no-build` ran no build.
- **While `dev` runs**, a rebuild that fails, a located error from the package's
  watch script, or a watch script that exits is a line in MSBuild's form:
  `<owner project> : error RAXDEV1018: [shared-ui] …`. `dev` keeps running. After a
  failed rebuild it puts the package's last good output folders back, so the page
  keeps working, and the next change rebuilds the package.

**Fix:** fix the package's error, shown in the output above the line. For a missing
export, make the package's `build` script write every file that its `package.json`
`exports`, or turn its build on. See
[Library packages under dev](../tools/RunicArtifex.Tool/README.md#library-packages-under-dev).

### RAXDEV1019

A warning from `dev` (since 0.24): the project's `RunicArtifex.Application.Views` build
targets are older than the tool, so they do not read
`RaxApplicationFrontendDevSessionProject`. `dev` falls back to the old
behaviour: it installs the frontend packages itself and passes
`RaxApplicationFrontendBuildEnabled=false` to every project it builds, so a
client library's compiled frontend package is not built and the page can fail
to resolve it.

**Fix:** update the project's Runic Artifex packages to the tool's version. See
[Library packages](../packages/dotnet/RunicArtifex.Application.Views/README.md#library-packages).

### RAXDEV1020

A warning from `dev` (since 0.24): the project sets `StartArguments` and the
launch profile that `dev` uses sets `commandLineArgs`. `dotnet run` alone would
drop the profile's arguments; `dev`, Visual Studio and Runic Artifex DevKit pass both,
the project's first, so `dev` passes the profile's after `--` itself and goes
on. The line names both values:
`<project> : warning RAXDEV1020: The project sets StartArguments (/mock) and launch profile 'Acme.App' sets commandLineArgs (/verbose). …`.
`dotnet rax doctor`'s `launch-arguments` check reports the same.

**Fix:** keep each argument in one place: an argument for Debug builds only in a
configuration-conditioned `StartArguments`, a per-run argument in the profile.
See [Arguments for Debug builds](debugging.md#arguments-for-debug-builds).

### RAXPKG1001

`package` found an invalid application identity: `ApplicationId` is not a
reverse-DNS name of ASCII letters and digits with each part starting with a
letter and at most 50 characters, `RaxApplicationUrlSchemes`,
`RaxApplicationFileTypes` or `RaxApplicationWebLinkHosts` has an entry no
platform registers, `RaxPackageName` is not a deb or rpm package name,
`RaxPackageFormerNames` has an entry that is not one or is `RaxPackageName`,
`RaxMacApplicationCategory` is not a `public.app-category.*` identifier, or the
`RaxPackageIcon` file does not exist. The message names the value. Exit code
1. Since 0.11.

**Fix:** correct the property in the project file. See
[Package the application](../tools/RunicArtifex.Tool/README.md#package-the-application).

### RAXPKG1002

An external tool the target needs is not installed or not on `PATH`, for
example `makeappx` (Windows SDK), `codesign` (Xcode command line tools),
`flatpak-builder`, `appimagetool`, `dpkg-deb` or `rpmbuild`. The message names
the tool and what provides it. Exit code 1. Since 0.11.

**Fix:** install the named package and run the command again.

### RAXPKG1003

`dotnet publish` with Native AOT failed for the target's runtime identifier, or
`dotnet msbuild` could not evaluate the project. The publish output is above
the fault. Exit code 1. Since 0.11.

**Fix:** correct the build error; `dotnet rax doctor --runtime <rid> --aot`
checks the Native AOT prerequisites.

### RAXPKG1004

The target runs on another operating system (`windows` on Windows, `macos` on
macOS, the Linux formats on Linux), `--runtime` names a runtime identifier of
another operating system or one that Runic Artifex does not support (`osx-x64`: Intel
Macs are not a Runic Artifex target), or the target got several runtime identifiers.
Since 0.12 `macos` also takes one, `osx-arm64`, and makes no universal bundle.
Exit code 2. Since 0.11.

**Fix:** run the target on its operating system, for example in a CI job of that
OS, with one supported runtime identifier of that OS (`osx-arm64` for `macos`).

### RAXPKG1005

A packaging tool exited with an error. The message names the tool and its exit
code; its output is above the fault. Exit code 1. Since 0.11.

**Fix:** correct what the tool reports, such as a signing certificate that does
not match `RaxApplicationPublisher`, and run the command again.

### RAXPKG1006

A manifest or package failed validation: a manifest in the packaging directory
uses a `{{Field}}` the target does not fill, or `desktop-file-validate`,
`appstreamcli validate` or `codesign --verify` rejected the result. Since 0.12
also: `macos/entitlements.plist` is not a property list, has a key twice, or
lacks a key that `--sandbox` or `--provisioning-profile` needs (an override
without `{{Entitlements}}`), or the provisioning profile is missing, cannot be
decoded or is for another `ApplicationId` or team. Exit code 1. Since 0.11.

**Fix:** correct the manifest override the message names, or remove it to use
the tool's default; add `{{Entitlements}}` to an entitlements override; use a
macOS provisioning profile for the application's `ApplicationId`.

### RAXPKG1007

The Flathub manifest or its offline sources cannot be generated: no git commit
or tag was given, a lock file (`packages.lock.json`, the AOT lock files or
`package-lock.json`) is missing, an entry has no hash, or `RuntimeIdentifiers`
does not list both `linux-x64` and `linux-arm64`. Exit code 1, or 2 when the
command line gives neither or both of `--git-commit` and `--git-tag`.
Since 0.11.

**Fix:** pass `--git-commit` or `--git-tag`, restore with lock files
(`RestorePackagesWithLockFile`) and list both Linux runtime identifiers.

### RAXPKG1008

A `--property` or `-p:` value of `package` is not `NAME=VALUE`, or sets
`Configuration`, `RuntimeIdentifier`, `PublishAot` or
`RaxApplicationFrontendPrebuiltDirectory`, which `package` sets from its own
options (exit code 2); or `--frontend-bundle` names a folder that is not a
usable web bundle: no `web-bundle.json`, another format, or a page that does
not hash to the files the manifest records (exit code 1). Since 0.24.

**Fix:** use `--configuration`, `--runtime` and `--frontend-bundle`; `package`
always publishes with Native AOT. Write the bundle with `dotnet rax bundle`
and download the whole artifact; `dotnet rax doctor --bundle <dir>` checks it.

### RAXPKG2001

Warning: the package is unsigned. `windows` without `--certificate` or
`--thumbprint` writes an unsigned MSIX; `flatpak` without `--gpg-sign`, `deb`,
`rpm` and `appimage` never sign; `macos --pkg` without `--installer-sign` writes
an unsigned installer package (since 0.12). The command succeeds; the JSON payload lists
the warning as `{ "code": "RAXPKG2001", "message": … }` in `warnings`. Since
0.11.

**Fix:** sign the package or the repository that serves it as the message
says, or accept an unsigned package for local testing.

### RAXPKG2002

Warning: the macOS disk image is not notarized, because no `--notary-profile`
was given; without `--sign` the bundle is also only ad-hoc signed. Gatekeeper
blocks it on other Macs. Since 0.11.

**Fix:** pass `--sign` with a Developer ID and `--notary-profile`.

### RAXPKG2003

Warning: `desktop-file-validate` (desktop-file-utils) is not installed, so the
desktop entry of a Linux package was not validated. Since 0.11. Since 0.24 also:
`appstreamcli` (appstream) is not installed, so an AppImage's metainfo was not
validated.

**Fix:** install desktop-file-utils or appstream; with them, a rejected entry or
metainfo is `RAXPKG1006`.

### RAXPKG2004

Warning: the AppImage loads GTK and WebKitGTK from the system it runs on, so
that system must have them installed. Since 0.11.

**Fix:** none in the AppImage; state the requirement for your users or ship a
Flatpak, which brings its runtime.

### RAXPKG2005

Warning: `package flathub` found no git checkout around the project, so the
manifest assumes the repository's root is the project directory. Since 0.11.

**Fix:** run it in the application's git repository, or check the manifest's
paths.

### RAXPKG2006

Warning: `package flathub` without `--build` wrote the manifest only; Flathub
builds and signs the application from it after you submit it. Since 0.11.

**Fix:** submit the manifest from your own account, see
[Flathub](packaging.md#flathub); `--build` builds it locally first.

### RAXSIZE1001

`size` needs a runtime identifier and got none. Exit code 2. Before 0.9 this was
`RAXTKSIZE1001`.

**Fix:** pass `--runtime`, for example `linux-x64`. See
[Measure size](../tools/RunicArtifex.Tool/README.md#measure-size).

### RAXSIZE1002

`size` got `--verify-argument` without `--verify`. Exit code 2. Before 0.9 this
was `RAXTKSIZE1001`.

**Fix:** name the executable that receives the arguments with `--verify`.

### RAXSIZE1003

The `--report` file already exists; `size` never replaces earlier reports. Exit
code 1. Before 0.9 this was `RAXTKSIZE1001`.

**Fix:** choose a new report path, or omit `--report` for a new
`rax-size-<runtime>-<UTC time>.json`.

### RAXSIZE1004

`size` could not evaluate the project's publish settings with `dotnet msbuild`.
The message includes the MSBuild output. This is a command failure, exit code 1.
Before 0.9 this was `RAXTKSIZE1002`.

**Fix:** check that the project restores and builds for the selected runtime.

### RAXSIZE1005

A `size --property` value is not `Name=Value` with an MSBuild property name:
letters, digits, `_` and `-`, starting with a letter or `_`. Exit code 2.
Since 0.11.

**Fix:** pass each property as `--property Name=Value`.

### RAXSIZE1006

`size --property` sets `Configuration`, `RuntimeIdentifier`, `PublishAot` or
`SelfContained`, which `size` sets from its own options. Exit code 2. Since
0.11.

**Fix:** use `--configuration`, `--runtime`, `--aot` or `--no-aot`, and
`--self-contained` or `--no-self-contained`.

### RAXCLI4000

The command was cancelled, for example with Ctrl+C, and exits with code 130.
Stopping `dev` with Ctrl+C reports it too, after the Window and the frontend
server have stopped.

**Fix:** nothing to fix; run the command again to finish it.

### RAXCLI8101

A doctor check failed. `doctor --format json` reports one diagnostic with this
code for each failed check, named by its check id.

**Fix:** follow the remediation of the check. See
[Doctor JSON output](../tools/RunicArtifex.Tool/README.md#doctor-json-output).

### RAXCLI8102

A doctor check passed with a warning. `doctor --format json` reports one
diagnostic with this code for each such check.

**Fix:** follow the remediation of the check, or accept the warning.

## Asset packer

`RunicArtifex.Assets.Packer`, which the RunicArtifex.Assets build runs, and
`dotnet rax assets pack` report the `RAXAS1xxx` codes. Human output writes the
message and the link to standard error. See the
[packer guide](../tools/RunicArtifex.Assets.Packer/README.md#exit-codes-and-errors).
The `RunicArtifex.Assets` build targets report the `RAXAS2xxx` codes.

### RAXAS1001

The source directory does not exist. Exit code 1.

**Fix:** build the frontend first, or point the archive at its output folder,
such as Vite's `dist`.

### RAXAS1002

The entry point does not exist in the source directory or was excluded, by
`--exclude` or by a default exclusion (a `.git` path or a `.env*` name). Exit
code 1.

**Fix:** pass the entry document with `--entry-point`, or remove it from the
exclusions.

### RAXAS1003

The archive could not be packed, for example because of an invalid asset path,
a symbolic link or an I/O error. Exit code 1.

**Fix:** correct the path or file that the message names.

### RAXAS1004

The pinned directory mode, the default without `--trusted-generated-output`,
requires Linux. Exit code 1.

**Fix:** pass `--trusted-generated-output` for output of the current build, as
the MSBuild integration does. See
[`--trusted-generated-output`](../tools/RunicArtifex.Assets.Packer/README.md#--trusted-generated-output).

### RAXAS1005

A warning: the archive contains source maps (`*.map`). The packer writes their
count and the first path to standard error as `warning RAXAS1005: …`, so the
`RunicArtifex.Assets` build reports it as a build warning. Source maps can expose the
original source code of the frontend. The archive is written and the exit code
is 0. Since 0.11.

**Fix:** leave the maps out of the production build (Vite's `build.sourcemap`)
or exclude them with `--exclude` or `RaxAssetsDistExclude`. If the
application ships them on purpose, add `RAXAS1005` to `NoWarn`.

### RAXAS1006

`RunicArtifex.Assets.Packer verify` was given an archive that does not exist. Exit
code 1. Since 0.15.

**Fix:** pack the archive first, or correct the path.

### RAXAS1007

`RunicArtifex.Assets.Packer verify` read an archive that is not a valid Runic Artifex Assets
archive: it is not a ZIP file, its manifest is missing, invalid or of another
version, it declares an asset it lacks or holds one it does not declare, or an
asset differs from its manifest's length or SHA-256 digest. The reason follows
the message. Exit code 1. Since 0.15.

**Fix:** pack the archive again from its source, with the build,
`dotnet rax assets pack` or `AssetArchive.WriteAsync`.

### RAXAS2001

The `RunicArtifex.Assets` build targets report this error. The project sets both
`RaxAssetsDist`, a directory the build packs, and `RaxAssetsEmbeddedArchive`,
an archive packed before.

**Fix:** set one of them.

### RAXAS2002

The directory that `RaxAssetsDist` names does not exist when the build packs
it.

**Fix:** build the web UI before compiling the project, or correct the path.

### RAXAS2003

The asset packer that `RaxAssetsPackerPath` names does not exist. By default
it is `tools/net10.0/RunicArtifex.Assets.Packer.dll` in the `RunicArtifex.Assets` package.

**Fix:** restore the project again, or correct `RaxAssetsPackerPath`.

### RAXAS2004

The archive that `RaxAssetsEmbeddedArchive` names does not exist.

**Fix:** pack the archive first, or correct the path.

### RAXAS2005

The asset packer could not pack `RaxAssetsDist`. Its own `RAXAS1xxx` error is
above in the build output.

**Fix:** follow the packer error.

### RAXAS2006

The archive that `RaxAssetsEmbeddedArchive` names failed the packer's check
before it was embedded: it is not a valid Assets archive, or an asset
does not match its manifest. The packer's `RAXAS1007` error with the reason is
above in the build output. The build checks the archive because
`AssetArchive.ReadEmbedded` does not check digests at run time. The check runs
again when the archive or the packer changes. Since 0.15.

**Fix:** pack the archive again from its source, or correct the path.

## Runic Artifex Desktop build

The `RunicArtifex.Desktop` build targets report these errors and the warning
`RAXDESK007`; `RAXDESK001` comes from
`RunicArtifex.Desktop.Kestrel`, `RAXDESK005` and `RAXDESK006` from
`RunicArtifex.Desktop.NativeServer`.
The experimental IDs `RAXDESK100` to `RAXDESK102`, `RAXDESK104` (the side panel, until 0.22.0) and
`RAXDESK105` (the close drain, until 0.22.0) are retired; `RAXDESK103` (hosted applications) is in use
([Graduated and retired IDs](experimental.md#retired)).

### RAXDESK001

`RaxDesktopMinimalHost` has a value other than `true` or `false`. The
property selects how `RunicArtifex.Desktop.Kestrel` builds its ASP.NET Core host.

**Fix:** set it to `true` or `false`, or remove it for the default, `false`.

### RAXDESK002

A Native AOT publish for `win-x64` or `win-arm64` links the WebView2 loader
statically, but the restored `Microsoft.Web.WebView2` package has no
`WebView2LoaderStatic.lib` for the runtime identifier.

**Fix:** restore the project for the runtime identifier again, so the
`Microsoft.Web.WebView2` native SDK assets are present.

### RAXDESK003

`RaxDesktopServer` has a value other than `Native`, `Kestrel` or `None`.

**Fix:** set it to `Native` for the native server, `Kestrel` for ASP.NET Core
Kestrel, `None` for an executable that opens no Desktop window, or remove
it: with one server package it selects that server, and with both the native
server.

### RAXDESK004

The executable references Desktop but no presentation server, or
`RaxDesktopServer` names a server whose package it does not reference. Since
0.15 `RunicArtifex.Desktop` carries no server of its own; without one the first window
would fail with `presentation-server-unavailable`.

**Fix:** add a `PackageReference` to `RunicArtifex.Desktop.NativeServer` (the native
server, without ASP.NET Core, which new applications use) or to
`RunicArtifex.Desktop.Kestrel` (ASP.NET Core Kestrel, the server of 0.14 and earlier),
matching the version of `RunicArtifex.Desktop`. An
executable that opens no Desktop window sets `RaxDesktopServer` to
`None`. See [Migrating to 1.0](migration-1.0.md#desktop-presentation-server).

### RAXDESK005

The native Desktop server has no library for the build: a NativeAOT publish
that links the server's static library (`RaxDesktopNativeServerLinkage`
`Static`, the default) found none (`RunicArtifex.Desktop.NativeServer.Static.<rid>`,
which NuGet restores through `RunicArtifex.Desktop.NativeServer`'s `runtime.json` for a
runtime-specific restore), or `RaxDesktopNativeServerLibraryDirectory` names a
directory without `librax_server` or `rax_server`.

**Fix:** publish with the runtime identifier (`dotnet publish -r <rid>`
restores for it), use a runtime identifier the package supports (its README
lists them), or point `RaxDesktopNativeServerLibraryDirectory` at a directory
with the library, as `buildRunicArtifexApplication` does with its source build.

### RAXDESK006

`RaxDesktopNativeServerLinkage` has a value other than `Static`, `Shared` or
`Application`. The property selects how a NativeAOT publish gets the native
Desktop server: `Static` links the package's static library into the
executable, `Shared` puts the shared library beside it, and `Application`
leaves the server to the application's own Rust static library, which links the
`runic-artifex-server` crate. It has no effect on builds that run under the JIT. Since
0.17.1.

**Fix:** set one of the three values, or remove the property for the default,
`Static`. See
[NativeAOT and an application's own Rust library](../packages/dotnet/RunicArtifex.Desktop.NativeServer/README.md#nativeaot-and-an-applications-own-rust-library).

### RAXDESK007

A warning: `RaxDesktopServer` is `None`, but the project references
`RunicArtifex.Desktop.Kestrel` or `RunicArtifex.Desktop.NativeServer`. `None` declares an
executable that opens no Desktop window, so it uses no presentation
server: a trimmed or NativeAOT build keeps neither, and a window would fail with
`presentation-server-unavailable`. Since 0.22; before, such an executable
served its windows from Kestrel when it referenced it.

**Fix:** remove `RaxDesktopServer` (or set it to `Native` or `Kestrel`) when
the executable opens windows, or remove the server package when it does not. If
the reference is intended, for example because a library brings it in, suppress
the warning with `<NoWarn>$(NoWarn);RAXDESK007</NoWarn>`.

## Application icon

The `RunicArtifex.Platform` build targets derive the Windows `.ico` from the package
icon, `RaxPackageIcon` (by default `icons/icon.png`), when the project sets no
`ApplicationIcon`, and the `RunicArtifex.Platform.MacOS` targets the development
bundle's `icon.icns` ([the application icon](packaging.md#the-application-icon)).
They report these warnings for an icon they cannot use, and the build goes on
without the derived icon: the executable keeps the generic icon, and the
development bundle has none. Since 0.23. A project that treats warnings as
errors fails; fix the icon, or set `RaxApplicationIconGenerationEnabled` to
`false` to derive nothing.

### RAXICON001

The package icon is not a PNG the build can read: another format under a `.png`
name, a damaged file (a wrong checksum, data that ends early), or a PNG larger
than 8192 px. The message says what is wrong.

**Fix:** save the icon as a PNG again, or point `RaxPackageIcon` at another
file.

### RAXICON002

The package icon is not square. Each derived icon is a square, so the build does
not stretch or crop it.

**Fix:** make the icon square, with transparent margins if the artwork is not.

### RAXICON003

The package icon is smaller than 256 px, the largest size in the `.ico`. The
build only scales down.

**Fix:** export the icon at 512 px (or 1024 px, which the Mac App Store needs);
at least 256 px is required.

## Navigation ReactiveUI build

The `RunicArtifex.Navigation.ReactiveUI` and `RunicArtifex.Navigation.ReactiveUI.Reactive`
build targets report this warning. `RAXNAV001` was the experimental
Navigation ID until 0.7.0-preview.7; it is retired and not reused.

### RAXNAV002

The project's resolved references, direct or through another package or
project, contain both navigation adapters: `RunicArtifex.Navigation.ReactiveUI`, which
uses ReactiveUI.Primitives, and `RunicArtifex.Navigation.ReactiveUI.Reactive`, which
uses ReactiveUI's System.Reactive flavor. An application uses one flavor. The
two adapters add extension methods with the same names in different
namespaces, so a file that imports both namespaces fails with CS0121, and
types of the two ReactiveUI distributions do not mix. Since 0.11; earlier
releases did not report the mix. When a `RunicArtifex.Application.Views` ReactiveUI
adapter is referenced too, [`RAXBRIDGE023`](#raxbridge023) reports the mix
as an error instead.

**Fix:** keep one navigation adapter: `RunicArtifex.Navigation.ReactiveUI.Reactive`
with ReactiveUI's System.Reactive flavor, otherwise `RunicArtifex.Navigation.ReactiveUI`.
A reference that arrives through another project or package is changed there.

## RunicArtifex.Create

`dnx RunicArtifex.Create` reports these codes as the fault of a failed run. Human
output prints the link to the entry above the fault line; JSON output carries
the code in `fault.code`. Usage and validation errors (`RAXCREATE001`,
`RAXCREATE002`, `RAXCREATE006`) exit with code 2, other failures with code 1, and a
cancelled run with code 130. See the
[RunicArtifex.Create guide](../tools/RunicArtifex.Create/README.md#exit-codes).

### RAXCREATE001

An option has a value that is not one of its choices, such as
`--frontend solid`. The message lists the choices.

**Fix:** pick one of the listed values.

### RAXCREATE002

The project name does not start with a letter or contains characters other
than letters, digits, `.`, `_` and `-`.

**Fix:** choose another name.

### RAXCREATE003

The destination directory exists and is not empty. Exit code 1.

**Fix:** choose another name or `--output`, or pass `--force` (since 0.11) to
create the project there anyway, as `dotnet new --force` does; files the
template writes replace existing files of the same name.

### RAXCREATE004

`dotnet new install` of the matching `RunicArtifex.Application.Templates` version
failed. Its output is printed before the fault.

**Fix:** check the NuGet source and network access, or pass
`--template-source` with a source that has the version.

### RAXCREATE005

`dotnet new rax-app` failed. Its output is printed before the fault. With
`--no-install`, the creator uses the installed template, and `dotnet new` fails
when none is installed.

**Fix:** correct the problem the template reports, then run the creator again.
With `--no-install`, install the template with the printed
`dotnet new install` command, or run the creator without `--no-install`.

### RAXCREATE006

`--library` was given with `--translations` or `--nix`, which a solution with
a library does not support yet (since 0.24). The message names the options.
`dotnet new rax-app` itself creates the solution without them and prints a
warning that names each one.

**Fix:** leave out the named options, or create the application without
`--library`.

## Privileged actions

The `RunicArtifex.Platform` build targets validate `RaxPrivilegedAction` and
`RaxPrivilegedCommand` items (`RAXPA001` to `RAXPA009`, `RAXPA011` and
`RAXPA015`) before any platform target reads
them; the `RunicArtifex.Platform.Linux.Polkit` targets then report `RAXPA010`,
`RAXPA012`, `RAXPA013` and `RAXPA014` before they write the Polkit policy.
The `RunicArtifex.Platform.Linux.Polkit`, `RunicArtifex.Platform.MacOS` and
`RunicArtifex.Platform.Windows.Elevation` targets report `RAXPA108` for a renamed
build name.
The `PrivilegedActions` class is written only when none of them remains. See
[Declare privileged actions](../packages/dotnet/RunicArtifex.Platform/README.md#declare-privileged-actions)
and the [Polkit package guide](../packages/dotnet/RunicArtifex.Platform.Linux.Polkit/README.md).

### RAXPA001

`RaxPrivilegedActionsClassName` is not a C# identifier, or
`RaxPrivilegedActionsNamespace` is not a C# namespace.

**Fix:** set a valid name, or remove the property to use `PrivilegedActions`
in the project's root namespace.

### RAXPA002

Two items have the same action ID, or two actions generate the same property
name.

**Fix:** give each action its own ID; set `Name` on one of two actions whose
last ID segments are the same.

### RAXPA003

Two actions cannot be told apart by their first argument: they have the same
`Verb`, even for different programs, or one of them has none. pkexec authorizes
an action by the program's real path and the verb, but the privileged program
sees only the verb, and one executable can be installed under several paths
(a wrapper script and its target). With a shared verb, pkexec could authorize
one action while the program acts on another.

**Fix:** give every action its own `Verb`. Use an action without a `Verb` only
when it is the only action.

### RAXPA004

The action ID is not a lowercase reverse-DNS name with at least two segments,
such as `org.example.app.activate`.

**Fix:** use lowercase ASCII letters, digits and hyphens, separated by dots.

### RAXPA005

`Program` is missing or is not an absolute, normalized path. pkexec matches
the policy against the program's real path.

**Fix:** set `Program` to the path the program is installed at, without
symbolic links, `.` or `..`, for example `$(MyInstallPrefix)/libexec/app/helper`.

### RAXPA006

`Description` or `Message` is missing. The authentication dialog shows them.

**Fix:** describe the action and say why authentication is required.

### RAXPA007

`Verb` is longer than 4096 characters or contains a NUL character.

**Fix:** use a short word such as `activate`.

### RAXPA008

`ArgumentPattern`, or a pattern in a `RaxPrivilegedCommand`'s `Arguments`, is
not a valid regular expression on its own, or it needs
backtracking. It is compiled with `RegexOptions.NonBacktracking`, as at run
time, so backreferences and lookarounds are rejected here.

**Fix:** correct the pattern. It is matched against the whole argument. List
the allowed characters: `\d` and `\w` match every script's digits and letters,
a negated class such as `[^/]` matches a line break, an inline `(?i)` makes
`[a-z]` match the Kelvin sign (U+212A), and `(?x)` turns `#` into a comment.
The pattern must be valid both alone and anchored as `^(?:pattern)\z`.

### RAXPA009

`MaximumArguments` is not a number from 0 to 64.

**Fix:** set the number of arguments the action accepts after its verb.

### RAXPA010

`PolkitAllowGui` is neither `true` nor `false`.

**Fix:** set `true` only when the program opens windows as root; pkexec then
keeps `DISPLAY` and `XAUTHORITY`.

### RAXPA011

The property name generated for the action is not a C# identifier, is the
class name, or is reserved: `All`, the property names platform packages
generate in other parts of the class (`MacOSDaemon`, `WindowsElevation`), and
any name in `RaxPrivilegedActionsReservedNames`.

**Fix:** set `Name` on the item.

### RAXPA012

`PolkitAllowAny`, `PolkitAllowInactive` or `PolkitAllowActive` is not a Polkit authorization:
`no`, `yes`, `auth_self`, `auth_self_keep`, `auth_admin` or `auth_admin_keep`.

**Fix:** use one of them, or remove the metadata to require an administrator's
password each time (`auth_admin`).

### RAXPA013

`Program`, `Description`, `Message`, `Verb` or `PolkitIconName` contains a line
break, another control character, a character XML cannot carry (such as
U+FFFE) or `]]>`. polkitd keeps only the last piece of text its XML parser
reports, and the parser splits text at line breaks.

**Fix:** write the text on one line, with characters XML allows.

### RAXPA014

A warning: `PolkitAllowAny`, `PolkitAllowInactive` or `PolkitAllowActive` is `yes`, `auth_self`
or `auth_self_keep`. `yes` lets every matching subject run the program as root
without authenticating. `auth_self` accepts the user's own password, which any
process running as that user can effectively supply, so it does not stand
between the user's processes and root.

**Fix:** use `auth_admin` or `auth_admin_keep`. To let specific users or groups
run the action without a password, add a site rule in `/etc/polkit-1/rules.d`
on the machines that need it.

### RAXPA015

A `RaxPrivilegedCommand` item is invalid: its `Action` names no
`RaxPrivilegedAction` item, its name is empty, longer than 4096 characters or
contains a NUL character, its action has another command with the same name,
`Arguments` has an empty pattern (two `;` in a row) or more than 63 patterns,
or `MinimumArguments` is not a number from 0 to the number of patterns. It is
also reported when an action sets `MaximumArguments` lower than one of its
commands needs, counting the command name.

**Fix:** set `Action` to an action's ID, give each command of an action its own
name, write one pattern per argument separated by `;` (`\x3B` for a semicolon
inside a pattern), and remove `MaximumArguments` from an action with commands,
which then accepts as many arguments as its longest command.

### RAXPA101

A `RunicArtifex.Platform.MacOS` daemon setting is missing or invalid: once
`RaxMacPrivilegedDaemonLabel` is set, the label, `RaxMacBundleIdentifier`
(by default `ApplicationId`)
and `RaxMacPrivilegedDaemonIdentifier` must be reverse-DNS names,
`RaxMacTeamIdentifier` the ten-character Team ID (the daemon's launch
constraint names it), and `RaxMacPrivilegedDaemonProgram` the daemon
executable's path in the bundle, starting with `Contents/`. These macOS checks
(`RAXPA101` to `RAXPA107`) run after the shared ones; nothing is written
while any of them remains. See the
[macOS package guide](../packages/dotnet/RunicArtifex.Platform.MacOS/README.md#privileged-actions).

**Fix:** set the properties, or remove `RaxMacPrivilegedDaemonLabel` from a
project that does not build the macOS daemon.

### RAXPA102

An action ID starts with a namespace macOS uses for its own authorization
rights or rules (`system.`, `config.`, `com.apple.`, `authenticate`, `admin`,
`allow` or `default`). The daemon defines a right named after each action ID,
and must not redefine one of the system's.

**Fix:** use the application's own reverse-DNS prefix.

### RAXPA103

An action's `Message`, the text of the macOS authorization dialog, is longer
than 1024 characters or contains a NUL character.

**Fix:** shorten the message.

### RAXPA104

`MacProgram` is not a path inside the bundle (such as `Contents/MacOS/helper`)
or a normalized absolute path: it is empty or has empty, `.` or `..` segments.

**Fix:** give the program's path inside the bundle, or its absolute path.

### RAXPA105

`MacProgramIdentifier` is not a reverse-DNS code-signing identifier, or an
action runs a program from the bundle (a relative `MacProgram`) without one. A
program whose path someone other than root can change runs only when its
signature names this identifier.

**Fix:** set `MacProgramIdentifier` to the identifier the program is signed
with (`codesign --identifier`).

### RAXPA106

The macOS privileged daemon (`RaxMacPrivilegedDaemon`) is published, or built
for a runtime identifier, without `PublishAot`. Code signing covers only the
executable; a JIT runtime also loads assemblies, `*.deps.json` and
`*.runtimeconfig.json` files that nothing checks, and the daemon runs as root.

**Fix:** set `PublishAot` to `true` in the daemon's project.

### RAXPA107

An application with a macOS privileged daemon is published, or built for a
macOS runtime identifier, without `PublishAot` (outside
`RaxMacPrivilegedDevelopmentSigning`). The daemon trusts the application's signature, but a JIT runtime
reads startup hooks (`DOTNET_STARTUP_HOOKS`) and debugger and profiler settings
from whoever starts it, so code the application does not contain could run
under its signature.

**Fix:** publish the application with `PublishAot` set to `true`.

### RAXPA108

The project still sets a privileged-action build name that has been renamed:
the property `RunicPolkitPolicy` (now `RaxPolkitPolicyCopyEnabled`),
`RunicMacLaunchDaemonPlist` (now `RaxMacLaunchDaemonPlistCopyEnabled`) or
`RunicElevatedHelper` (now `RaxWindowsElevatedHelper`), or the metadata
`AllowAny`, `AllowInactive`, `AllowActive`, `AllowGui` or `IconName` on a
`RaxPrivilegedAction` item (now `PolkitAllowAny`, `PolkitAllowInactive`,
`PolkitAllowActive`, `PolkitAllowGui` and `PolkitIconName`, like
`WindowsProgram` and `MacProgram`). The old names are no longer applied; each
one the project still sets is reported once, and the message names its
replacement. Design-time builds do not report it.

**Fix:** rename the property or metadata in the project file, its imports or the
command line, for example `<RunicElevatedHelper>` to
`<RaxWindowsElevatedHelper>` or `AllowActive="auth_admin_keep"` to
`PolkitAllowActive="auth_admin_keep"`.

## D-Bus source generator

`RunicArtifex.Platform.Linux.DBus` generates proxies and services from introspection XML
listed as `AdditionalFiles` with `RaxDBusMode` metadata. The
[package guide](../packages/dotnet/RunicArtifex.Platform.Linux.DBus/README.md#generate-proxies-and-services)
describes the metadata. Each diagnostic names the XML file and points at the
element or line it concerns. Nothing is generated for a file with an error; a
warning leaves the generated code unchanged.

### RAXDBUS001

`RaxDBusMode` is neither `Proxy`, `Service` nor `Proxy,Service`.

**Fix:** use one of those values. Separate both modes with a comma, not a semicolon.

### RAXDBUS002

The XML file has no `RaxDBusNamespace` metadata, nor its former name
`Namespace`.

**Fix:** add `RaxDBusNamespace="My.App.DBus"` to its `AdditionalFiles` item.

### RAXDBUS003

`RaxDBusVisibility` is neither `internal` nor `public`.

**Fix:** use `internal`, the default, or `public`.

### RAXDBUS004

The compiler could not read the XML file.

**Fix:** check that the file exists and is readable.

### RAXDBUS005

The file is not well-formed XML; the message gives the parser's reason.

**Fix:** correct the XML, or replace it with the service's introspection data.

### RAXDBUS006

The root element is not `<node>`.

**Fix:** wrap the interfaces in `<node>`, as `busctl introspect --xml-interface` writes them.

### RAXDBUS007

An `<interface>` has no name, or a name that is not a D-Bus interface name,
such as one without a dot.

**Fix:** give the interface its full D-Bus name, such as `org.example.Player`.

### RAXDBUS008

The `<node>` declares no `<interface>`.

**Fix:** add the interfaces to generate, or remove the file from `AdditionalFiles`.

### RAXDBUS009

`RaxDBusClassName` is not a C# identifier, or names the proxy of a file with
more than one interface, which gets one proxy class per interface.

**Fix:** use an identifier, or split the interfaces into separate files to name each proxy.

### RAXDBUS010

Two files would generate a type with the same name in one namespace, such as
two interfaces that both end in `.Player`.

**Fix:** set `RaxDBusClassName` on one of them, or give it another `Namespace`.

### RAXDBUS011

An interface member cannot be generated: a method, signal or property name that
is not a D-Bus member name, an argument or property type that is not one
complete D-Bus type, or a property `access` other than `read`, `write` or
`readwrite`. The message names the member.

**Fix:** correct the XML.

### RAXDBUS012

A generated member would take the name of another member of its class, so one
would hide, overload or duplicate the other. The message names the class, the
member and the D-Bus method, property or signal it was generated for. The
generator reports this instead of generating:

- a member with the name of a `DBusProxy` or `DBusObject` member, such as
  `CallAsync` for a method `Call`, `WatchSignalAsync` for a signal `Signal`,
  `Path` for a service property `Path` or `EmitSignal` for a service signal
  `Signal`;
- a member with the name of an `object` member or of the class itself;
- a member that another generated member already uses, such as
  `GetPropertiesAsync` for a property `Properties`, `WatchPropertiesAsync` for a
  signal `Properties`, `InterfaceName` in a proxy, or the same name from two
  interfaces of one service file, including two interfaces that end in the same
  name.

Before 0.9, the service-file duplicates were reported as RAXDBUS011, and the
other collisions compiled with the inherited member silently hidden. Since 0.11 a
service property named `MaxConcurrentCalls` collides with the `DBusObject` member
of that name.

**Fix:** put interfaces whose members collide in separate files, or set
`RaxDBusClassName`. A D-Bus member whose name collides with an inherited member
cannot be generated; call it with `DBusProxy.CallAsync`, `GetPropertyAsync` or
`WatchSignalAsync`, or answer it in a `DBusObject` you write yourself, and leave it
out of the XML the generator reads.

### RAXDBUS013

Warning. The XML has a standard D-Bus annotation, set to `true`, that the
generated code does not carry out:

- `org.freedesktop.DBus.Deprecated` on an interface, method, signal or property:
  the generated members are not marked `[Obsolete]`.
- `org.freedesktop.DBus.Method.NoReply` on a method, in `Proxy` mode: the
  generated `<Method>Async` waits for a reply that the service may never send.
  A service ignores the annotation, since a caller that asks for no reply
  discards one.

The file is generated as before; each annotation is reported once per file.
Annotations that are `false`, `org.freedesktop.DBus.Property.EmitsChangedSignal`,
which the generator applies, and annotations of other tools, such as
`org.gtk.GDBus.*`, are not reported.

**Fix:** for a deprecated member, prefer its replacement, and remove the
annotation from the project's copy of the XML, or the member if the application
does not use it. For a `NoReply` method, pass a cancellation token or set the
proxy's `Timeout`, or call it with `DBusProxy.CallAsync` and leave it out of the
XML. To accept the warning for the whole project, add `RAXDBUS013` to
`NoWarn`.

## Privileged actions on Windows

The `RunicArtifex.Platform.Windows.Elevation` build targets report these errors for
the `WindowsProgram` metadata of `RaxPrivilegedAction` items and for a helper
project (`RaxWindowsElevatedHelper`). See the
[package guide](../packages/dotnet/RunicArtifex.Platform.Windows.Elevation/README.md).

### RAXEL001

`WindowsProgram` is not a path relative to the application's directory or a
local absolute path: it contains `.` or `..`, is a network (`\\server\share`),
device (`\\?\`) or drive-relative (`C:helper.exe`) path, ends in a dot or space,
or contains a character Windows does not allow in a file name.

**Fix:** use a path such as `helpers\example-helper.exe`, or an absolute path
under `C:\Program Files`.

### RAXEL002

An elevated helper is published, or built for a runtime identifier, without
`PublishAot`. An elevated process takes its environment from the user's
profile, which the user can write, and a JIT runtime loads startup hooks
(`DOTNET_STARTUP_HOOKS`), another runtime (`DOTNET_ROOT`) or a profiler
(`CORECLR_PROFILER`) from it.

**Fix:** set `PublishAot` to `true` in the helper's project.

### RAXEL003

The helper's own `ApplicationManifest` does not request `requireAdministrator`.

**Fix:** remove `ApplicationManifest` to use the package's manifest, or set
`requestedExecutionLevel level="requireAdministrator"` in yours.

### RAXEL004

The helper is not a console executable (`OutputType` `Exe`). Tools a GUI
helper starts would not inherit the output it sends to the application.

**Fix:** set `OutputType` to `Exe`; the provider starts the helper with its
window hidden.

### RAXEL005

An elevated helper is published or linked with `EventSourceSupport` or
`IlcStandaloneGCSupport` turned on, or with `InvariantGlobalization` off, for
example through a global property or a later import that overrides the
package's values. The NativeAOT runtime reads its settings from the user's
environment before `Main`: EventPipe would connect to `DOTNET_DiagnosticPorts`
or write `DOTNET_EventPipeOutputPath`, the standalone GC would load
`DOTNET_GCPath`, and ICU could be loaded through
`DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU`.

**Fix:** remove the setting; the package turns them off and invariant
globalization on for helpers.

## RunicArtifex.Platform analyzers

The `RunicArtifex.Platform` package carries Roslyn analyzers for its API, with code
fixes in the IDE (since 0.14). They run in every project that uses
`RunicArtifex.Platform`, also one that gets it only through another package, such as
`RunicArtifex.Desktop` or a Views host adapter. They report while you type and in a
build.

### RAXPLAT001

The title and command id of `new DesktopMenuItem(title, commandId)` look
swapped: the title is shaped like a command id (lower-case segments joined by
dots, underscores or hyphens, such as `file.new`) and the command id is not a
valid one (1 to 64 ASCII letters, digits, dots, underscores or hyphens) or reads
like a title (`New Window`). Both parameters are strings, so the order is not
checked by the compiler; the 0.11 rename from `DesktopMenuCommand(id, label)`
reversed it. An invalid command id also throws when the menu is set.

**Fix:** pass the title first, and name the arguments so the order reads in the
source: `new DesktopMenuItem(Title: "New Window", CommandId: "file.new")`. The
code fix does both. Suppress the warning for a title that really is shaped like
an id.

## Vite plugin

`@runic-artifex/vite-plugin-rax` reports these errors when Vite resolves its
configuration, and while `dotnet rax dev` serves, a frontend module that does
not compile. Numbers below `007` are not assigned. See the
[plugin guide](../packages/web/vite-plugin-rax/README.md).

### RAXVITE007

`rax({ devtools: true })` is served without the Vite DevTools dock: the
plugins array has no `DevTools()` from `@vitejs/devtools`. (The Vite DevTools
dock is the bar that Vite adds to the page while it serves it, with a Runic Artifex
panel; it is not the browser's developer tools, which F12 or Inspect opens.)

**Fix:** install `@vitejs/devtools` and add `DevTools()` to the plugins, as the
`rax-app` template's Vite starters do, or leave `devtools` at its default,
`"auto"`, which shows the dock's Runic Artifex panel only when `DevTools()` is
registered.

### RAXVITE008

A frontend module does not compile in the Vite development server that
`dotnet rax dev` runs: a syntax error in a `.ts`, `.tsx`, `.vue` or `.svelte`
file, an import that does not resolve, or another Vite plugin's error. Since
0.23 the plugin prints each such error as one line in MSBuild's form, with the
module's absolute path and the 1-based position, and the name of the Vite plugin
that failed at the start of the message, so that IDE error lists show it next to
the build's errors (see [IDE contract](../tools/RunicArtifex.Tool/README.md#ide-contract)).
`[rax] Frontend errors cleared` follows once the modules compile again. The
plugin prints nothing when Vite serves without `dotnet rax dev`. There is no
type check: a type error that Vite still compiles is not reported.

**Fix:** correct the module at the line and column given; the page's error
overlay and Vite's output show the same error with its code frame.
