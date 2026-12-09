# System.Reactive ReactiveUI adapter for RunicArtifex.Navigation

`RunicArtifex.Navigation.ReactiveUI.Reactive` connects
[RunicArtifex.Navigation](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Navigation/README.md)
regions to ReactiveUI 28's System.Reactive distribution (`ReactiveUI.Reactive`).
It is the counterpart of
[`RunicArtifex.Navigation.ReactiveUI`](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Navigation.ReactiveUI/README.md)
with `System.Reactive.Unit` and `IScheduler` in place of `RxVoid` and
`ISequencer`; that page describes the API and lifetimes, and its
[walkthrough](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Navigation.ReactiveUI/README.md#walkthrough)
applies to this flavor with the substitutions below. The package depends on
`RunicArtifex.Navigation` and `ReactiveUI.Reactive` only, with no `RunicArtifex.Application.Views`.
The types are in the `RunicArtifex.Navigation.ReactiveUI.Reactive` namespace.

```sh
dotnet add package RunicArtifex.Navigation.ReactiveUI.Reactive --prerelease
```

Runic Artifex Views apps reference this package next to `RunicArtifex.Application.Views.ReactiveUI.Reactive`,
which no longer brings it. Choose one flavor per app: with a RunicArtifex.Application.Views
ReactiveUI adapter, a mix of flavors fails with `RAXBRIDGE023`. The two
navigation adapters add extension methods with the same names in different
namespaces; a project that references both without a Views adapter, directly or
through another package or project, gets build warning
[`RAXNAV002`](https://github.com/Runic-Artifex/sdk/blob/main/docs/diagnostics.md#raxnav002)
(since 0.11).

```csharp
BackCommand = Main.CreateBackCommand(); // on this ViewModel's own region: no disposal
```

The Back command returns a
`ReactiveCommand<Unit, NavigationOutcome>` and, without an `outputScheduler`,
delivers on ReactiveUI's main-thread scheduler: the model context in a Runic Artifex
Views app that calls `AddRaxReactiveModelContext()` from
`RunicArtifex.Application.Views.ReactiveUI.Reactive`, the dispatcher in WPF; see
[Scheduling](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Navigation.ReactiveUI/README.md#scheduling).

The selection API is the same source as the default flavor's
([selecting tabs](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Navigation.ReactiveUI/README.md#selecting-tabs)):
`WhenSelectedChanged()`, `WhenSelectedIndexChanged()`, `WhenIsTransitioningChanged()`
and `WhenIsBusyChanged()` observe a `NavigationSelection`, and
`CreateSelectCommand()` returns a `ReactiveCommand<int, NavigationOutcome>` and
takes an optional `IScheduler` (since 0.12). `WhenRegionsChanged()` and
`CreateCloseCommand()`, a `ReactiveCommand<NavigationRegion, NavigationOutcome>`
over `RemoveAsync`, follow tabs that open and close at run time (since 0.16).

The entry API is the same source as the default flavor's
([entry lifecycle and result commands](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Navigation.ReactiveUI/README.md#entry-lifecycle-and-result-commands),
[leave confirmation through an interaction](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Navigation.ReactiveUI/README.md#leave-confirmation-through-an-interaction)),
with these differences:

- `WhenNavigatedTo()` passes a `ContainerDisposable` scope, as `WhenActivated`
  does in this flavor; it converts to `CompositeDisposable`.
- `WhenNavigatedFrom()` returns an `IObservable<NavigationExit>`.
- `CreateCompleteCommand()`, `CreateDismissCommand()` and `CreateCloseCommand()`
  return `ReactiveCommand<Unit, NavigationOutcome>` (`ReactiveCommand<TResult,
  NavigationOutcome>` for the overload that completes with the command's
  parameter) and take an optional `IScheduler`.
- `ReactiveLeaveConfirmation.WithInteraction()` and
  `ReactiveNavigationRegionGuard.WithInteraction()` take a
  `ReactiveUI.Binding.Reactive.IInteraction<TPrompt, bool>`. An unanswered question
  fails the departure and is logged as `NavigationGuardFailed` (event 1060) with
  `ErrorType` `ReactiveUI.Binding.Reactive.UnhandledInteractionException`2`.

The [native command composition recipe](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Navigation.ReactiveUI/README.md#native-command-composition)
also applies here. Use `ReactiveUI.Reactive`, `System.Reactive.Linq` and
`RunicArtifex.Navigation.ReactiveUI.Reactive` instead of the default flavor's namespaces,
and `Unit`/`IScheduler` instead of `RxVoid`/`ISequencer`. Both flavors compose over
the same core engine and work independently of the WPF or web presentation choice.

The package targets ReactiveUI.Reactive 28.1.0 and brings System.Reactive 7.0.0
transitively. Its category is `RunicArtifex.Navigation.ReactiveUI.Reactive`, with events
1044-1049 reserved.
