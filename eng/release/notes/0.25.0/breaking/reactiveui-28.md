- **The ReactiveUI adapters move to ReactiveUI 28 (D088.5).** `RunicArtifex.Application.Views.ReactiveUI`,
  `RunicArtifex.Application.Views.ReactiveUI.Reactive`, `RunicArtifex.Navigation.ReactiveUI` and `RunicArtifex.Navigation.ReactiveUI.Reactive`
  require `ReactiveUI`, `ReactiveUI.Core` and `ReactiveUI.Reactive` `[28.1.0, 29)` (was `[26.0.1, 27)`),
  `ReactiveUI.Binding` and `ReactiveUI.Binding.Reactive` `[12.2.0, 13)` (was `[9.1.0, 10)`), and
  `ReactiveUI.Primitives`, `ReactiveUI.Primitives.Reactive` and `ReactiveUI.Disposables` `[10.4.1, 11)` (was
  `[9.0.0, 10)`), and bring Splat 22.1.1 and `ReactiveUI.SourceGenerators` 7.2.0. Primitives 10.4.1 is the floor
  because 10.4.0 has a scheduler race (reactiveui/Primitives#285). The release policy lets these adapters take a new
  ReactiveUI major in a minor release ([Dependencies](../../../eng/release/README.md#dependencies)). Their API and the
  generated contracts are unchanged. To upgrade an application that uses them:
  - Move its own ReactiveUI references with them: `ReactiveUI` and a platform package such as `ReactiveUI.WPF` to
    28.1.0 or a later 28.x, an explicit `ReactiveUI.Binding` to 12.2.0, `ReactiveUI.Primitives` and
    `ReactiveUI.Disposables` to 10.4.1, `ReactiveUI.SourceGenerators` to 7.2.0 (its generated bindings call Binding 12's
    runtime helpers) and Splat to 22.1.1. A restore with an older one fails, since the adapters' ranges exclude it. The
    RunicArtifex forks move too: `RunicArtifex.DynamicData` to 11.0.0 and `RunicArtifex.ReactiveUI.Validation` to
    10.0.0.
  - With `RunicArtifex.ReactiveUI.Validation` 10.0.0, a validation call on a member that ReactiveUI.SourceGenerators or
    ReactiveUI.Binding generates, such as a `[Reactive]` field's property, needs exactly ReactiveUI.SourceGenerators
    7.2.0 and ReactiveUI.Binding 12.2.0, the versions ReactiveUI 28.1.0 brings; with others the build fails with
    `RUVG009`. Runic Artifex's adapters resolve exactly these (they require SourceGenerators 7.2.0 or later and Binding
    `[12.2.0, 13)`, and NuGet takes the lowest), so only an application that raises either itself, directly or through
    a later ReactiveUI 28 release, meets it. It then keeps them on 7.2.0 and 12.2.0 until a Validation release
    supports the newer ones, or declares those members itself.
  - A project that doesn't enable `ImplicitUsings` writes `using ReactiveUI;` and the binding namespaces it uses:
    since ReactiveUI 27, its global usings follow the project's setting.
  - ReactiveUI 28 moves its reflection-based APIs into `ReactiveUI.Unsafe` and the platforms' `.Unsafe` packages (such
    as `ReactiveUI.Wpf.Unsafe`): the `…Unsafe` view hosts, `RegisterViewsForViewModels(assembly)` and
    `WithViewsFromAssembly`, `AutoPersist` without metadata, `ReactiveProperty<T>.AddValidation(() => …)` and the
    untyped `ISuspensionHost` members. Code that uses one references that package, or moves to the generated
    alternative of SourceGenerators 7 (`[RegisterView]` with `RegisterGeneratedViews()`, `[AutoPersist]`,
    `[ReactiveValidation]`). Runic Artifex uses none of them.
  - Binding 11 takes property paths as delegates: `WhenAnyValue`, `WhenChanged`, `Bind`, `OneWayBind`, `BindCommand`,
    `BindInteraction`, `InvokeCommand` and the other binding methods accept an inline lambda as before, but an
    `Expression<Func<…>>` held in a variable goes to the method's `…Unsafe` overload. The analyzer error RXUIBIND022
    reports a selector that is not a property path.
  - Rebuild libraries that use the adapters against 0.25 and ReactiveUI 28, as with every Runic Artifex release: Runic Artifex
    packages reference each other at their exact release.

  [The adapter's ReactiveUI 28 notes](../../../packages/dotnet/RunicArtifex.Application.Views.ReactiveUI/README.md#reactiveui-28)
  have the details.
