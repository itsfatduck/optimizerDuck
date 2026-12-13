# Repository Guidelines

## Project Overview

**optimizerDuck** is an elevated Windows WPF app for performance, privacy, and customization. Keep `optimizerDuck.slnx` limited to the app and its tests.

## Architecture & Data Flow

- `App` builds the .NET host; DI supplies WPF-UI navigation, pages, view models, and services. Most are singletons; legal dialogs are transient. Keep per-run state out of DI.
- Route applies and tool mutations through `OperationRunner`. `OptimizationService`, Customize, and tools submit an `OperationRequest`. The runner locks the subject, creates a `ChangeSet`, and persists eligible undo steps before reporting the result. Cancellation can leave partial work; preserve its undo data.
- Keep Registry, service, and scheduled-task I/O in the static, stateless `RegistryService`, `ServiceProcessService`, and `ScheduledTaskService`. Probe first; record `Skip` when already at target. Providers record outcomes in `call.Changes` and return `OpResult`; do not both record and throw the same failure.
- Use `RevertManager` for undo. It shares the per-subject file lock with apply, atomically writes the journal, and replays steps in reverse order. Verify each step's effect before removing it; unreadable or denied state is not success. `%LocalAppData%\optimizerDuck\Revert\` stores undo and configurable option batches; `History\` is best-effort reporting, not a source of undo or verified state.
- Refresh UI state from live probes and surviving undo data after apply or revert. Unknown reads are not matches; older configurable backups without option metadata remain undoable but unverified.

## Key Directories

- `optimizerDuck/Domain/Optimizations/Categories/` and `optimizerDuck/Domain/Customize/Categories/`: tweak definitions and metadata, discovered by reflection.
- `optimizerDuck/Domain/Execution/` and `optimizerDuck/Domain/Revert/Steps/`: change accounting and typed undo steps.
- `optimizerDuck/Services/System/Primitives/`: shared Windows providers. `optimizerDuck/UI/`: WPF views, state, and command handlers.
- `optimizerDuck/Resources/Languages/`: neutral `Translations.resx` and locale satellites. `optimizerDuck.Test/`: domain, service, and WPF tests.

## Development Commands

Run from the repo root. The first three commands mirror [CI](.github/workflows/ci.yml).

```powershell
dotnet restore optimizerDuck.slnx
dotnet build optimizerDuck.slnx --configuration Release --no-restore
dotnet run --project optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build -- -longRunning 30

# Focused test after a Release build (Microsoft.Testing.Platform, not VSTest --filter)
dotnet test optimizerDuck.slnx --no-build -c Release --filter-class "*OperationRunnerTests*"
# Use --filter-method "*MethodName*" for a single method.

# Lint/format when CSharpier is installed; use its executable, not dotnet csharpier.
csharpier check .
csharpier format .

# Run from an elevated shell; applying tweaks changes the host.
dotnet run --project optimizerDuck/optimizerDuck.csproj
```

For resource changes, run `python .agents/skills/resx-translation/helpers/resx_audit.py optimizerDuck/Resources/Languages --check-designer --no-untranslated`.

## Code Conventions & Common Patterns

- **C#:** Follow `.editorconfig` (four spaces, LF, file-scoped namespaces). Use `_camelCase` fields and `*Async` methods; pass `CancellationToken` as the last argument and forward it. Keep comments for non-obvious constraints.
- **WPF:** Use constructor injection and CommunityToolkit.Mvvm (`[ObservableProperty]`, `[RelayCommand]`). Update bound UI state on the dispatcher; command handlers surface localized failures through the existing dialog or snackbar path.
- **Optimizations:** Add a nested `[Optimization(Id = "guid", Risk = ..., Tags = ...)]` class. Prefer `DeclarativeOptimization` for Registry, service, and task targets; use `BaseOptimization` for custom work and return `context.Changes.ToApplyResult()` from custom `ApplyAsync`.
- **Customize:** Add a nested `[CustomizeSetting(Section = ..., Icon = ..., Recommendation = ...)]` class deriving from `BaseCustomizeSetting`. `GetStateAsync` evaluates required toggles; declare `CustomizeRefreshScope` when Windows needs a refresh.
- **Windows targets:** Verify exact keys, types, services, tasks, ETW AutoLoggers, and side effects against Microsoft docs or Windows evidence. Keep supported older Windows targets; branch by build, edition, app version, or hardware instead of dropping keys still in use. Use pure builders such as `BuildRegistryItems(...)` so apply, probe, and undo use the same targets. Split breaking side effects into separate opt-in tweaks with explicit `Risk`, `RequiresRestart`, and `TradeOff`.
- **Localization:** Use `Loc.Instance["Key"]` in C# and existing XAML resource bindings such as `{extensions:Loc Sidebar.Dashboard}`. Preserve placeholders and English technical terms; avoid em dashes in translations. Keep neutral and satellite keys, generated `Translations.Designer.cs`, `SupportedLanguages`, and the project's satellite list in sync.
- **Approval:** Ask before changing NuGet dependencies, the solution, `OperationRunner` or core revert semantics, or committing, pushing, or closing issues. Never commit secrets or machine-specific paths or touch unrelated stashes.

