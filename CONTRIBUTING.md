<div align="center">

<a href="https://optimizerduck.app/"><img src="./.github/assets/optimizerDuck.png" alt="optimizerDuck Banner" title="optimizerDuck"/></a>

**English** | [日本語](.github/contributing/CONTRIBUTING.ja-JP.md) | [Türkçe](.github/contributing/CONTRIBUTING.tr-TR.md) | [Italiano](.github/contributing/CONTRIBUTING.it-IT.md)

[Introduction](#introduction) • [Getting Started](#getting-started) • [Architecture Overview](#architecture-overview) • [Ways to Contribute](#ways-to-contribute) • [Creating an Optimization](#creating-an-optimization) • [Creating a Customize Setting](#creating-a-customize-setting) • [The Condition System](#the-condition-system) • [The Refresh Scope System](#the-refresh-scope-system) • [Building New Features](#building-new-features) • [Revert System](#revert-system) • [Testing](#testing) • [Coding Standards](#coding-standards) • [Localization](#localization) • [Pull Request Process](#pull-request-process) • [Issue Guidelines](#issue-guidelines) • [FAQ & Troubleshooting](#faq--troubleshooting) • [License](#license)

</div>

---

# Introduction

Thanks for contributing to **optimizerDuck** — a free, open-source Windows optimization tool built with WPF on .NET 10.

You can help in many ways:

- Reporting bugs with clear reproduction steps
- Suggesting new optimizations or features (open an issue first)
- Improving documentation and guides
- Adding or fixing translations
- Contributing code: optimizations, customize settings, services, UI improvements
- Writing or reviewing tests

> **New here?** Start with [Getting Started](#getting-started), then read [Architecture Overview](#architecture-overview). The two most common code contributions are [Creating an Optimization](#creating-an-optimization) and [Creating a Customize Setting](#creating-a-customize-setting).

---

# Getting Started

### 1. Environment Setup

| Requirement | Notes |
|---|---|
| **Windows 10 or 11, x64 or ARM64** | The app requires administrator privileges and can change system settings. |
| **.NET 10 SDK** | Download from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) |
| **IDE** | [Visual Studio 2026](https://visualstudio.microsoft.com/) (`.NET desktop development` workload), [JetBrains Rider](https://www.jetbrains.com/rider/), or VS Code + C# Dev Kit |
| **Git** | Version control |

Verify your setup:

```powershell
dotnet --version
# Should output 10.x
```

### 2. Fork and Clone

```powershell
# Fork on GitHub first, then clone your fork
git clone --recurse-submodules "https://github.com/<your-username>/optimizerDuck.git"
Set-Location -LiteralPath optimizerDuck

# Add upstream remote to sync with the main repo
git remote add upstream https://github.com/itsfatduck/optimizerDuck.git

# Create a branch for your work (never work on master)
git checkout -b feature/your-feature-name
```

For an existing clone, check for local changes in the [WPF UI submodule](upstream/README.md) before running `git submodule update --init --recursive` after a pull.

### 3. Restore, Build, Test

Run these commands from the repository root. The controls test project is separate from `optimizerDuck.slnx`.

```powershell
# Restore dependencies
dotnet restore optimizerDuck.slnx

# Build (CI uses Release, Debug works too)
dotnet build optimizerDuck.slnx --configuration Release --no-restore

# App tests
dotnet run --project optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build -- -longRunning 30

# Controls tests
dotnet test --project upstream/wpfui/tests/Wpf.Ui.UnitTests/Wpf.Ui.UnitTests.csproj --configuration Release
```

To check formatting, run `csharpier check .`. To format your changes, use `csharpier format .`.

To run the app, use `dotnet run --project optimizerDuck/optimizerDuck.csproj` in an elevated prompt. Applying settings changes Windows.

### 4. Publishing (maintainers only)

For a local build, `publish.bat` runs the app tests before publishing the selected profile. Use `--no-pause` to skip the final prompt. Use `--skip-tests` only if you've already tested the same revision.

```powershell
.\publish.bat portable x64
.\publish.bat single arm64 --no-pause
```

The [release workflow](.github/workflows/release.yml) packages the source and the x64 and ARM64 executables. Match the tag's three-part numeric version to `Version` and `FileVersion` in [optimizerDuck.csproj](optimizerDuck/optimizerDuck.csproj). The workflow uploads only missing assets. It stops if a published file differs from the local build.

### 5. Quick Start Checklist

Before your first contribution:

- [ ] Fork + clone the repo
- [ ] `dotnet build` succeeds (0 errors)
- [ ] Run the app and controls tests listed under [CI Integration](#ci-integration)
- [ ] `csharpier format .` formats without errors (`csharpier check .` to verify)
- [ ] Read the [Architecture Overview](#architecture-overview) below

---

# Architecture Overview

### Solution Structure

```
optimizerDuck.slnx                          # Solution file (.slnx format)
├── optimizerDuck/                          # Main WPF app (net10.0-windows)
│   ├── App.xaml.cs                         # Host startup, theme, logging
│   ├── ApplicationServiceCollectionExtensions.cs  # DI registrations
│   ├── optimizerDuck.csproj                # TargetFramework net10.0-windows, UseWPF=true
│   ├── app.manifest                        # requireAdministrator UAC level
│   │
│   ├── Domain/                             # Models, interfaces, attributes, and tweak definitions
│   │   ├── Abstractions/                   # IOptimization, ICustomizeSetting, IRevertStep, IWindow,
│   │   │                                   #   ICustomizeCategory, IOptimizationCategory
│   │   ├── Attributes/                     # [Optimization], [CustomizeSetting],
│   │   │                                   #   [OptimizationCategory], [CustomizeCategory]
│   │   ├── Conditions/                     # Compatibility condition system (see "The Condition System")
│   │   │   ├── BuiltIn/                    # Ready-made conditions (Windows version, GPU/CPU brand,
│   │   │   │                               #   min RAM, registry key / service existence, ...)
│   │   │   ├── ICondition.cs               # Condition contract
│   │   │   ├── ConditionBase.cs            # Shared helpers (e.g. OS build parsing)
│   │   │   ├── ConditionResult.cs          # Available / Unsupported / Error outcome
│   │   │   ├── ConditionState.cs           # Outcome enum
│   │   │   ├── ConditionValidation.cs      # Discovery-time metadata validation
│   │   │   └── WindowsBuilds.cs            # OS build number constants
│   │   ├── Configuration/                  # AppSettings model
│   │   ├── Exceptions/                     # StepExecutionException
│   │   ├── Execution/                      # OpCall, OpResult, ChangeSet — explicit call context
│   │   ├── Customize/                      # Customize settings
│   │   │   ├── Categories/                 # Category classes with nested setting classes
│   │   │   └── Models/                     # BaseCustomizeSetting, RegistryToggle, RegistryBinding,
│   │   │                                   #   CustomizeRefreshScope, SettingOption,
│   │   │                                   #   CustomizeControlType, RecommendationState, ...
│   │   ├── Optimizations/                  # Optimizations
│   │   │   ├── Categories/                 # Category classes with nested optimization classes
│   │   │   └── Models/                     # BaseOptimization, ApplyResult, OptimizationContext,
│   │   │       ├── Bloatware/              # AppXPackage model for preinstalled apps
│   │   │       ├── Cleanup/                # CleanupItem for disk cleanup
│   │   │       ├── ScheduledTask/          # ScheduledTaskModel
│   │   │       ├── Services/               # RegistryItem, ServiceItem, ShellResult, ServiceStartupType
│   │   │       └── StartupManager/         # StartupApp, StartupTask models
│   │   ├── Revert/                         # RevertData, RevertResult
│   │   │   └── Steps/                      # Typed undo steps (see Revert System)
│   │   └── UI/                             # Enums & helpers: OptimizationRisk, OptimizationTags,
│   │                                       #   OptimizationCategoryOrder, CustomizeOrder,
│   │                                       #   LanguageOption, SupportedLanguages,
│   │                                       #   OptimizationState, RiskVisual, ProcessingProgress, ...
│   │
│   ├── Common/                             # Shared helpers, extensions, converters
│   │   ├── Converters/                     # MBToGBConverter, ThemeToGitHubIconConverter, ...
│   │   ├── Extensions/                     # StringExtensions, page-registry extensions,
│   │   │                                   #   LanguageExtensions
│   │   └── Helpers/                        # Shared.cs, ReflectionHelper.cs, SystemRefreshService.cs,
│   │                                       #   EmbeddedResourceHelper.cs, UiThread.cs,
│   │                                       #   GitHubSourceHelper.cs, ThemeResource.cs, ...
│   │
│   ├── Services/                           # Business logic layer
│   │   ├── Conditions/                     # ConditionEvaluator (static evaluation entry point)
│   │   ├── Configuration/                  # ConfigManager, Loc
│   │   ├── Customize/                      # CustomizeRegistry (reflection-based discovery)
│   │   ├── History/                        # ChangeRecordStore
│   │   ├── Optimization/                   # OptimizationRegistry, OptimizationService, OperationRunner
│   │   ├── Revert/                         # RevertManager (revert JSON files)
│   │   ├── System/                         # RegistryWatcher, SystemInfoService, PowerPlanService,
│   │   │   │                               #   StreamService, UpdaterService, CrossPageEventBus
│   │   │   └── Primitives/                 # RegistryService, ScheduledTaskService, ServiceProcessService,
│   │   │                                   #   ShellService, ProcessRunner, PowerPlanChanges, ...
│   │   └── UI/                             # BloatwareService, DiskCleanupService, StartupManagerService
│   │
│   ├── UI/                                 # WPF pages, ViewModels, controls, styles
│   │   ├── Behaviors/                      # SmoothScrollBehavior
│   │   ├── Controls/                       # FilledNavigationViewItem, EmptyBadge
│   │   ├── Dialogs/                        # ProcessingDialog, OptimizationDetailsDialog,
│   │   │                                   #   OptimizationResultDialog, RestorePointDialog, LegalDialog (+ ViewModel),
│   │   │                                   #   BloatwareConfirmationDialog, ScheduledTask dialogs, ...
│   │   ├── Pages/                          # Dashboard, Optimize, Customize, Settings, Bloatware,
│   │   │   ├── Customize/                  # CustomizePage + Categories/ (auto-registered pages)
│   │   │   ├── Optimize/                   # OptimizePage + Categories/ (auto-registered pages)
│   │   │   ├── DiskCleanupPage
│   │   │   ├── StartupManagerPage
│   │   │   └── ScheduledTasksPage
│   │   ├── Styles/                         # FluentDesign.xaml, NavigationViewOverride.xaml, Converters.xaml
│   │   ├── ViewModels/                     # Page, dialog and window ViewModels
│   │   │   ├── Dialogs/                    # LegalDialogViewModel (transient, runtime language/theme)
│   │   │   ├── Pages/                      # DashboardViewModel, SettingsViewModel, ...
│   │   └── Windows/                        # MainWindow
│   │
│   └── Resources/                          # Images, embedded assets, localization
│       ├── Embedded/                       # Icons/ and PowerPlans/ (optimizerDuck.pow)
│       ├── Images/                         # Duck.png, GitHub logos, Discord logo
│       └── Languages/                      # Translations.resx (default) + locale variants
│
├── optimizerDuck.Test/                     # xUnit v3 app tests
└── upstream/wpfui/src/                     # Wpf.Ui, Wpf.Ui.Abstractions, Wpf.Ui.DependencyInjection
```

> **Don't rely on the tree above as a hard reference.** It's a map, not a specification — folders and files evolve. When in doubt, look at the actual folders. See the [Project Structure](#project-structure) note at the end of this section.

### Key Design Decisions

| Decision | Rationale |
|---|---|
| **Reflection-based discovery** | No DI registration arrays to update. `ReflectionHelper.FindImplementationsInLoadedAssemblies<T>()` scans `optimizerDuck.*` assemblies. New optimizations/settings are auto-discovered. |
| **Provider services** | Call the static `RegistryService`, `ScheduledTaskService`, and `ServiceProcessService` with the current `OpCall`. DI provides `context.Shell` and `context.PowerPlans`. Use `PowerPlanChanges` to record power plan mutations. |
| **File-based revert tracking** | `%LocalAppData%\optimizerDuck\Revert\{id}.json` holds saved undo steps. Live probes check whether Windows still matches the requested settings. |
| **Condition system (fail-open)** | Optimizations and settings can declare compatibility conditions. Evaluation failures never hide an item — see [The Condition System](#the-condition-system). |
| **Integration-style tests** | Real filesystem, real registry (under `HKCU\Software\TestOptimizerDuck*`), real process execution. No mocking libraries — hand-written test doubles only. |
| **Async service methods** | Await provider tasks. Keep blocking Windows calls off the UI thread, even when the method returns a `Task`. |
| **Static WMI helper** | `WmiHelper.Initialize()` registers `ProcessExit` cleanup for cached WMI scopes. |
| **Pending changes tracking** | `App.HasPendingChanges` controls the restart prompt on close. Both apply and revert can set it when they change the system. |

### Project Structure

[optimizerDuck.slnx](optimizerDuck.slnx) includes the app, its tests, and three projects from the [controls submodule](upstream/README.md). Keep app changes in `optimizerDuck/` and app tests in `optimizerDuck.Test/`.

When moving a file, check resource and project references in [optimizerDuck.csproj](optimizerDuck/optimizerDuck.csproj). [App.xaml.cs](optimizerDuck/App.xaml.cs) builds the host and calls `AddOptimizerApplication` in [ApplicationServiceCollectionExtensions.cs](optimizerDuck/ApplicationServiceCollectionExtensions.cs).

---

# Ways to Contribute

| Contribution Type | Description | Where to Start |
|---|---|---|
| **New Optimizations** | Registry tweaks, service changes, system tweaks | `Domain/Optimizations/Categories/*.cs` |
| **New Customize Settings** | UI toggles for Windows settings (Game Mode, Mouse Acceleration, Taskbar, etc.) | `Domain/Customize/Categories/*.cs` |
| **New Conditions** | Compatibility gates for optimizations/settings (Windows version, hardware, ...) | `Domain/Conditions/` |
| **New App Features** | New pages, tools, or functionality | Open an issue first |
| **Bug Fixes** | Crash fixes, logic errors, UI issues | Anywhere |
| **Translations** | New languages or fixing existing translations | `Resources/Languages/Translations.*.resx` |
| **Documentation** | README, CONTRIBUTING, etc. | `*.md` files |
| **Testing** | Adding/reviewing tests for existing or new optimizations | `optimizerDuck.Test/` |

---

# Creating an Optimization

### How Discovery Works

At startup, `OptimizationRegistry.EnsurePreloadedAsync()` starts discovery on a background thread:

1. `ReflectionHelper.FindImplementationsInLoadedAssemblies<IOptimizationCategory>()` finds every category class.
2. For each category it scans **nested public classes** implementing `IOptimization`.
3. Each optimization is instantiated, `OwnerType` is assigned, and its `[Optimization]` metadata (including any `Condition`) is validated — malformed or duplicated `Id` GUIDs fail fast here with the offending class named.
4. `OptimizationService.UpdateOptimizationStateAsync` checks for backups during discovery. A later refresh with a system snapshot checks the live settings.
5. The Optimize page uses the same call before binding. If discovery is already underway, it waits for that run.

Add a public nested class with an `[Optimization]` attribute to the appropriate category. Discovery handles registration.

### Optimization Categories

Categories live in `Domain/Optimizations/Categories/`, one file per category. The exact set changes over time — look at that folder for the authoritative list. As of writing, categories include:

| File | Focus |
|---|---|
| `Performance.cs` | RAM tuning, process priority, keyboard latency, multimedia scheduler, accessibility hotkeys |
| `SecurityAndPrivacy.cs` | Telemetry, error reporting, advertising ID, location, activity history, delivery optimization |
| `Gpu.cs` | AMD/NVIDIA/Intel registry tweaks, power states, clock gating, ASPM, async flips |
| `PowerManagement.cs` | Hibernation, Fast Startup, USB root hub power saving, and power plan installation |
| `BloatwareAndServices.cs` | OEM preinstalled app blocking, Windows service startup type optimization |
| `UserExperience.cs` | Menu delays, visual effects, Start menu web search, File Explorer search suggestions |
| `AI.cs` | Recall, Click To Do, Copilot, AI Fabric startup, Edge, Paint, and Notepad |

Each category class carries a `[OptimizationCategory(typeof(SomePage))]` attribute that links it to its UI page.

### Step-by-Step: Add to an Existing Category

1. Start with [`Performance.ProcessPriority`](optimizerDuck/Domain/Optimizations/Categories/Performance.cs). Give the new class its own [GUID](#how-do-i-generate-a-guid), risk rating, and tags. Keep existing IDs stable because they identify saved backups.
2. For fixed targets, derive from [`DeclarativeOptimization`](optimizerDuck/Domain/Optimizations/Models/DeclarativeOptimization.cs). Declare `RegistryItems`, `DeleteRegistryValues`, `Services`, or `ScheduledTasks`. The base class uses those targets to apply changes and check live state.
3. For custom logic, derive from `BaseOptimization` and implement `ApplyAsync` and `IsSystemAtTargetAsync`. Use the same targets and options for both. Return `null` from the probe if you cannot verify the result. See [`PowerManagement.DisableHibernateAndFastStartup`](optimizerDuck/Domain/Optimizations/Categories/PowerManagement.cs) for a configurable example.
4. Override `Metadata` with the expected impacts and at least one titled HTTPS source. Set `RequiresRestart` when needed. Add the [localization keys](#localization-keys), including a trade-off for `Moderate`, `Risky`, or any impact with direction `TradeOff`.
5. Cover the supported Windows builds, a repeated apply, failures, and undo. Run [OptimizationValidationTests](optimizerDuck.Test/Services/OptimizationValidationTests.cs) to check IDs, metadata, and user-facing text.

### Key Rules

| Rule | Detail |
|---|---|
| **Use the base class** | `BaseOptimization` resolves `Name`, `ShortDescription`, `RiskVisual`, and `TagDisplays`. `OptimizationContext` supplies `Shell` and `PowerPlans`. |
| **`OwnerType` is assigned automatically** | Discovery sets it — don't set it yourself. |
| **Pass `context` as the `OpCall`** | Registry and service writes take the call first, as in `RegistryService.Write(context, item)` or `RegistryService.Write(context, item1, item2)`. |
| **Return `context.Changes.ToApplyResult()`** | This summarizes the provider work. `OperationRunner` decides the final status after it tries to save undo data. |
| **Report progress** | Use `progress.Report(new ProcessingProgress { ... })` to update the UI dialog. |
| **Don't catch all exceptions** | `OperationRunner` handles exceptions and tries to save the undo steps recorded before the failure. |
| **Use the provider's undo steps** | Providers record outcomes in `context.Changes`. Use `PowerPlanChanges` to record power plan operations. |
| **Use `context.Logger`** | The optimization context provides a logger for important diagnostic info. |
| **Use `context.Snapshot`** | `OptimizationContext.Snapshot` (a `SystemInfo`) gives system info: memory, GPU, CPU, Windows, firmware, security, power, storage. Use it for conditional logic. |
| **Use `context.StreamService`** | Use the shared downloader for remote resources. The built-in power plan ships with the app. |
| **Declare a `Condition` if needed** | See [The Condition System](#the-condition-system) for build and hardware checks. |

### Available Service Providers

The Windows providers live in [Services/System/Primitives](optimizerDuck/Services/System/Primitives). Access the shared `ShellService` through `OptimizationContext.Shell`.
Use the same `OpCall` throughout a run so provider outcomes and undo steps reach `context.Changes`.

| Service | Key Methods | Why It's Used |
|---|---|---|
| **`RegistryService`** (static) | `Write()`, `ReadValue()`, `Read<T>()`, `DeleteValue()`, `CreateSubKey()`, `DeleteSubKeyTree()`, `KeyExists()`, `CleanupEmptyKeys()` | Read and modify registry keys and values. Writes record the previous state for undo. |
| **`ServiceProcessService`** (static) | `GetStartupType()`, `ChangeServiceStartupTypeAsync()` | Query or change the startup type of a Windows service. |
| **`context.Shell`** (`ShellService`) | `CMDAsync()`, `PowerShellAsync()` (record a change), `QueryCMDAsync()`, `QueryPowerShellAsync()` (read-only) | Run CMD or PowerShell commands. Prefer the async variants. Pass a `revertCommand` string, or an `IRevertStep`, for undo. See `ShellPolicy` for non-standard exit codes. |
| **`ScheduledTaskService`** (static) | `DisableTask()`, `EnableTask()`, `GetTaskEnabledState()`, `DeleteTask()`, `GetAllTasks()`, `RegisterTask()`, `RunTask()`, `StopTask()` | Manage Windows Scheduled Tasks. |
| **`PowerPlanService`** and **`PowerPlanChanges`** | `GetActiveSchemeId()`, `ListSchemes()`, `SetActiveScheme()`, `SetSetting()`, `ImportSchemeAsync()`, `InstallSchemeAsync()` | Read through `context.PowerPlans`. Use `PowerPlanChanges` to record mutations. `InstallAsync` records installation as a single undo step. |

Use `RegistryService.Write(context, item1, item2)` for a batch. Check the `OpResult` from a single write when a later step depends on it.

For state checks, use `RegistryService.ReadValue(item)` to distinguish `Present`, `Missing`, and `Error`. Use `Read<T>()` only when the default value is acceptable for a missing value, a failed read, or a conversion error.

```csharp
RegistryService.Write(context,
    new RegistryItem(@"HKLM\...", "Value1", 1),
    new RegistryItem(@"HKLM\...", "Value2", 0)
);
RegistryService.DeleteValue(context, new RegistryItem(@"HKCU\...", "OldValue"));

await ServiceProcessService.ChangeServiceStartupTypeAsync(
    context,
    [new ServiceItem("DiagTrack", ServiceStartupType.Disabled),
     new ServiceItem("dmwappushservice", ServiceStartupType.Disabled)]);

var result = await context.Shell.CMDAsync(command, context, revertCommand, ct: context.CancellationToken);
if (!result.Ok)
{
    context.Logger.LogError("Command failed: {Error}", result.Error);
    return context.Changes.ToApplyResult();
}

var usbStates = await context.Shell.QueryPowerShellAsync(
    "Get-CimInstance -Namespace root\\wmi -ClassName MSPower_DeviceEnable",
    context.Logger,
    ct: context.CancellationToken);
```

### Registry targets for GPUs

[`GpuRegistryOptimization`](optimizerDuck/Domain/Optimizations/Categories/Gpu.cs) filters adapters by vendor. It passes each adapter's `PnpDeviceId` to `Gpu.TryResolveClassKeyPath`, which validates the device's `Driver` value. Guessing a registry index can apply a tweak to the wrong adapter.

The live probe and apply path both use `CreateItems(path)`. When an adapter's key cannot be resolved, the probe returns `null`. Apply logs a warning and skips that adapter.

A provider records a failed step in `context.Changes` and returns an `OpResult` with the error.
Check `result.Ok` when you need to branch. Finish with `context.Changes.ToApplyResult()`.
A provider can supply a `Retry` callback when the step is safe to repeat. Use the fresh `OpCall`
passed to the callback so the retry records its own changes.

### Handling Asynchronous Operations

For synchronous registry writes, return `Task.FromResult(context.Changes.ToApplyResult())` after the provider finishes. Await providers that return tasks and pass `context.CancellationToken` where the overload accepts it.

The [single-service overload](optimizerDuck/Services/System/Primitives/ServiceProcessService.cs) calls the Service Control Manager synchronously before returning a completed task. The batch overload checks for cancellation between services.

### The Execution Model

[OptimizationService](optimizerDuck/Services/Optimization/OptimizationService.cs) submits an `OperationRequest` to [OperationRunner](optimizerDuck/Services/Optimization/OperationRunner.cs). Providers record outcomes in `context.Changes`. The runner tries to save eligible undo steps before reporting the result.

| Provider | Records | Notes |
|---|---|---|
| `RegistryService` (static) | `RegistryRevertStep` | `Write` / `DeleteValue` / `CreateSubKey` / `DeleteSubKeyTree` |
| `ServiceProcessService` (static) | `ServiceRevertStep` | A denied startup type query records a failure. If Windows denies the write before the startup type changes, the provider records `Refused`. If Windows rejects the delayed-start flag after the write, the failed step keeps the previous startup type for undo. |
| `ScheduledTaskService` (static) | `ScheduledTaskRevertStep` | Enable and disable can record undo. Run, stop, register, and delete are irreversible. |
| `context.Shell` (`ShellService`) | `ShellRevertStep` | pass a `revertCommand` with `CMDAsync`/`PowerShellAsync` |

Rules:

- Record each step failure in `call.Changes` and return a failed `OpResult`. Avoid throwing for the same failure.
- Let `OperationRunner` handle persistence and `OptimizationService` handle retries. Keep `RevertManager` calls out of optimizations.

### Create a New Category

Only if your optimizations don't fit any existing category. Avoid hyper-specific categories.

1. Create `Domain/Optimizations/Categories/YourCategory.cs`.
2. Derive from `OptimizationCategoryBase` or implement `IOptimizationCategory`.
3. Apply `[OptimizationCategory(typeof(YourPage))]` — you'll also need a XAML page (see [Building New Features](#building-new-features)).
4. Add a member to the `OptimizationCategoryOrder` enum in `Domain/UI/OptimizationCategoryOrder.cs` so the category sorts correctly.
5. `AddAllOptimizationPages()` in `ApplicationServiceCollectionExtensions.cs` registers category pages automatically.

### Create an Optimization Helper Base Class

Use an abstract base class when several optimizations share the same apply and probe logic. In [Gpu.cs](optimizerDuck/Domain/Optimizations/Categories/Gpu.cs), each subclass supplies its `Vendor`, `Metadata`, and `CreateItems` implementation. `GpuRegistryOptimization` handles adapter lookup and registry access.

### Skip Semantics and the Record of an Apply

A provider reads the current state before a repeated mutation, and records the step with the
right kind. An item must not decide that a step is unnecessary, because a step skipped at the
item level never appears in the record of the run:

| Situation | Kind | Revert entry |
|---|---|---|
| The provider made a reversible change | `Change` | attach the previous state, even if a later write fails |
| The machine already matched | `Skip` | none |
| Nothing on this machine to act on | `NotApplicable` | none |
| Windows refused the change | `Refused` | none |
| Modified with no way back | `Irreversible` | none |

End `ApplyAsync` with `return context.Changes.ToApplyResult();`. A run with only skips, refusals,
or missing targets returns `NothingToDo`. A failure with no changes returns `Failed`.
The app tries to save a report in `%LocalAppData%\optimizerDuck\History\{id}.json` for
**Details and history**. That report can't restore settings or verify their current state.

### Localization Keys

Add the following keys to the English resources and every translation. Add progress and error keys only for messages you use.

```
Optimizer.{CategoryName}.{OptimizationKey}.Name
Optimizer.{CategoryName}.{OptimizationKey}.ShortDescription
Optimizer.{CategoryName}.{OptimizationKey}.TradeOff
Optimizer.{CategoryName}.{OptimizationKey}.Progress.{CustomKey}
Optimizer.{CategoryName}.{OptimizationKey}.Error.{CustomKey}
```

`CategoryName` is the category class name. `OptimizationKey` is the nested class name. For `Performance.ProcessPriority`, the description key is `Optimizer.Performance.ProcessPriority.ShortDescription`. Include `.TradeOff` for `Moderate`, `Risky`, or any impact marked `TradeOff`.

---

# Creating a Customize Setting

Customize settings use switches, dropdowns, or other editors to change Windows settings. Their definitions live in `Domain/Customize/Categories/`.

### Customize Categories

[CustomizeRegistry](optimizerDuck/Services/Customize/CustomizeRegistry.cs) groups the settings into six pages. The Taskbar and File Explorer settings remain nested in `Preferences.cs` because their history IDs include the declaring type. The `Taskbar` and `Explorer` sections determine which page displays each setting.

| File | Focus |
|---|---|
| `Desktop.cs` | Desktop icons (This PC, Recycle Bin, Network, User Files, Control Panel), global show/hide icons, shortcut arrow visibility |
| `Preferences.cs` | Personalization settings and the nested definitions for Taskbar and File Explorer |
| `TaskbarSettings.cs` | Taskbar page for alignment, button grouping, widgets, Task View, search, and the clock |
| `FileExplorerSettings.cs` | File Explorer page for file extensions, hidden files, compact view, and the context menu |
| `Gaming.cs` | Game Mode, Game Bar, background recording, mouse acceleration, fullscreen optimizations, GPU scheduling |
| `SystemFeatures.cs` | Num Lock on boot, Developer Mode, long paths, battery percentage |

Each category class carries a `[CustomizeCategory(PageType = typeof(SomePage))]` attribute linking it to its UI page.

### Step-by-Step: Simple Registry Toggle

See [`Preferences.TaskbarTaskViewButton`](optimizerDuck/Domain/Customize/Categories/Preferences.cs) for a switch that controls a single registry value.

1. Add a public nested class that derives from `BaseCustomizeSetting`. Set `Section` and `Icon` on `[CustomizeSetting]`. Include a condition when the feature depends on the Windows build.
2. Define `RegistryToggles` with the value path, name, type, and on and off values. In this example, a missing `ShowTaskViewButton` value means the button is visible.
3. Choose the [refresh scope](#the-refresh-scope-system) Windows needs after the change. This example uses `CustomizeRefreshScope.TaskbarSettings`.

### RegistryToggle Properties

| Property | Type | Default | Description |
|---|---|---|---|
| `Path` | `string` | required | Full registry key path (e.g., `@"HKCU\Software\..."`) |
| `Name` | `string` | required | Registry value name |
| `OnValues` | `IReadOnlyList<object?>` | `[1]` | Values that count as on. Include `null` if a missing value means on. |
| `OffValues` | `IReadOnlyList<object?>` | `[0]` | Values that count as off. Include `null` if a missing value means off. |
| `DefaultValue` | `object?` | `0` | Value to compare when the registry value is missing and neither list includes `null`. |
| `IsOptional` | `bool` | `false` | Exclude this toggle from the state check if any required toggles exist. |
| `ValueKind` | `RegistryValueKind` | `DWord` | Registry value type (DWord, String, etc.). |

`BaseCustomizeSetting.GetStateAsync()` returns `true` when every required toggle is on. If all toggles are optional, it checks them all. An empty list returns `false`. An unreadable value causes a read error. On write, `RegistryToggle.SetState` uses the first value in the target list. A leading `null` deletes the registry value.

### Control Types

| Type | Rendered As | Used For |
|---|---|---|
| `Toggle` | On/off switch | Most settings (default) |
| `Dropdown` | ComboBox | Search box mode or taskbar alignment |
| `Option` | Horizontal ListBox | Mutually exclusive choices |
| `NumberInt` | NumberBox | Whole numbers |
| `NumberFloat` | NumberBox | Decimal values |
| `String` | Text input | Free-form text |

Override `ControlType` to select an [editor](optimizerDuck/UI/Pages/Customize/Categories/SettingEditors.xaml). The base class handles toggles and dropdown bindings. Other editors need their own value and apply logic.

```csharp
public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;
```

### Dropdown with Options

See [`Preferences.TaskbarAlignment`](optimizerDuck/Domain/Customize/Categories/Preferences.cs) for a Windows 11 dropdown. It uses the `Option()` helper to bind **Center** and **Left** to `TaskbarAl`. The `matchMissingAsDefault: true` argument selects **Center** when the value is missing. Option labels use `Customize.{Category}.{Feature}.Options.{key}`.

For options that touch **multiple** registry values, pass explicit bindings:

```csharp
protected override IReadOnlyList<SettingOption>? GetOptions() =>
[
    Option("On", 1,
        new RegistryBinding(@"HKCU\...\Key1", "ValueA", 1),
        new RegistryBinding(@"HKCU\...\Key2", "ValueB", "enabled", RegistryValueKind.String)),
    Option("Off", 0,
        new RegistryBinding(@"HKCU\...\Key1", "ValueA", 0),
        new RegistryBinding(@"HKCU\...\Key2", "ValueB", "disabled", RegistryValueKind.String)),
];
```

A selection matches when all of its bindings match. If none match, the dropdown can show **Custom**, **Not set**, or **Unknown** for an unrecognized, missing, or unreadable value. These fallback entries have no bindings to write.

### Dynamic Options (Platform-Aware)

[`SearchBoxTaskbarMode`](optimizerDuck/Domain/Customize/Categories/Preferences.cs) uses different option values on Windows 10 and Windows 11.

```csharp
protected override IReadOnlyList<SettingOption>? GetOptions()
{
    if (Shared.IsWindows11OrGreater)
        return
        [
            Option("Hidden", RegPath, RegName, 0),
            Option("Icon", RegPath, RegName, 1),
            Option("IconAndLabel", RegPath, RegName, 2),
            Option("SearchBox", RegPath, RegName, 3),
        ];
    return
    [
        Option("Hidden", RegPath, RegName, 0),
        Option("Icon", RegPath, RegName, 1),
        Option("SearchBox", RegPath, RegName, 2),
    ];
}
```

### Custom Logic (Override GetStateAsync / ApplyAsync)

[MouseAcceleration](optimizerDuck/Domain/Customize/Categories/Gaming.cs) reads `MouseSpeed` to determine the switch state. It writes `MouseSpeed` and both thresholds in one `RegistryService.Write(call, ...)` batch.

When overriding `ApplyAsync(object? value, OpCall call)`, return the provider's `OpResult`. Call `await ExecutePostActionAsync()` when `NeedsPostAction && call.Changes.HasConfirmedMutation`. An earlier write can still need a refresh if a later one fails.

### State Detection with Retry

After a write, `CustomizeItemViewModel` calls `GetStateWithRetryAsync()` to read the boolean state up to three times, 80 ms apart. It stops when two consecutive reads agree. Otherwise, the last attempt decides. If that read fails, the UI leaves the setting unavailable until it can read it again. The view model reads the dropdown selection separately.

### Custom Logic with Non-Registry Dependencies

[ShortcutArrow](optimizerDuck/Domain/Customize/Categories/Desktop.cs) checks the existing overlay before changing it. It verifies the embedded icon, writes only if the value is missing, and deletes an override only if it still matches the value it read. Check the result against Windows after the write.

### The Recommendation System

You can recommend a state for a Customize setting.

Set `Recommendation` on `[CustomizeSetting]`. For example, `TaskbarWidgets` uses `RecommendationState.Off`.

- `On` recommends turning the setting on.
- `Off` recommends turning it off.
- `Depends` leaves the choice to the user or hardware configuration.
- `Experimental` warns about unexpected behavior.
- `None` is the default and shows no recommendation.

Add a localized reason under `Customize.{Category}.{Feature}.Recommendation.Reason` when needed.

### What to Override per Pattern

| Scenario | Override |
|---|---|
| Simple registry toggle | `RegistryToggles` + `RefreshScope` |
| Multiple registry toggles (e.g., Game Mode: 2 values) | `RegistryToggles` (list them all) |
| Dropdown / options | `ControlType` → `Dropdown` + `GetOptions()` with `Option(...)` bindings |
| Multi-value logic (e.g., mouse accel: 3 registry values) | `GetStateAsync()` + `ApplyAsync()` + `GetWatchedRegistryPaths()` |
| Setting with no registry interaction | `GetStateAsync()` + `ApplyAsync()` (full custom) |
| Custom refresh behavior | `RefreshScope` (flags only) or `ExecutePostActionAsync()` (full override) |
| State detection with convergence | `GetStateWithRetryAsync()` (built-in — don't override) |
| Dynamic options per Windows version | Override `GetOptions()` with conditional logic |
| Embedded resource extraction | `EmbeddedResourceHelper.TryExtract()` in custom `ApplyAsync` |
| Compatibility gate | `Condition = typeof(...)` on the `[CustomizeSetting]` attribute |

### Create a New Category

1. Create `Domain/Customize/Categories/YourCategory.cs`.
2. Implement `ICustomizeCategory` with `[CustomizeCategory(PageType = typeof(YourPage))]`.
3. Add a member to the `CustomizeOrder` enum in `Domain/UI/CustomizeOrder.cs`.
4. Create the XAML page (a new class in `UI/Pages/Customize/Categories/`).
5. `AddAllCustomizeCategoryPages()` in `ApplicationServiceCollectionExtensions.cs` registers category pages automatically.

### Localization Keys for Customize Settings

```
Customize.{CategoryName}.{SettingKey}.Name
Customize.{CategoryName}.{SettingKey}.Description
Customize.{CategoryName}.{SettingKey}.Options.{OptionKey}    (if using SettingOption)
Customize.{CategoryName}.{SettingKey}.Recommendation.Reason   (if Recommendation != None)
Customize.{CategoryName}.Section.{SectionName}                (for section headers)
```

---

# The Condition System

Conditions let you gate an optimization or customize setting behind a compatibility check, so the UI can tell the user "this isn't supported on your system" instead of applying something that won't work.

### Core Concepts

Conditions live in `Domain/Conditions/` and are evaluated by the static `ConditionEvaluator` in `Services/Conditions/`.

| Piece | Purpose |
|---|---|
| `ICondition` | The contract: `ConditionResult Evaluate(SystemInfo snapshot)`. Implementations need a public parameterless constructor (they're instantiated via reflection). |
| `ConditionBase` | Optional base class with shared helpers (e.g., `TryGetOsBuild` for reading the typed OS build number). |
| `ConditionResult` | Outcome: `Available`, `Unsupported(title, description)`, or `Error()`. Localized text is resolved lazily via providers. |
| `ConditionState` | `Available`, `Unsupported`, `Error`. |
| `ConditionValidation` | Validates `Condition = typeof(...)` metadata at discovery time so misconfigurations fail fast at startup. |
| `WindowsBuilds` | OS build-number constants (e.g. `Windows11`, `Windows11_24H2`). |

Only `Unsupported` blocks a setting. `Error` leaves it available. `ConditionEvaluator` skips evaluation for an unpopulated snapshot. On **Optimize**, applied items and items with backups stay accessible for undo. On **Customize**, an unsupported setting blocks edits.

### Declaring a Condition

Set `Condition` on `[Optimization]` or `[CustomizeSetting]`. For example, [`DisableRecall`](optimizerDuck/Domain/Optimizations/Categories/AI.cs) uses `RecallInstalledCondition`. [`TaskbarWidgets`](optimizerDuck/Domain/Customize/Categories/Preferences.cs) uses `Windows11Condition`.

### Built-In Conditions

Ready-made conditions live in `Domain/Conditions/BuiltIn/` — check that folder for the full, up-to-date list. Examples include:

| Condition | Matches |
|---|---|
| `Windows10Condition` / `Windows11Condition` | OS version by build number |
| `Windows11_24H2OrGreaterCondition` | Windows 11 24H2 (build 26100) or later |
| `CpuBrandCondition` / `GpuBrandCondition` | CPU/GPU vendor (Intel, AMD, NVIDIA) |
| `MinimumRamCondition` (base) / `SixteenGbRamCondition` | Minimum installed RAM |
| `RegistryKeyExistsCondition` | A registry key exists |
| `ServiceExistsCondition` | A Windows service exists |
| `RecallInstalledCondition` | Windows Recall is present |

### Writing a Custom Condition

```csharp
public sealed class MyCondition : ConditionBase
{
    public override ConditionResult Evaluate(SystemInfo snapshot)
    {
        // ConditionBase.TryGetOsBuild reads the typed build number
        if (TryGetOsBuild(snapshot, out var build) && build >= 22000)
            return ConditionResult.Available;

        return ConditionResult.Unsupported(
            () => Loc.Instance["Condition.MyCondition.Title"],
            () => Loc.Instance["Condition.MyCondition.Description"]);
    }
}
```

Guidelines:

- **Return `Available`** when the system passes; **`Unsupported(title, description)`** when it doesn't.
- Use `ConditionResult.Error()` (or throw — `ConditionEvaluator` catches and maps to `Error`) for unexpected failures. Errors don't block.
- Put user-facing text behind localization providers (`() => Loc.Instance[...]`) so the current culture wins at read time.
- Give the class a **public parameterless constructor** (add none, or an explicit empty one).

### How It's Evaluated

1. Discovery calls `ConditionValidation.Validate(...)` to confirm the declared type implements `ICondition` and is constructible.
2. The UI calls `ConditionEvaluator.Evaluate(conditionType, snapshot, logger)`, which caches condition instances and never throws.
3. The UI uses the result to decide whether to block edits. Keep the [undo path](#revert-system) available when an optimization has a backup.

---

# The Refresh Scope System

When a customize setting changes state, different Windows surfaces need different refresh strategies. The `CustomizeRefreshScope` `[Flags]` enum controls this granularly.

### Available Flags

| Member | Value | Effect | P/Invoke |
|---|---|---|---|
| `None` | `0` | No refresh | — |
| `Settings` | `1 << 0` | Broadcast `WM_SETTINGCHANGE` so apps re-read registry | `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE)` |
| `Associations` | `1 << 1` | Notify shell that file associations or icon cache changed | `SHChangeNotify(SHCNE_ASSOCCHANGED)` |
| `Desktop` | `1 << 2` | Force desktop icon list (`SysListView32`) to repaint | `LVM_REFRESH` + `LVM_UPDATE` |
| `Taskbar` | `1 << 3` | Broadcast taskbar-targeted `WM_SETTINGCHANGE` ("TraySettings") | `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, "TraySettings")` |
| `PolicyUpdate` | `1 << 4` | Push `SystemParametersInfo` with `SPIF_SENDCHANGE` for per-user params | `SystemParametersInfo` |
| `Theme` | `1 << 5` | Broadcast `WM_THEMECHANGED` for theme/visual tweaks | `SendMessageTimeout(HWND_BROADCAST, WM_THEMECHANGED)` |
| `DesktopIconCache` | `1 << 6` | Read `HideIcons` and toggle desktop icons only if the current visibility differs | `SendMessageTimeout` with `WM_COMMAND 0x7402` |

### Named Composites

| Name | Composition | Use Case |
|---|---|---|
| `Default` | `Settings \| Associations` | General explorer-level settings |
| `DesktopIcons` | `Settings \| Desktop` | Show/hide individual desktop icons (This PC, Recycle Bin) |
| `HideDesktopIcons` | `Settings \| DesktopIconCache` | Global "Hide all desktop icons" toggle |
| `TaskbarSettings` | `Settings \| Taskbar` | Taskbar alignment, widgets, task view, end task |
| `ExplorerView` | `Settings \| Associations \| PolicyUpdate` | File extensions, hidden files, compact view |

### How Refresh Flows

1. `BaseCustomizeSetting.ApplyAsync(value, call)` applies the toggles or the selected option's bindings.
2. When `NeedsPostAction && call.Changes.HasConfirmedMutation`, it awaits `ExecutePostActionAsync()`. An earlier write may need a refresh even if a later write failed.
3. The default implementation runs the matching [SystemRefreshService](optimizerDuck/Common/Helpers/SystemRefreshService.cs) calls on a worker thread.

If your override bypasses the base implementation, use the same check before you call `await ExecutePostActionAsync()`.

# Building New Features

For a new page or tool, open an issue with the use case and proposed design. After maintainer feedback, follow the example in [StartupManagerPage](optimizerDuck/UI/Pages/StartupManagerPage.xaml).

1. Put Windows operations in the appropriate service under `Services/UI/` or `Services/System/`. Route changes through `OperationRunner`.
2. Add a view model under `UI/ViewModels/Pages/`. The [ViewModel](optimizerDuck/UI/ViewModels/ViewModel.cs) base class derives from `LocalizedObject` and implements `INavigationAware`.
3. Add a XAML page and code-behind under `UI/Pages/`. Use constructor injection for its view model.

### DI Registration Pattern

Register the page and its view model as singletons in [`AddOptimizerApplication`](optimizerDuck/ApplicationServiceCollectionExtensions.cs). WPF UI provides `INavigationService`. The category registration methods discover Optimize and Customize pages automatically.

For a top-level tool, add a navigation item in [`MainWindow.xaml`](optimizerDuck/UI/Windows/MainWindow.xaml) with `TargetPageType` set to the new page.

```csharp
services.AddSingleton<StartupManagerService>();
services.AddSingleton<StartupManagerViewModel>();
services.AddSingleton<StartupManagerPage>();

services.AddTransient<LegalDialogViewModel>();
services.AddTransient<optimizerDuck.UI.Dialogs.LegalDialog>();
```

[`MainWindow`](optimizerDuck/UI/Windows/MainWindow.xaml.cs) resolves a fresh legal dialog when it opens. Keep per-operation state, such as `ChangeSet`, out of DI.

### System Services Reference

| Service | Purpose |
|---|---|
| `SystemInfoService` | Provides the `SystemInfo` (Windows, CPU, memory, GPUs, firmware, security, power, storage) used by `OptimizationContext` and the condition system. |
| `StreamService` | Provides `TryDownloadAsync()` through `OptimizationContext.StreamService`. The built-in power plan comes from an embedded resource. |
| `UpdaterService` | Checks GitHub releases for updates. Shows update prompt on Dashboard. |
| `RegistryWatcher` | Monitors registry keys for external changes and notifies the UI to refresh. Implements `IRegistryWatcher`. |
| `BloatwareService` | Lists AppX packages and assigns `Safe`, `Caution`, or `Unknown`. Only the first two show a badge. |
| `DiskCleanupService` | Scans disks for cleanup opportunities (temp files, caches, logs). |
| `StartupManagerService` | Lists and manages startup applications and scheduled tasks. |
| `ConditionEvaluator` | Static entry point for evaluating compatibility conditions (see [The Condition System](#the-condition-system)). |

---

# Revert System

`OperationRunner` saves undo steps for optimizations in `%LocalAppData%\optimizerDuck\Revert\{optimizationId}.json`. Skipped and irreversible steps add no entries. Customize and tool actions disable this persistence.

### How It Works

1. `OptimizationService.ApplyAsync` submits a request with `RevertPersistence.Enabled`. The runner takes the lock for this ID and checks access to the backup and temporary file before calling the provider.
2. Providers record their work in `context.Changes`. Keep the undo step for a successful write even if the operation later fails.
3. The runner tries to save these steps through `RevertManager.SaveRevertDataAsync` before reporting the result. This includes partial work after an exception or cancellation. A save failure appears in the result and disables retries for that run.

### Change Recording

| Concept | Purpose |
|---|---|
| `OpCall` | Explicit per-operation context: `Changes`, `Logger`, `CancellationToken`. The `OptimizationContext` passed to `ApplyAsync` is one — pass it straight through. |
| `ChangeSet` | Thread-safe collector. Use `call.Changes.Add(name, description, ok, revert, error)` for a reversible step. |
| `OpResult` | Single-operation outcome (`Ok`, `Revert`, `Error`, `ErrorDetail`). Check `result.Ok`; log `result.Error`. |
| `context.Changes.ToApplyResult()` | Returns success for an empty set or any successful step. If every step failed, the result includes the first available error or a fallback. |

### Step Types

| Step Type | Records | Recorded by |
|---|---|---|
| **`RegistryRevertStep`** | Previous value or key state | `RegistryService.Write()`, `DeleteValue()`, `CreateSubKey()`, `DeleteSubKeyTree()` (with explicit `OpCall`) |
| **`ServiceRevertStep`** | Original service startup type | `ServiceProcessService.ChangeServiceStartupTypeAsync()` (with explicit `OpCall`) |
| **`ScheduledTaskRevertStep`** | Original task state (enabled/disabled) | `ScheduledTaskService.DisableTask()`, `EnableTask()` (with explicit `OpCall`) |
| **`ShellRevertStep`** | Shell command to reverse the change | `context.Shell.CMDAsync()`, `PowerShellAsync()` — pass a `revertCommand` parameter |
| **`UsbPowerRevertStep`** | Per-device USB power settings | `DisableUSBPowerSaving` |
| **`HibernationRevertStep`** | Whether the hibernation file existed | `DisableHibernateAndFastStartup` |
| **`PowerPlanRevertStep`** | Previous or installed power plan IDs | `PowerPlanChanges.Activate()` and `InstallAsync()` |
| **`PowerSettingRevertStep`** | Previous AC and DC values | `PowerPlanChanges.WriteSetting()` |

### Adding a Revert Command to Shell Calls

Pass a `revertCommand` to `CMDAsync` or `PowerShellAsync` only if it restores the previous state. `ShellRevertStep` checks the command's exit code. Use a typed step when you need to read the setting back.

### Revert Data Format

```json
{
  "SchemaVersion": 1,
  "OptimizationId": "7c949970-76ca-41cf-8465-f09213e696d4",
  "OptimizationName": "ExampleOptimization",
  "AppliedAt": "2026-06-02T12:00:00Z",
  "Steps": [
    null,
    {
      "Index": 2,
      "EntryId": "f632070f-75c1-4665-b534-ca4eee5868b2",
      "Type": "Service",
      "Data": { "ServiceName": "ExampleService", "OriginalStartupType": "Manual" }
    }
  ]
}
```

When you reapply or retry an optimization, the manager appends new undo steps. It assigns each entry a positive `Index` and a unique `EntryId`. A successful undo leaves a `null` slot while other entries remain. The manager deletes the file when the final step is gone.

### Key Details

- `Drifted` means Windows no longer matches an optimization with a backup. `Unverified` means the app has backup data but cannot confirm the current settings. Older configurable backups without option metadata remain undoable.
- If the manager moves an unreadable backup to `*.json.unreadable-*`, the app still recognizes that a backup exists. The preserved file may be unusable. History cannot substitute for undo data.
- **Atomic writes** protect the saved file. The manager flushes a temporary file, then moves it into place or replaces the existing file. A crash or storage failure between a Windows change and the save can leave that change without undo data.
- Apply, retry, and revert share a **file lock per ID** across processes. On a sharing conflict, callers wait for the lock or cancellation.
- Revert runs in **reverse index order**. If a step fails, older steps that overlap its targets wait. Independent steps can continue. If saving progress fails, the pass stops.
- A delayed **undo retry** checks that the original entry still matches and that no newer entry blocks it.
- **Verify** registry, service, and scheduled task changes by reading the result back. Leave unreadable or unknown steps in the file for recovery.

---

# Testing

The app tests in `optimizerDuck.Test/` use xUnit v3 and isolated real I/O. The controls submodule has a separate test project.

### Test Patterns

| Pattern | Detail |
|---|---|
| **No mocking libraries** | All test doubles are hand-written classes implementing interfaces |
| **Real I/O** | Real filesystem (revert JSON files), real registry (`HKCU\Software\TestOptimizerDuck*`), real process execution (CMD, PowerShell) |
| **Cleanup** | Use `try/finally` or `IDisposable` for test artifact cleanup |
| **Naming** | `{Method}_{Scenario}_{ExpectedResult}` — e.g., `ApplyAsync_Success_PersistsRevertDataFile` |
| **Logging** | Use `NullLogger<T>.Instance` / `NullLoggerFactory.Instance` for DI logging parameters |
| **STA thread** | Use `RunInStaThreadAsync` for WPF tests. Load resources into a `Window` or `ResourceDictionary`. Creating a new `Application` can break later tests in the same process. |

### Test Structure

```
optimizerDuck.Test/
├── Common/Helpers/
├── Domain/
│   ├── Customize/
│   ├── Exceptions/
│   ├── Optimizations/
│   └── Revert/Steps/
└── Services/
    ├── Managers/
    ├── Optimization/
    ├── OptimizationServices/
    └── ApplyRevertComprehensiveTests.cs
```

Put domain tests in the corresponding `Domain/` subdirectory. Existing tests for `Services/System/Primitives/` live in [optimizerDuck.Test/Services/OptimizationServices](optimizerDuck.Test/Services/OptimizationServices). Keep test execution serialized because the suite shares process-wide state.

### Running Tests

Use Microsoft.Testing.Platform for `dotnet test` from the repository root. The class and method examples use an existing Release build.

```powershell
# Build and run the app tests
dotnet test --project optimizerDuck.Test/optimizerDuck.Test.csproj -c Release

# Run one class
dotnet test --project optimizerDuck.Test/optimizerDuck.Test.csproj -c Release --no-build --filter-class "*UpdaterServiceTests*"

# Run one method
dotnet test --project optimizerDuck.Test/optimizerDuck.Test.csproj -c Release --no-build --filter-method "*BuildUserAgentHeader_NamesTheRunningBuild"
```

### CI Integration

[CI](.github/workflows/ci.yml) uses the xUnit console runner for the app. It runs the controls tests in a separate step.

```powershell
dotnet restore optimizerDuck.slnx
dotnet build optimizerDuck.slnx --configuration Release --no-restore
dotnet run --project optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build -- -longRunning 30
dotnet test --project upstream/wpfui/tests/Wpf.Ui.UnitTests/Wpf.Ui.UnitTests.csproj --configuration Release
```

`-longRunning 30` flags tests that take longer than 30 seconds. It doesn't stop them.

### Writing Tests for Provider Services

See `ApplyAsync_Success_PersistsRevertDataFile` in [OptimizationServiceTests](optimizerDuck.Test/Services/OptimizationServiceTests.cs). It records a reversible step and checks both the result and the saved file. Assert the optimization ID and expected undo steps before cleanup.

[OperationRunnerTests](optimizerDuck.Test/Services/OperationRunnerTests.cs) covers partial runs, disabled persistence, and storage failures before and after a write.

---

# Coding Standards

### Language Features

| Feature | Used? | Notes |
|---|---|---|
| File-scoped namespaces | Yes | `namespace X.Y;` |
| Collection expressions | Yes | `[]` for empty, `[item1, item2]` for lists |
| Primary constructors | Yes | Used in services and simple types |
| Implicit usings | Yes | Enabled in `.csproj` |
| Nullable reference types | Yes | `<Nullable>enable</Nullable>` — handle nulls properly |
| Extension blocks (`extension(T type)`) | Yes | See `OptimizationTagsToDisplay` in [OptimizationTags.cs](optimizerDuck/Domain/UI/OptimizationTags.cs). |

### Naming Conventions

| Element | Convention | Example |
|---|---|---|
| Classes, enums, interfaces, methods, properties | `PascalCase` | `RegistryService`, `ApplyAsync` |
| Private fields | `_camelCase` | `_lastError` |
| Local variables, parameters | `camelCase` | `progress`, `serviceName` |
| Async methods | `*Async` suffix | `ChangeServiceStartupTypeAsync`, `CMDAsync` |
| Constants | `PascalCase` / `_PascalCase` | `MaxRetries` / `_defaultTimeout` |

### Formatting

| Setting | Value |
|---|---|
| Indentation | 4 spaces (no tabs) |
| End of line | LF |
| Encoding | UTF-8 |
| Max line length | 100 characters |
| Trailing whitespace | Trimmed |
| Final newline | Required |
| Formatter | **CSharpier** — run `csharpier format .` before committing (`csharpier check .` to verify) |
| CA1416 | Silenced via `.editorconfig` — all code is Windows-only |

### Code Style

- **No hardcoded strings** — always use `Translations.KeyName` or `Loc.Instance["Key"]`
- **Keep comments sparse** — existing code has almost none. Don't add unnecessary comments.
- **Prefer existing libraries** over new dependencies.
- **Prefer small, focused changes** over large refactors.
- **Never commit machine-specific paths or secrets.**

### Dependency Injection

- Register services, view models, and pages in `ApplicationServiceCollectionExtensions.cs`. Most are singletons. The legal dialog and its view model are transient.
- Use constructor injection: `public class Foo(Bar bar, Baz baz)` or `public class Foo(ILogger<Foo> logger)`.
- `ShellService` and `ProcessRunner` are DI singletons. `RegistryService`, `ScheduledTaskService`, and `ServiceProcessService` are static. The app passes the shell and power plan services through `IRevertStep.ExecuteAsync(RevertContext, ILogger)`.
- Test doubles are hand-written (no mocking libraries).

### Error Handling

| Layer | Practice |
|---|---|
| **Optimizations** | Use `ApplyResult.False("reason")` for a whole-operation failure. For provider work, return `context.Changes.ToApplyResult()`. |
| **Provider services** | Log errors and record failures. Supply a retry action when the step is safe to repeat. |
| **ViewModels** | Catch exceptions in command handlers, show user-friendly snackbars. |
| **Conditions** | Return `ConditionResult.Error()` or throw — `ConditionEvaluator` catches and maps to `Error` (which never blocks). |
| **Don't** | Catch exceptions you can't handle. Don't silently swallow all exceptions. |

### Global Error Handling

`App.xaml.cs` registers three global exception handlers:

- `AppDomain.CurrentDomain.UnhandledException` — catches fatal exceptions
- `TaskScheduler.UnobservedTaskException` — catches unobserved task exceptions
- `DispatcherUnhandledException` — catches unhandled UI thread exceptions

The handlers try to write exception details to `%LocalAppData%\optimizerDuck\Crashes\crash_*.log`. The general diagnostic log is `%LocalAppData%\optimizerDuck\optimizerDuck.log`.

---

# Localization

### RESX Files

Add user-facing strings to `Resources/Languages/Translations.resx` and every satellite file. Keep the keys and placeholder sets in sync. Use `Loc.Instance["Key"]` for C# lookups.

- Regenerate `Translations.Designer.cs` after changing the neutral keys. Avoid editing it by hand.
- Use [ResXManager](https://marketplace.visualstudio.com/items?itemName=TomEnglert.ResXManager) (VS) or Rider's built-in resource editor.
- Preserve format parameters like `{0}`, `{1}` exactly.
- Keep strings concise — some UI cards have width limits.

### Available Locales

The app includes English and 19 translations. [SupportedLanguages.All](optimizerDuck/Domain/UI/SupportedLanguages.cs) supplies the language pickers. [Resources/Languages](optimizerDuck/Resources/Languages) contains the neutral English file and one `Translations.{locale}.resx` per translation.

### Adding a New Language

1. Create `Translations.{locale}.resx` with the same keys and placeholders as `Translations.resx`.
2. Add the display name and culture to `SupportedLanguages.All`. Follow an existing entry such as `de-DE`.
3. Add the culture to `SatelliteResourceLanguages` in [optimizerDuck.csproj](optimizerDuck/optimizerDuck.csproj).
4. Run [LanguageManagerTests](optimizerDuck.Test/Services/Configuration/LanguageManagerTests.cs) and check the resource files from the repository root.

```powershell
python .agents/skills/resx-translation/helpers/resx_audit.py optimizerDuck/Resources/Languages --check-designer --no-untranslated
```

### Runtime Language Switching

The app supports switching language without restart (`Loc.Instance.ChangeCulture`). Best practices:

- Use `Loc.Instance["Key"]` or `Loc.Instance["Key", arg0, arg1]` (which internally does `string.Format`) for C# strings that must update at runtime.
- Follow [LegalDialogViewModel](optimizerDuck/UI/ViewModels/Dialogs/LegalDialogViewModel.cs) when previewing and saving a language change. `SettingEdit` restores the saved language if the latest write fails. An earlier failure must leave a newer selection in place.
- For dialogs that stay open while language changes, bind `ContentDialog` properties to `Loc.Instance` so the title/buttons update live:

```csharp
dialog.SetBinding(ContentDialog.TitleProperty,
    new Binding("[LegalDialog.Title]") { Source = Loc.Instance, Mode = BindingMode.OneWay });
dialog.SetBinding(ContentDialog.PrimaryButtonTextProperty,
    new Binding("[Button.Accept]") { Source = Loc.Instance, Mode = BindingMode.OneWay });
```

- Reuse `SupportedLanguages.All` for the language picker (`ComboBox` with `DisplayMemberPath="DisplayName"`, `SelectedValuePath="Culture.Name"`, `SelectedValue="{Binding SelectedCultureName}"`).

### Dialog Localization

[LegalDialog](optimizerDuck/UI/Dialogs/LegalDialog.xaml) and its view model are transient. `InitializeOnceAsync` reads `App.Language` and `App.Theme` for each new dialog. Bind the selectors to `SelectedCultureName` and `SelectedTheme`.

### Hardcoded String Rule

Use resource keys for UI text. The storage message takes the used, total, and free space in GB.

```csharp
string title = Loc.Instance["Dashboard.Header.Title"];
string message = Loc.Instance["Dashboard.SystemInfo.Storage.DiskInfo", used, total, free];
string name = Loc.Instance[$"Optimizer.{category}.{key}.Name"];
```

In XAML:

```xml
<!-- Without args -->
<ui:TextBlock Text="{ext:Loc Dashboard.Header.Title}" />

<!-- With bound args -->
<ui:TextBlock Text="{ext:Loc Dashboard.UpdateInfoBar.Message, {Binding ViewModel.LatestVersion}}" />

<!-- Live dialog binding (updates when Loc changes) -->
<ui:TextBlock Text="{ext:Loc LegalDialog.Intro.Title}" />
```

---

# Pull Request Process

1. **Branch from `master`** — never work directly on master:

   ```bash
   git checkout -b feature/your-feature-name
   # or
   git checkout -b fix/issue-number
   ```

2. **Commit with Conventional Commits**:

   | Prefix | When to Use |
   |---|---|
   | `feat:` | New optimizations or features |
   | `fix:` | Bug fixes |
   | `refactor:` | Code restructuring without behavior change |
   | `docs:` | Documentation updates |
   | `test:` | Adding or fixing tests |
   | `i18n:` | Translation updates |
   | `chore:` | Maintenance, build config, dependencies |

3. Run the [CI commands](#ci-integration) for the app and the controls. Check formatting and review the staged changes before pushing.

   ```powershell
   csharpier check .
   git status
   git diff --cached
   ```

4. **Open the PR**:
   - Describe **what** changed and **why**.
   - If your PR has UI changes, **include a screenshot**.
   - Link related issues: `Closes #42`.
   - Mark as draft if still a work in progress.

5. **Review**: A maintainer will review. Be open to feedback and respond promptly.

### PR Checklist

- [ ] Code follows existing patterns (discovery, attributes, async naming)
- [ ] Localization keys and placeholders match across English and the translations. The generated designer is up to date.
- [ ] Conditions declared where relevant (see [The Condition System](#the-condition-system))
- [ ] `dotnet build` succeeds (0 errors)
- [ ] Both the app and controls test suites pass.
- [ ] `csharpier format .` has been run (`csharpier check .` to verify)
- [ ] No hardcoded strings
- [ ] Revert steps are properly recorded (if applicable)
- [ ] UI changes include a screenshot

---

# Issue Guidelines

- Use the bug report template. Include the steps to reproduce, the expected and actual results, your Windows build, and relevant hardware. Share only relevant excerpts from `%LocalAppData%\optimizerDuck\optimizerDuck.log`. Redact usernames, paths, and device identifiers first.
- **Feature requests**: Describe the use case, the problem it solves, and how it should work.
- **Optimization suggestions**: Include registry paths, service names, or CLI commands. Link to documentation or credible sources.
- **Questions**: Use GitHub Discussions or join the [Discord server](https://discord.gg/tDUBDCYw9Q).

---

# FAQ & Troubleshooting

### Build fails with "CA1416" errors

The `.editorconfig` silences CA1416. If you're still seeing it, ensure you have the latest `.editorconfig` from master. This project is Windows-only — don't add `SupportedOSPlatform` guards.

### My optimization isn't showing up in the UI

Checklist:

- Is it a **nested public class** inside a category class?
- Does the category class implement `IOptimizationCategory`?
- Does the optimization class extend `BaseOptimization`?
- Does it have an `[Optimization(Id = "...", ...)]` attribute?
- Do the [localization keys](#localization-keys) match the category and nested class names?
- Has the optimization category been preloaded? (Check `OptimizationRegistry.IsPreloaded`)
- Is a `Condition` blocking it? (See the next question)

### My optimization/setting shows as "unsupported" (blocked)

- Check the `Condition = typeof(...)` declared on the attribute.
- Confirm the condition type implements `ICondition`, is concrete, and has a public parameterless constructor (`ConditionValidation` enforces this at startup).
- An optimization with a backup stays accessible for undo. An unsupported Customize setting blocks edits.

### My customize setting isn't showing up

- Does it have `[CustomizeSetting(Section = ..., Icon = ...)]`? (`Icon` is required.)
- Is the `Section` value correctly spelled?
- Does the category class use the correct `[CustomizeCategory(PageType = ...)]` attribute?
- Is a `Condition` blocking it?

### No revert data file after testing

`TestAppDataFixture` points `Shared.RootDirectory` at a temporary folder. Check `Shared.RevertDirectory` before cleanup and make sure the test recorded a reversible step with persistence enabled.

### UI freezes when applying an optimization

Check for blocking Windows calls, `.Result`, or `.Wait()` on the UI thread. Await provider tasks. `Task.FromResult` wraps a completed result, so any synchronous work that produces the result still runs on the calling thread.

### How do I generate a GUID?

```powershell
# PowerShell
[guid]::NewGuid()
```

```bash
# Command line (if uuidgen is available)
uuidgen
```

### Translations showing as key names in the UI

Check the key, including its prefix and capitalization, in `Translations.resx` and the selected translation. See [Localization](#localization).

### "No revert data" error when reverting

Check the optimization's `Id`. A new GUID no longer points to the original backup. Look for readable backups under **Optimize > Legacy Backups**. A preserved `*.json.unreadable-*` file does not guarantee recovery.

### How do I add a new revert step type?

1. Create a new class in `Domain/Revert/Steps/` that implements `IRevertStep`.
2. Give it a unique `Type`, a public parameterless constructor, and a public static `FromData(JsonObject data)` method so `RevertManager` can discover it.
3. Implement `ToData()` and `ExecuteAsync(RevertContext context, ILogger logger)`. Verify that the previous state was restored before returning success.
4. Record the step with `call.Changes.Add(name, description, ok, revertStep)`.

### How does the app handle crash safety?

- Revert files use atomic writes. A crash before the save can leave a change without undo data. See [Revert System](#revert-system).
- The app tries to write crash details to `%LocalAppData%\optimizerDuck\Crashes\crash_*.log`.
- `WmiHelper.Initialize()` registers a `ProcessExit` handler that clears cached WMI scopes.
- `App.xaml.cs` registers 3 global exception handlers.

---

<div align="center">

## Credits

Contributors with merged PRs are listed in release notes. If you contribute significantly to a module, you can add an author tag at the top of the file header.

---

## License

By contributing to optimizerDuck, you agree that your contributions will be licensed under the project's [GPL v3 License](./LICENSE).

---

<p><i>Thanks for making optimizerDuck better.</i></p>

[![Contributors](https://contrib.rocks/image?repo=itsfatduck/optimizerDuck)](https://github.com/itsfatduck/optimizerDuck/graphs/contributors)

</div>