## Important Files

- Startup and DI: [App.xaml.cs](optimizerDuck/App.xaml.cs) and [ApplicationServiceCollectionExtensions.cs](optimizerDuck/ApplicationServiceCollectionExtensions.cs).
- Execution and undo: [OperationRunner.cs](optimizerDuck/Services/Optimization/OperationRunner.cs), [OptimizationService.cs](optimizerDuck/Services/Optimization/OptimizationService.cs), and [RevertManager.cs](optimizerDuck/Services/Revert/RevertManager.cs).
- Compatibility and locales: [app project](optimizerDuck/optimizerDuck.csproj), [WindowsBuilds.cs](optimizerDuck/Domain/Conditions/WindowsBuilds.cs), [Shared.cs](optimizerDuck/Common/Helpers/Shared.cs) (build predicates and data paths), and [SupportedLanguages.cs](optimizerDuck/Domain/UI/SupportedLanguages.cs).
- Packaging: [publish.bat](publish.bat) tests then publishes locally. [Release workflow](.github/workflows/release.yml) owns x64/ARM64 release packaging.

## Runtime/Tooling Preferences

- Use Windows, .NET 10 SDK, and NuGet via `dotnet restore`; no Node or Bun needed for app work. `global.json` selects the test runner, not an SDK version. Python is only needed for optional localization helpers.
- Keep app TFM `net10.0-windows` without a Windows SDK suffix to avoid shipping the large CsWinRT projection. Keep `<CETCompat>false</CETCompat>` for Windows 10 startup compatibility. Both projects enforce code style and treat warnings as errors.
- Prefix commands with `rtk` when available. In Windows PowerShell 5.1, use `; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }` instead of `&&` between dependent commands.

## Testing & QA

- Use xUnit v3 and Microsoft.Testing.Platform. Build and run focused tests for changes; CI runs the full suite with `-longRunning 30`. Cover affected Windows build tiers and failure paths, not just success.
- Use hand-written doubles and isolated real I/O: temp app data and `HKCU\Software\TestOptimizerDuck*` fixtures cleaned in `finally` or `Dispose`. Keep suite execution serialized because tests share process-wide state.
- Run WPF tests on STA via `RunInStaThreadAsync`. Never construct `new Application()` in tests; its process-global dispatcher breaks later tests. Load resources into a `Window` or `ResourceDictionary`; initialize `PackUriHelper.UriSchemePack` if resolving `pack://` URIs.
- Run [OptimizationValidationTests](optimizerDuck.Test/Services/OptimizationValidationTests.cs) for unique IDs, required descriptions/trade-offs, impacts, HTTPS sources, and internal tokens leaking into UI copy. Run [LanguageManagerTests](optimizerDuck.Test/Services/Configuration/LanguageManagerTests.cs) for satellite keys and placeholders.

## Agent skills

### Issue tracker

Track issues and specs as local Markdown under `.scratch/`. See [issue tracker](docs/agents/issue-tracker.md).

### Triage labels

Use the default triage roles. See [triage labels](docs/agents/triage-labels.md).

### Domain docs

Use the single-context layout when exploring the domain. See [domain docs](docs/agents/domain.md).
