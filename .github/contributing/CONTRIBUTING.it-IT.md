<div align="center">

<a href="https://optimizerduck.app/"><img src="../assets/optimizerDuck.png" alt="optimizerDuck Banner" title="optimizerDuck"/></a>

[English](../../CONTRIBUTING.md) | [日本語](CONTRIBUTING.ja-JP.md) | [Türkçe](CONTRIBUTING.tr-TR.md) | **Italiano**

[Introduzione](#introduzione) • [Per iniziare](#per-iniziare) • [Panoramica dell'architettura](#panoramica-dellarchitettura) • [Modi per contribuire](#modi-per-contribuire) • [Creare un'ottimizzazione](#creare-unottimizzazione) • [Creare un'impostazione di personalizzazione](#creare-unimpostazione-di-personalizzazione) • [Il sistema delle condizioni](#il-sistema-delle-condizioni) • [Il sistema degli ambiti di aggiornamento](#il-sistema-degli-ambiti-di-aggiornamento) • [Creare nuove funzionalità](#creare-nuove-funzionalità) • [Il sistema di ripristino](#il-sistema-di-ripristino) • [Test](#test) • [Standard di codice](#standard-di-codice) • [Localizzazione](#localizzazione) • [Processo delle pull request](#processo-delle-pull-request) • [Linee guida per le segnalazioni](#linee-guida-per-le-segnalazioni) • [FAQ e risoluzione dei problemi](#faq-e-risoluzione-dei-problemi) • [Licenza](#licenza)

</div>

---

# Introduzione

Grazie per il tuo contributo a **optimizerDuck**, uno strumento di ottimizzazione per Windows gratuito e open source, realizzato con WPF su .NET 10.

Puoi dare una mano in molti modi:

- Segnalando bug con passaggi chiari per riprodurli
- Proponendo nuove ottimizzazioni o funzionalità (apri prima una issue)
- Migliorando la documentazione e le guide
- Aggiungendo o correggendo traduzioni
- Contribuendo al codice: ottimizzazioni, impostazioni di personalizzazione, servizi, miglioramenti dell'interfaccia
- Scrivendo o revisionando test

> **Sei nuovo?** Parti da [Per iniziare](#per-iniziare), poi leggi la [Panoramica dell'architettura](#panoramica-dellarchitettura). I due contributi di codice più comuni sono [Creare un'ottimizzazione](#creare-unottimizzazione) e [Creare un'impostazione di personalizzazione](#creare-unimpostazione-di-personalizzazione).

---

# Per iniziare

### 1. Configurazione dell'ambiente

| Requisito | Note |
|---|---|
| **Windows 10/11 x64** | L'app viene eseguita come amministratore e modifica il sistema: solo Windows |
| **.NET 10 SDK** | Scaricalo da [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) |
| **IDE** | [Visual Studio 2026](https://visualstudio.microsoft.com/) (carico di lavoro `.NET desktop development`), [JetBrains Rider](https://www.jetbrains.com/rider/) o VS Code + C# Dev Kit |
| **Git** | Controllo di versione |

Verifica la configurazione:

```bash
dotnet --version
# Should output 10.x
```

### 2. Fork e clone

```bash
# Fork on GitHub first, then clone your fork
git clone --recurse-submodules https://github.com/<your-username>/optimizerDuck.git
cd optimizerDuck

# Add upstream remote to sync with the main repo
git remote add upstream https://github.com/itsfatduck/optimizerDuck.git

# Create a branch for your work (never work on master)
git checkout -b feature/your-feature-name
```

In un clone già esistente, controlla che non ci siano modifiche locali nel [sottomodulo WPF UI](../../upstream/README.md) prima di eseguire `git submodule update --init --recursive` dopo un pull.

### 3. Ripristino, compilazione, test

La soluzione usa il formato `.slnx` (file di soluzione basato su XML, non `.sln`).

```bash
# Restore dependencies
dotnet restore optimizerDuck.slnx

# Build (CI uses Release, Debug works too)
dotnet build optimizerDuck.slnx --configuration Release --no-restore

# Run tests
dotnet test optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build

# Run the app (needs an elevated prompt — it modifies system settings)
dotnet run --project optimizerDuck/optimizerDuck.csproj

# Format code with CSharpier
csharpier format .
```

> Se aggiungi nuove dipendenze NuGet, esegui di nuovo `dotnet restore` (poi `--no-restore` per le compilazioni successive).

### 4. Pubblicazione

```bash
publish.bat portable              # Portable folder (recommended for testing)
publish.bat single                # Single-file executable
publish.bat single --skip-tests   # Skip tests for quick iteration
publish.bat portable --no-pause   # Don't pause at the end (CI-friendly)
```

`publish.bat` esegue prima la suite di test (a meno che non si passi `--skip-tests`), poi richiama `dotnet publish` con il profilo scelto (`Portable` o `Single`).

### 5. Lista di controllo rapida

Prima del tuo primo contributo:

- [ ] Fai fork e clone del repository
- [ ] `dotnet build` va a buon fine (0 errori)
- [ ] `dotnet test` passa (tutti i test verdi)
- [ ] `csharpier format .` formatta senza errori (`csharpier check .` per verificare)
- [ ] Leggi la [Panoramica dell'architettura](#panoramica-dellarchitettura) qui sotto

---

# Panoramica dell'architettura

### Struttura della soluzione

```
optimizerDuck.slnx                          # Solution file (.slnx format)
├── optimizerDuck/                          # Main WPF app (net10.0-windows)
│   ├── App.xaml.cs                         # DI registration, startup, theme, logging
│   ├── optimizerDuck.csproj                # TFM: net10.0-windows10.0.17763.0, UseWPF=true
│   ├── app.manifest                        # requireAdministrator UAC level
│   │
│   ├── Domain/                             # Pure models, interfaces, attributes (no WPF deps)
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
│   │   ├── Revert/                         # RevertData, RevertResult, revert step types
│   │   │   └── Steps/                      # RegistryRevertStep, ServiceRevertStep,
│   │   │                                   #   ScheduledTaskRevertStep, ShellRevertStep, UsbPowerRevertStep
│   │   └── UI/                             # Enums & helpers: OptimizationRisk, OptimizationTags,
│   │                                       #   OptimizationCategoryOrder, CustomizeOrder,
│   │                                       #   LanguageOption, SupportedLanguages (single source of truth, 17 locales),
│   │                                       #   OptimizationState, RiskVisual, ProcessingProgress, ...
│   │
│   ├── Common/                             # Shared helpers, extensions, converters
│   │   ├── Converters/                     # WPF value converters (BooleanToVisibility, MBToGB, ThemeToIndexConverter, ThemeToGitHubIconConverter, ...)
│   │   ├── Extensions/                     # StringExtensions, page-registry extensions,
│   │   │                                   #   LanguageExtensions
│   │   └── Helpers/                        # Shared.cs, ReflectionHelper.cs, SystemRefreshService.cs,
│   │                                       #   EmbeddedResourceHelper.cs, WmiHelper.cs,
│   │                                       #   GitHubSourceHelper.cs, ThemeResource.cs, ...
│   │
│   ├── Services/                           # Business logic layer
│   │   ├── Conditions/                     # ConditionEvaluator (static evaluation entry point)
│   │   ├── Configuration/                  # ConfigManager, LanguageManager
│   │   ├── Customize/                      # CustomizeRegistry (reflection-based discovery)
│   │   ├── Optimization/                   # OptimizationRegistry, OptimizationService
│   │   │   └── Providers/                  # Instance: RegistryService, ShellService (+ ShellPolicy),
│   │   │                                   #   ScheduledTaskService, ServiceProcessService, ProcessRunner
│   │   ├── Revert/                         # RevertManager (atomic write/read of revert JSON files)
│   │   ├── System/                         # RegistryWatcher (+ IRegistryWatcher), SystemInfoService,
│   │   │                                   #   StreamService, UpdaterService, CrossPageEventBus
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
│   │   ├── Styles/                         # FluentDesign.xaml, NavigationViewOverride.xaml, ToolTipOverride.xaml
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
└── optimizerDuck.Test/                     # xUnit v3 test project (InternalsVisibleTo)
```

> **Non considerare l'albero qui sopra un riferimento rigido.** È una mappa, non una specifica: cartelle e file cambiano nel tempo. In caso di dubbio, guarda le cartelle effettive. Vedi la nota [Struttura del progetto](#struttura-del-progetto) alla fine di questa sezione.

### Principali scelte progettuali

| Scelta | Motivazione |
|---|---|
| **Rilevamento tramite reflection** | Nessun array di registrazioni DI da aggiornare. `ReflectionHelper.FindImplementationsInLoadedAssemblies<T>()` analizza gli assembly `optimizerDuck.*`. Le nuove ottimizzazioni e impostazioni vengono rilevate automaticamente. |
| **Servizi provider** | I servizi senza stato (`RegistryService`, `ScheduledTaskService`, `ServiceProcessService`) sono **statici**: chiamali direttamente, passando l'`OpCall` esplicito (`context`). `ShellService` è un singleton DI (contiene il timeout della shell attivo) e raggiunge le ottimizzazioni come `context.Shell`. Eccezione: `PowerPlanService` è un singleton DI snello: le letture ricevono degli id, le scritture ricevono `ILogger?` e non registrano nulla (risultati come record con nome); la registrazione la fa invece `PowerPlanChanges`, al margine. |
| **Tracciamento del ripristino basato su file** | Stato applicato = il file esiste su disco (`%localappdata%\optimizerDuck\Revert\{id}.json`). Nessun database. Scritture atomiche tramite `File.Replace()`. |
| **Sistema delle condizioni (fail-open)** | Ottimizzazioni e impostazioni possono dichiarare condizioni di compatibilità. Un errore di valutazione non nasconde mai un elemento: vedi [Il sistema delle condizioni](#il-sistema-delle-condizioni). |
| **Test in stile integrazione** | File system reale, registro reale (sotto `HKCU\Software\TestOptimizerDuck*`), esecuzione reale dei processi. Nessuna libreria di mocking: solo test double scritti a mano. |
| **Metodi di servizio asincroni** | I metodi dei provider che avviano processi esterni sono asincroni (suffisso `*Async`). I metodi `ApplyAsync` delle ottimizzazioni dovrebbero usare `async`/`await` per mantenere reattiva l'interfaccia. |
| **Helper WMI statico** | `WmiHelper.Initialize()` viene eseguito all'avvio per registrare i gestori di pulizia WMI in caso di terminazione anomala del processo. |
| **Tracciamento delle modifiche in sospeso** | `App.HasPendingChanges` tiene traccia delle ottimizzazioni applicate e non ripristinate. Alla chiusura l'app avvisa, con la possibilità di riavviare il PC/Explorer oppure uscire. |

### Struttura del progetto

La struttura di riferimento si trova in tre punti, che vanno tenuti allineati quando sposti o rinomini qualcosa:

1. **Cartelle su disco**: `optimizerDuck/` (l'app) e `optimizerDuck.Test/` (i test). Non ci sono altre directory di progetto di primo livello.
2. **`optimizerDuck.csproj`**: risorse incorporate, immagini, riferimenti ai pacchetti.
3. **`App.xaml.cs`**: registrazioni DI e sequenza di avvio.

**Non** creare directory di primo livello al di fuori di queste due cartelle di progetto.

---

# Modi per contribuire

| Tipo di contributo | Descrizione | Da dove iniziare |
|---|---|---|
| **Nuove ottimizzazioni** | Modifiche al registro, ai servizi, al sistema | `Domain/Optimizations/Categories/*.cs` |
| **Nuove impostazioni di personalizzazione** | Interruttori nell'interfaccia per le impostazioni di Windows (Modalità gioco, Accelerazione del mouse, Barra delle applicazioni, ecc.) | `Domain/Customize/Categories/*.cs` |
| **Nuove condizioni** | Vincoli di compatibilità per ottimizzazioni/impostazioni (versione di Windows, hardware, ...) | `Domain/Conditions/` |
| **Nuove funzionalità dell'app** | Nuove pagine, strumenti o funzioni | Apri prima una issue |
| **Correzione di bug** | Crash, errori di logica, problemi dell'interfaccia | Ovunque |
| **Traduzioni** | Nuove lingue o correzione delle traduzioni esistenti | `Resources/Languages/Translations.*.resx` |
| **Documentazione** | README, CONTRIBUTING, ecc. | File `*.md` |
| **Test** | Aggiunta/revisione di test per ottimizzazioni esistenti o nuove | `optimizerDuck.Test/` |

---

# Creare un'ottimizzazione

### Come funziona il rilevamento

All'avvio, `OptimizationRegistry.EnsurePreloadedAsync()` avvia il rilevamento su un thread in background:

1. `ReflectionHelper.FindImplementationsInLoadedAssemblies<IOptimizationCategory>()` trova tutte le classi di categoria.
2. Per ogni categoria cerca le **classi pubbliche annidate** che implementano `IOptimization`.
3. Ogni ottimizzazione viene istanziata, le viene assegnato `OwnerType` e i suoi metadati `[Optimization]` (compresa l'eventuale `Condition`) vengono convalidati: GUID `Id` malformati o duplicati falliscono subito qui, indicando la classe responsabile.
4. `OptimizationService.UpdateOptimizationStateAsync` analizza i file di ripristino su disco per contrassegnare ogni ottimizzazione come applicata o no.
5. La pagina Ottimizza usa la stessa chiamata prima del binding. Se il rilevamento è già in corso, attende quell'esecuzione.

**Il tuo compito**: crea una classe annidata dentro una categoria, estendi `BaseOptimization`, decorala con `[Optimization]`. Tutto qui: nessuna registrazione da aggiornare.

### Categorie di ottimizzazione

Le categorie si trovano in `Domain/Optimizations/Categories/`, un file per categoria. L'insieme esatto cambia nel tempo: consulta quella cartella per l'elenco aggiornato. Al momento della stesura, le categorie comprendono:

| File | Ambito |
|---|---|
| `Performance.cs` | Ottimizzazione della RAM, priorità dei processi, latenza della tastiera, scheduler multimediale, scorciatoie di accessibilità |
| `SecurityAndPrivacy.cs` | Telemetria, segnalazione errori, ID pubblicità, posizione, Copilot, cronologia attività, ottimizzazione recapito, ecc. |
| `Gpu.cs` | Modifiche al registro AMD/NVIDIA/Intel, stati di alimentazione, clock gating, ASPM, async flip |
| `PowerManagement.cs` | Ibernazione, avvio rapido, sospensione selettiva USB, installazione di una combinazione per il risparmio di energia personalizzata |
| `BloatwareAndServices.cs` | Blocco delle app preinstallate dagli OEM, ottimizzazione del tipo di avvio dei servizi di Windows |
| `UserExperience.cs` | Ritardi dei menu, effetti visivi, animazioni della barra delle applicazioni, trasparenza, ricerca web nel menu Start |
| `AI.cs` | Funzionalità di IA di Windows (Recall, Click To Do) |

Ogni classe di categoria ha un attributo `[OptimizationCategory(typeof(SomePage))]` che la collega alla sua pagina dell'interfaccia.

### Passo per passo: aggiungere a una categoria esistente

Scegli il file di categoria più adatto e aggiungi una classe annidata:

```csharp
[OptimizationCategory(typeof(PerformanceOptimizerPage))]
public class Performance : IOptimizationCategory
{
    public string Name => Loc.Instance[$"Optimizer.{nameof(Performance)}"];
    public OptimizationCategoryOrder Order { get; init; } = OptimizationCategoryOrder.Performance;
    public ObservableCollection<IOptimization> Optimizations { get; init; } = [];

    [Optimization(
        Id = "a1b2c3d4-...",                          // Generate a NEW GUID
        Risk = OptimizationRisk.Safe,                   // Safe / Moderate / Risky
        Tags = OptimizationTags.Performance,            // Flags — combine with |
        Condition = typeof(Windows11Condition)          // Optional (see "The Condition System")
    )]
    public class MyNewTweak : BaseOptimization
    {
        public override async Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context)
        {
            // 1. Static providers do the work; pass context as the OpCall
            RegistryService.Write(new RegistryItem(
                @"HKLM\SOFTWARE\Something", "ValueName", 1), context);

            // 2. Await async providers — this keeps the UI responsive
            await ServiceProcessService.ChangeServiceStartupTypeAsync(
                new ServiceItem("SomeService", ServiceStartupType.Disabled),
                context);

            // 3. Map the recorded changes to the result
            return context.Changes.ToApplyResult();
        }
    }
}
```

### Regole fondamentali

| Regola | Dettaglio |
|---|---|
| **Estendi `BaseOptimization`** | Fornisce il provider `Shell` oltre a `Name`, `ShortDescription`, `RiskVisual`, `TagDisplays` ricavati dall'attributo e dalle chiavi di localizzazione. I provider senza stato (`RegistryService`, `ServiceProcessService`, `ScheduledTaskService`) sono statici: chiamali direttamente. |
| **`OwnerType` viene assegnato automaticamente** | Lo imposta il rilevamento: non impostarlo tu. |
| **Passa `context` come `OpCall`** | `OptimizationContext` estende `OpCall` (`Changes`, `Logger`, `CancellationToken`). Le chiamate su un singolo elemento lo ricevono per ultimo (`RegistryService.Write(item, context)`); gli overload a lotti lo ricevono per primo (`RegistryService.Write(context, item1, item2)`). |
| **Restituisci `context.Changes.ToApplyResult()`** | Converte le modifiche registrate in `ApplyResult`: un qualsiasi successo vale come successo; un fallimento totale riporta il primo errore. Non costruire `ApplyResult` a mano. |
| **Segnala l'avanzamento** | Usa `progress.Report(new ProcessingProgress { ... })` per aggiornare la finestra di dialogo. |
| **Non catturare tutte le eccezioni** | Lasciale propagare. `ChangeSet` tiene traccia di successo/fallimento di ogni passaggio; `OptimizationService` gestisce le eccezioni. |
| **Non creare a mano i passaggi di ripristino** | I provider statici registrano automaticamente le voci `Change` (con i passaggi di ripristino) in `context.Changes`. Chi agisce sull'alimentazione registra tramite `PowerPlanChanges`, mai a mano. |
| **Usa `context.Logger`** | Il contesto di ottimizzazione fornisce un logger per le informazioni diagnostiche importanti. |
| **Usa `context.Snapshot`** | `OptimizationContext.Snapshot` (un `SystemInfo`) fornisce informazioni sul sistema: memoria, GPU, CPU, Windows, firmware, sicurezza, alimentazione, archiviazione. Usalo per la logica condizionale. |
| **Usa `context.StreamService`** | Per le ottimizzazioni che devono scaricare risorse remote (ad es. combinazioni per il risparmio di energia). |
| **Dichiara una `Condition` se serve** | Vincola l'ottimizzazione alla versione di Windows o all'hardware: vedi [Il sistema delle condizioni](#il-sistema-delle-condizioni). |
### Provider di servizi disponibili

I servizi senza stato sono **statici**: chiamali direttamente, senza `new` e senza allocazioni.
`ShellService` è un singleton DI (legge il timeout della shell dalle impostazioni a ogni chiamata);
raggiunge le ottimizzazioni tramite `OptimizationContext.Shell`.
Tutti gestiscono log, errori e registrazione del ripristino tramite l'`OpCall` esplicito.

| Servizio | Metodi principali | A cosa serve |
|---|---|---|
| **`RegistryService`** (statico) | `Write()`, `Read<T>()`, `DeleteValue()`, `CreateSubKey()`, `DeleteSubKeyTree()`, `KeyExists()`, `CleanupEmptyKeys()` | Legge/scrive/elimina chiavi di registro. Salva i valori originali per il ripristino. Supporta scritture a lotti tramite un array params. |
| **`context.Shell`** (`ShellService`) | `CMDAsync()`, `PowerShellAsync()` (registrano una modifica), `QueryCMDAsync()`, `QueryPowerShellAsync()` (sola lettura) | Esegue comandi CMD o PowerShell. Preferisci le varianti asincrone. Per annullare, passa una stringa `revertCommand` oppure un `IRevertStep`. Vedi `ShellPolicy` per i codici di uscita non standard. |
| **`ScheduledTaskService`** (statico) | `DisableTask()`, `EnableTask()`, `GetTaskEnabledState()`, `DeleteTask()`, `GetAllTasks()`, `RegisterTask()`, `RunTask()`, `StopTask()` | Gestisce le Attività pianificate di Windows. |
| **`PowerPlanService`** (singleton DI, snello) + **`PowerPlanChanges`** (registratore statico al margine) | `GetActiveSchemeId()`, `ListSchemes()`, `SetActiveScheme()`, `SetSetting()`, `ImportSchemeAsync()`, `InstallSchemeAsync()` | Gli id si leggono direttamente; le scritture richiedono solo un logger. I ritorni con più valori sono record con nome (`ActivationResult`, `SettingWriteResult`, `SchemeRefResult`, `InstallResult`): leggi i membri, non decostruirli mai per posizione. Una sola chiamata `InstallAsync` registra l'unico passaggio di ripristino. |

> **Metodi che accettano più elementi tramite params**: la maggior parte dei metodi di scrittura/modifica accetta un array params di elementi (ad es. `RegistryService.Write(context, item1, item2, item3)`). È più efficiente di tante chiamate singole.

Ogni chiamata che modifica qualcosa riceve esplicitamente l'`OpCall` e restituisce un
`OpResult`. L'eccezione è il nucleo snello dell'alimentazione: riceve `ILogger?` e non registra nulla.
Le letture ricevono una chiamata facoltativa per il log
(`RegistryService.Read<T>(item, context)` oppure `RegistryService.Read<T>(item)` per le letture silenziose).

```csharp
// Sync registry writes — multiple items at once (batch: call first)
RegistryService.Write(context,
    new RegistryItem(@"HKLM\...", "Value1", 1),
    new RegistryItem(@"HKLM\...", "Value2", 0)
);
// Single item: item first, call last
RegistryService.DeleteValue(new RegistryItem(@"HKCU\...", "OldValue"), context);

// Async service changes — batch via array overload (items, call)
await ServiceProcessService.ChangeServiceStartupTypeAsync(
    [new ServiceItem("DiagTrack", ServiceStartupType.Disabled),
     new ServiceItem("dmwappushservice", ServiceStartupType.Disabled)],
    context);

// Async shell command with revert command
var result = await context.Shell.CMDAsync(
    "powercfg /h off",
    context,
    "powercfg /h on"     // revert command stored for undo
);
if (!result.Ok)
{
    context.Logger.LogError("Hibernation tweak failed: {Error}", result.Error);
    return context.Changes.ToApplyResult();
}

// Async PowerShell (read-only — nothing recorded, nothing to undo)
var usbStates = await context.Shell.QueryPowerShellAsync(
    "Get-CimInstance -Namespace root\\wmi -ClassName MSPower_DeviceEnable",
    context.Logger);
```

### Prima/dopo: un'ottimizzazione del registro in stile GPU

Prima (superato, da non copiare): chiamata statica, nessun contesto di chiamata
esplicito, risultato ricavato da uno stato nascosto.

```csharp
// BEFORE — stale execution model, do not use
RegistryService.Write(new RegistryItem(@"HKLM\...", "Value", 1));
return CompleteFromScope();
```

Dopo: provider statico, `OpCall` esplicito (`context`),
`return context.Changes.ToApplyResult();`. È la forma delle modifiche GPU
in `Domain/Optimizations/Categories/Gpu.cs` (`GpuRegistryOptimization`):

```csharp
public override Task<ApplyResult> ApplyAsync(
    IProgress<ProcessingProgress> progress,
    OptimizationContext context)
{
    foreach (var gpu in context.Snapshot.Gpus.Where(g =>
        g.Vendor == Vendor && !string.IsNullOrEmpty(g.DeviceId)))
    {
        if (!Gpu.TryParseDeviceIdToIndex(gpu.DeviceId, out var index))
        {
            context.Logger.LogWarning(
                "Invalid DeviceId for GPU {GpuName} ({DeviceId})",
                gpu.Name,
                gpu.DeviceId);
            continue;
        }

        var path = $@"HKLM\SYSTEM\CurrentControlSet\Control\Class\"
            + $@"{{4d36e968-e325-11ce-bfc1-08002be10318}}\{index:D4}";

        RegistryService.Write(context, CreateItems(path).ToArray());
        context.Logger.LogInformation(
            "Applied {Optimization} for GPU {DeviceId}",
            GetType().Name,
            gpu.DeviceId);
    }

    return Task.FromResult(context.Changes.ToApplyResult());
}
```

Flusso degli errori con `OpResult`: ogni chiamata a un provider restituisce `OpResult`
(`Ok`, `Revert` facoltativo, `Error`/`ErrorDetail`). In caso di errore il
provider ha già registrato il `Change` (con `Error` e una
closure di ripetizione `Func<OpCall, Task<OpResult>>`) in
`context.Changes`: controlla quindi `result.Ok` quando devi diramare il flusso e
termina sempre con `context.Changes.ToApplyResult()`.

Forma della ripetizione (ciò che la finestra degli errori esegue per ogni passaggio fallito):

```csharp
var retryChanges = new ChangeSet();
var retryCall = new OpCall { Changes = retryChanges, Logger = logger };
OpResult retryOutcome = await step.Retry(retryCall).ConfigureAwait(false);
bool success = retryOutcome.Ok;
```

### Gestire le operazioni asincrone

Non tutte le ottimizzazioni hanno bisogno di `async`/`await`. Se la tua esegue solo scritture sincrone nel registro (nessuna chiamata asincrona), restituisci `Task.FromResult()`:

```csharp
public override Task<ApplyResult> ApplyAsync(
    IProgress<ProcessingProgress> progress,
    OptimizationContext context)
{
    RegistryService.Write(new RegistryItem(@"HKLM\...", "Value", 1), context);
    context.Logger.LogInformation("Applied tweak");
    return Task.FromResult(context.Changes.ToApplyResult());
}
```

Se invece usi un provider asincrono (servizi, shell, attività), fai sempre `await`:

```csharp
public override async Task<ApplyResult> ApplyAsync(...)
{
    await ServiceProcessService.ChangeServiceStartupTypeAsync(item, context);
    await context.Shell.CMDAsync("powercfg /h off", context, "powercfg /h on");
    return context.Changes.ToApplyResult();
}
```

### Il modello di esecuzione

Esiste un solo percorso di esecuzione. Un'ottimizzazione estende `BaseOptimization`, è decorata con
`[Optimization]` e implementa `ApplyAsync`. I provider registrano il loro effetto in
`context.Changes` (un `ChangeSet`) e restituiscono un `OpResult`; `OptimizationService` salva
i dati di ripristino e costruisce il risultato per l'interfaccia. Non aggiungere un secondo framework e non scrivere
una seconda implementazione di un'operazione di Windows.

Provider raggiungibili tramite `context`:

| Provider | Registra | Note |
|---|---|---|
| `RegistryService` (statico) | `RegistryRevertStep` | `Write` / `DeleteValue` / `CreateSubKey` / `DeleteSubKeyTree` |
| `ServiceProcessService` (statico) | `ServiceRevertStep` | SCM (`ChangeServiceConfig` + `ChangeServiceConfig2`); un accesso negato è un errore segnalato, mai un successo silenzioso |
| `ScheduledTaskService` (statico) | `ScheduledTaskRevertStep` | abilita/disabilita, avvia/arresta, registra |
| `context.Shell` (`ShellService`) | `ShellRevertStep` | passa un `revertCommand` con `CMDAsync`/`PowerShellAsync` |

Regole:

- **Non lanciare mai un'eccezione per il fallimento di un singolo passaggio.** Registralo (`OpResult`), così i passaggi fratelli vengono comunque eseguiti e il passaggio resta ripetibile.
- **La persistenza e le ripetizioni spettano a `OptimizationService`.** Non chiamare `RevertManager` da un'ottimizzazione.

### Creare una nuova categoria

Solo se le tue ottimizzazioni non rientrano in nessuna categoria esistente. Evita categorie troppo specifiche.

1. Crea `Domain/Optimizations/Categories/YourCategory.cs`.
2. Implementa `IOptimizationCategory`.
3. Applica `[OptimizationCategory(typeof(YourPage))]`: ti servirà anche una pagina XAML (vedi [Creare nuove funzionalità](#creare-nuove-funzionalità)).
4. Aggiungi un membro all'enum `OptimizationCategoryOrder` in `Domain/UI/OptimizationCategoryOrder.cs`, così la categoria viene ordinata correttamente.
5. La pagina XAML si registra automaticamente tramite `services.AddAllOptimizationPages()` in `App.xaml.cs`.

### Creare una classe base di supporto per le ottimizzazioni

Se diverse ottimizzazioni condividono la stessa struttura (come le modifiche GPU che scorrono le GPU rilevate), crea una classe intermedia astratta:

```csharp
public abstract class GpuRegistryOptimization : BaseOptimization
{
    protected abstract GpuVendor Vendor { get; }
    protected abstract IReadOnlyList<RegistryItem> CreateItems(string registryPath);
    public override Task<ApplyResult> ApplyAsync(...)
    {
        foreach (var gpu in context.Snapshot.Gpus.Where(g => g.Vendor == Vendor))
        {
            var path = $@"HKLM\...\{index:D4}";
            RegistryService.Write(context, CreateItems(path).ToArray());
        }
    }
}
```

Vedi `Domain/Optimizations/Categories/Gpu.cs` per un esempio reale con le sottoclassi AMD, NVIDIA e Intel.

### Semantica dei passaggi saltati e registro di un'applicazione

Un provider legge lo stato attuale prima di ripetere una modifica e registra il passaggio con il
tipo corretto. Un elemento non deve decidere che un passaggio è superfluo, perché un passaggio saltato
a livello di elemento non compare mai nel registro dell'esecuzione:

| Situazione | Tipo | Voce di ripristino |
|---|---|---|
| Il provider ha modificato qualcosa | `Change` | sì, con lo stato precedente |
| La macchina era già nello stato voluto | `Skip` | nessuna |
| Su questa macchina non c'è nulla su cui agire | `NotApplicable` | nessuna |
| Windows ha rifiutato la modifica | `Refused` | nessuna |
| Modificato senza possibilità di tornare indietro | `Irreversible` | nessuna |

Termina `ApplyAsync` con `return context.Changes.ToApplyResult();`. Un'esecuzione che non ha registrato alcuna modifica viene
riportata come "niente da fare" anziché come errore, e `OptimizationService` scrive ciò che l'esecuzione
ha fatto in `%LocalAppData%\optimizerDuck\History\{id}.json`, così la vista dei dettagli può mostrarlo dopo
un riavvio.

### Chiavi di localizzazione

Ogni ottimizzazione richiede delle voci in `Translations.resx`. Le chiavi seguono una convenzione rigorosa:

```
Optimizer.{CategoryName}.{OptimizationKey}.Name
Optimizer.{CategoryName}.{OptimizationKey}.ShortDescription
Optimizer.{CategoryName}.{OptimizationKey}.Progress.{CustomKey}
Optimizer.{CategoryName}.{OptimizationKey}.Error.{CustomKey}
```

Dove `CategoryName` = nome della classe di categoria (ad es. `Performance`) e `OptimizationKey` = nome della classe annidata.

> [!IMPORTANT]
> **Le traduzioni sono obbligatorie**. Se ometti queste chiavi, l'app mostra stringhe grezze come `"Optimizer.Performance.MyNewTweak.Name"`. Aggiungi sempre le voci almeno in `Translations.resx` (inglese).

---

# Creare un'impostazione di personalizzazione

Le impostazioni di personalizzazione sono controlli dell'interfaccia (interruttori, menu a discesa, campi numerici) che attivano o disattivano le impostazioni di Windows. Si trovano in `Domain/Customize/Categories/`.

### Categorie di personalizzazione

Le categorie si trovano in `Domain/Customize/Categories/`, un file per categoria: cerca lì l'elenco aggiornato. Al momento della stesura:

| File | Ambito |
|---|---|
| `Desktop.cs` | Icone del desktop (Questo PC, Cestino, Rete, File utente, Pannello di controllo), mostra/nascondi globale delle icone, visibilità della freccia dei collegamenti |
| `Preferences.cs` | Allineamento della barra delle applicazioni, widget, pulsante visualizzazione attività, termina attività, modalità scura, estensioni dei file, file nascosti, cronologia degli appunti, modalità di ricerca, secondi nell'orologio, ricerca Bing, menu contestuale classico |
| `Gaming.cs` | Modalità gioco, Game Bar, registrazione in background, accelerazione del mouse, ottimizzazioni a schermo intero, pianificazione GPU |
| `SystemFeatures.cs` | Bloc Num all'avvio, Modalità sviluppatore, percorsi lunghi, percentuale della batteria |

Ogni classe di categoria ha un attributo `[CustomizeCategory(PageType = typeof(SomePage))]` che la collega alla sua pagina dell'interfaccia.

### Passo per passo: un semplice interruttore di registro

Per un semplice interruttore acceso/spento basato sul registro, la classe base fa tutto il lavoro:

```csharp
private enum Sections { Taskbar, Widgets, Advanced }

[CustomizeSetting(
    Section = nameof(Sections.Taskbar),        // Groups settings in the UI
    Icon = SymbolRegular.AlignCenter24,         // From Wpf.Ui.Controls.SymbolRegular
    Recommendation = RecommendationState.On,    // On / Off / Depends / Experimental / None
    Condition = typeof(Windows11Condition)      // Optional compatibility condition
)]
public class TaskbarAlignment : BaseCustomizeSetting
{
    protected override IEnumerable<RegistryToggle> RegistryToggles =>
        [
            new()
            {
                Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                Name = "TaskbarAl",
                OnValues = [0],       // value(s) when toggle is ON
                OffValues = [1],      // value(s) when toggle is OFF
                DefaultValue = 1,     // value = default state (used when key missing)
            },
        ];

    // Declare what needs refreshing after this setting changes
    protected override CustomizeRefreshScope RefreshScope =>
        CustomizeRefreshScope.TaskbarSettings;
}
```

### Proprietà di RegistryToggle

| Proprietà | Tipo | Predefinito | Descrizione |
|---|---|---|---|
| `Path` | `string` | obbligatorio | Percorso completo della chiave di registro (ad es. `@"HKCU\Software\..."`) |
| `Name` | `string` | obbligatorio | Nome del valore di registro |
| `OnValues` | `IReadOnlyList<object?>` | `[1]` | Valori che rappresentano lo stato "attivo". `null` nell'elenco significa "chiave assente = attivo". |
| `OffValues` | `IReadOnlyList<object?>` | `[0]` | Valori che rappresentano lo stato "disattivo". `null` nell'elenco significa "chiave assente = disattivo". |
| `DefaultValue` | `object?` | `0` | Valore di stato predefinito quando la chiave manca (usato per il ripristino ai valori predefiniti). |
| `IsOptional` | `bool` | `false` | Se `true`, non è richiesto per il rilevamento dello stato. |
| `ValueKind` | `RegistryValueKind` | `DWord` | Tipo del valore di registro (DWord, String, ecc.). |

**Logica di rilevamento dello stato**: `GetState()` (in `BaseCustomizeSetting`) raccoglie tutti i `RegistryToggles` non facoltativi e restituisce `true` solo quando **ogni** interruttore richiesto corrisponde a uno dei suoi `OnValues`.

### Tipi di controllo

| Tipo | Visualizzato come | Usato per |
|---|---|---|
| `Toggle` | Interruttore acceso/spento | La maggior parte delle impostazioni (predefinito) |
| `Dropdown` | ComboBox | Scelta multipla (ad es. combinazione per il risparmio di energia, modalità della casella di ricerca, allineamento della barra delle applicazioni) |
| `Option` | Gruppo di pulsanti di opzione | Opzioni visive mutuamente esclusive (ad es. allineamento a sinistra/al centro) |
| `NumberInt` | Campo per numeri interi | Valori numerici (ad es. secondi) |
| `NumberFloat` | Campo per numeri decimali | Valori di precisione |
| `String` | Campo di testo | Testo libero |

Ridefinisci `ControlType` per cambiare il controllo dell'interfaccia:

```csharp
public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;
```

### Menu a discesa con opzioni

Le opzioni di un menu a discesa dichiarano un `RegistryBinding`, così la classe base può leggere automaticamente il valore attuale e scriverlo automaticamente alla selezione. Usa l'helper `Option()`:

```csharp
[CustomizeSetting(Section = nameof(Sections.Taskbar), Icon = SymbolRegular.AlignCenter24)]
public class TaskbarAlignment : BaseCustomizeSetting
{
    private const string RegPath =
        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string RegName = "TaskbarAl";

    public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;

    // Option(key, regPath, regName, value) reads its label from
    //   Customize.{Category}.{Feature}.Options.{key}
    protected override IReadOnlyList<SettingOption>? GetOptions() =>
        [Option("Center", RegPath, RegName, 1), Option("Left", RegPath, RegName, 0)];

    protected override CustomizeRefreshScope RefreshScope =>
        CustomizeRefreshScope.TaskbarSettings;
}
```

Per le opzioni che toccano **più** valori di registro, passa dei binding espliciti:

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

La classe base legge il valore attuale dai binding, mostra un ripiego **"Custom"** (o **"Not set"**), tenuto solo in memoria, quando il valore reale non corrisponde a nessuna opzione dichiarata, e scrive tutti i binding dell'opzione selezionata. Nel caso comune non serve un `ApplyAsync` personalizzato.

### Opzioni dinamiche (in base alla piattaforma)

Puoi mostrare le opzioni in modo condizionale in base alla versione di Windows:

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

### Logica personalizzata (ridefinire GetStateAsync / ApplyAsync)

Per le impostazioni che non sono semplici interruttori di registro (ad es. l'accelerazione del mouse combina 3 valori di registro):

```csharp
[CustomizeSetting(
    Section = nameof(Sections.Input),
    Icon = SymbolRegular.Cursor24,
    Recommendation = RecommendationState.Off
)]
public class MouseAcceleration : BaseCustomizeSetting
{
    private const string Path = @"HKCU\Control Panel\Mouse";

    // Watched paths let the UI auto-refresh when external changes occur
    protected override IReadOnlyList<string> GetWatchedRegistryPaths() => [Path];

    public override Task<bool> GetStateAsync()
    {
        return Task.Run(() =>
        {
            var reg = new RegistryService();
            var speed = reg.Read<string>(new RegistryItem(Path, "MouseSpeed"));
            var t1 = reg.Read<string>(new RegistryItem(Path, "MouseThreshold1"));
            var t2 = reg.Read<string>(new RegistryItem(Path, "MouseThreshold2"));
            return (int.TryParse(speed, out var s) && s != 0)
                || (int.TryParse(t1, out var a) && a != 0)
                || (int.TryParse(t2, out var b) && b != 0);
        });
    }

    public override async Task ApplyAsync(object? value, OpCall call)
    {
        var isOn = value is bool b && b;
        RegistryService.Write(new RegistryItem(Path, "MouseSpeed", isOn ? "1" : "0"), call);
        RegistryService.Write(new RegistryItem(Path, "MouseThreshold1", isOn ? "6" : "0"), call);
        RegistryService.Write(new RegistryItem(Path, "MouseThreshold2", isOn ? "10" : "0"), call);

        if (NeedsPostAction)
```

> Quando ridefinisci `ApplyAsync`, **devi** chiamare tu stesso `await ExecutePostActionAsync()` (protetto da `NeedsPostAction`). La classe base lo fa automaticamente solo per i percorsi predefiniti basati su `RegistryToggles` e sui binding dei menu a discesa.

### Rilevamento dello stato con ripetizione

Dopo aver applicato un valore, l'interfaccia chiama `GetStateWithRetryAsync()` (non `GetStateAsync()`). Questo metodo:

1. Legge lo stato fino a `maxRetries` volte (3 per impostazione predefinita), con `delayMs` (80 ms per impostazione predefinita) tra un tentativo e l'altro.
2. Ritorna quando due letture consecutive concordano sullo stesso valore (controllo di convergenza).
3. Esauriti i tentativi, ripiega sull'ultimo valore letto.

In questo modo l'interfaccia non mostra valori superati mentre il registro si assesta dopo una scrittura.

### Logica personalizzata con dipendenze esterne al registro

Per le impostazioni che richiedono l'estrazione di risorse incorporate (come sostituire le frecce dei collegamenti con un'icona vuota):

```csharp
public override async Task ApplyAsync(object? value)
{
    var isOn = value is bool b && b;
    if (isOn)
    {
        RegistryService.DeleteValue(new RegistryItem(Path, "29"));
    }
    else
    {
        var outputPath = Path.Combine(Shared.AssetsDirectory, nameof(Desktop), "blank.ico");
        EmbeddedResourceHelper.TryExtract("Icons.blank.ico", outputPath);
        RegistryService.Write(new RegistryItem(Path, "29", outputPath));
    }
    await ExecutePostActionAsync();
}
```

Usa `EmbeddedResourceHelper.TryExtract(resourceName, outputPath)` per estrarre su disco le risorse incorporate nell'assembly.

### Il sistema delle raccomandazioni

Ogni impostazione di personalizzazione può dichiarare una raccomandazione:

```csharp
[CustomizeSetting(..., Recommendation = RecommendationState.On)]
// Available: On, Off, Depends, Experimental, None
```

- **`On`**: si consiglia di attivarla, migliora il sistema
- **`Off`**: si consiglia di disattivarla, migliora il sistema
- **`Depends`**: dipende dalle esigenze/configurazione dell'utente
- **`Experimental`**: può essere instabile, usare con cautela
- **`None`** (predefinito): nessuna raccomandazione mostrata

Aggiungi una motivazione facoltativa tramite la chiave di localizzazione `Customize.{Category}.{Feature}.Recommendation.Reason`.

### Cosa ridefinire per ogni schema

| Scenario | Da ridefinire |
|---|---|
| Semplice interruttore di registro | `RegistryToggles` + `RefreshScope` |
| Più interruttori di registro (ad es. Modalità gioco: 2 valori) | `RegistryToggles` (elencali tutti) |
| Menu a discesa / opzioni | `ControlType` → `Dropdown` + `GetOptions()` con binding `Option(...)` |
| Logica a più valori (ad es. accelerazione del mouse: 3 valori di registro) | `GetStateAsync()` + `ApplyAsync()` + `GetWatchedRegistryPaths()` |
| Impostazione senza interazione con il registro | `GetStateAsync()` + `ApplyAsync()` (tutto personalizzato) |
| Comportamento di aggiornamento personalizzato | `RefreshScope` (solo flag) oppure `ExecutePostActionAsync()` (ridefinizione completa) |
| Rilevamento dello stato con convergenza | `GetStateWithRetryAsync()` (integrato: non ridefinirlo) |
| Opzioni dinamiche per versione di Windows | Ridefinisci `GetOptions()` con logica condizionale |
| Estrazione di risorse incorporate | `EmbeddedResourceHelper.TryExtract()` in un `ApplyAsync` personalizzato |
| Vincolo di compatibilità | `Condition = typeof(...)` sull'attributo `[CustomizeSetting]` |

### Creare una nuova categoria

1. Crea `Domain/Customize/Categories/YourCategory.cs`.
2. Implementa `ICustomizeCategory` con `[CustomizeCategory(PageType = typeof(YourPage))]`.
3. Aggiungi un membro all'enum `CustomizeOrder` in `Domain/UI/CustomizeOrder.cs`.
4. Crea la pagina XAML (una nuova classe in `UI/Pages/Customize/Categories/`).
5. La pagina si registra automaticamente tramite `services.AddAllCustomizeCategoryPages()` in `App.xaml.cs`.

### Chiavi di localizzazione per le impostazioni di personalizzazione

```
Customize.{CategoryName}.{SettingKey}.Name
Customize.{CategoryName}.{SettingKey}.Description
Customize.{CategoryName}.{SettingKey}.Options.{OptionKey}    (if using SettingOption)
Customize.{CategoryName}.{SettingKey}.Recommendation.Reason   (if Recommendation != None)
Customize.{CategoryName}.Section.{SectionName}                (for section headers)
```

---

# Il sistema delle condizioni

Le condizioni permettono di subordinare un'ottimizzazione o un'impostazione di personalizzazione a un controllo di compatibilità, così l'interfaccia può dire all'utente "questo non è supportato sul tuo sistema" invece di applicare qualcosa che non funzionerebbe.

### Concetti fondamentali

Le condizioni si trovano in `Domain/Conditions/` e sono valutate dalla classe statica `ConditionEvaluator` in `Services/Conditions/`.

| Elemento | Scopo |
|---|---|
| `ICondition` | Il contratto: `ConditionResult Evaluate(SystemInfo snapshot)`. Le implementazioni richiedono un costruttore pubblico senza parametri (vengono istanziate tramite reflection). |
| `ConditionBase` | Classe base facoltativa con funzioni di supporto condivise (ad es. `TryGetOsBuild` per leggere il numero di build tipizzato del sistema operativo). |
| `ConditionResult` | Esito: `Available`, `Unsupported(title, description)` o `Error()`. Il testo localizzato viene risolto in modo differito tramite provider. |
| `ConditionState` | `Available`, `Unsupported`, `Error`. |
| `ConditionValidation` | Convalida i metadati `Condition = typeof(...)` al momento del rilevamento, così le configurazioni errate falliscono subito all'avvio. |
| `WindowsBuilds` | Costanti dei numeri di build del sistema operativo (ad es. `Windows11`, `Windows11_24H2`). |

**Principio fail-open**: solo `Unsupported` blocca un elemento, e solo quando non è già applicato (o nascosto dall'utente). `Error` e uno snapshot non popolato non nascondono mai nulla: un rilevamento hardware incompleto non deve rimuovere opzioni che l'utente potrebbe ancora usare.

### Dichiarare una condizione

Entrambi gli attributi accettano una `Condition` facoltativa:

```csharp
// Ottimizzazione
[Optimization(Id = "...", Risk = OptimizationRisk.Safe,
    Tags = OptimizationTags.Privacy | OptimizationTags.System,
    Condition = typeof(Windows11_24H2OrGreaterCondition))]
public class DisableRecall : BaseOptimization { ... }

// Impostazione di personalizzazione
[CustomizeSetting(Section = ..., Icon = SymbolRegular.Grid24,
    Condition = typeof(Windows11Condition))]
public class TaskbarWidgets : BaseCustomizeSetting { ... }
```

### Condizioni integrate

Le condizioni pronte all'uso si trovano in `Domain/Conditions/BuiltIn/`: controlla quella cartella per l'elenco completo e aggiornato. Alcuni esempi:

| Condizione | Corrisponde a |
|---|---|
| `Windows10Condition` / `Windows11Condition` | Versione del sistema operativo in base al numero di build |
| `Windows11_24H2OrGreaterCondition` | Windows 11 24H2 (build 26100) o successivo |
| `CpuBrandCondition` / `GpuBrandCondition` | Produttore di CPU/GPU (Intel, AMD, NVIDIA) |
| `MinimumRamCondition` (base) / `SixteenGbRamCondition` | RAM minima installata |
| `RegistryKeyExistsCondition` | Esiste una chiave di registro |
| `ServiceExistsCondition` | Esiste un servizio di Windows |
| `RecallInstalledCondition` | Windows Recall è presente |

### Scrivere una condizione personalizzata

```csharp
public sealed class MyCondition : ConditionBase
{
    public override ConditionResult Evaluate(SystemInfo snapshot)
    {
        // ConditionBase.TryGetOsBuild legge il numero di build tipizzato
        if (TryGetOsBuild(snapshot, out var build) && build >= 22000)
            return ConditionResult.Available;

        return ConditionResult.Unsupported(
            () => Loc.Instance["Condition.MyCondition.Title"],
            () => Loc.Instance["Condition.MyCondition.Description"]);
    }
}
```

Linee guida:

- **Restituisci `Available`** quando il sistema supera il controllo; **`Unsupported(title, description)`** quando non lo supera.
- Usa `ConditionResult.Error()` (oppure lancia un'eccezione: `ConditionEvaluator` la intercetta e la converte in `Error`) per i guasti imprevisti. Gli errori non bloccano.
- Metti il testo rivolto all'utente dietro provider di localizzazione (`() => Loc.Instance[...]`), così al momento della lettura prevale la lingua corrente.
- Assegna alla classe un **costruttore pubblico senza parametri** (non aggiungerne nessuno, oppure uno vuoto esplicito).

### Come viene valutata

1. Il rilevamento chiama `ConditionValidation.Validate(...)` per confermare che il tipo dichiarato implementi `ICondition` e sia costruibile.
2. L'interfaccia chiama `ConditionEvaluator.Evaluate(conditionType, snapshot, logger)`, che mantiene in cache le istanze delle condizioni e non lancia mai eccezioni.
3. Gli elementi con esito `Unsupported` vengono mostrati in uno stato bloccato/non supportato (l'utente può nasconderlo per la sessione). Gli elementi già applicati non vengono mai bloccati di nuovo.

---

# Il sistema degli ambiti di aggiornamento

Quando un'impostazione di personalizzazione cambia stato, le diverse superfici di Windows richiedono strategie di aggiornamento differenti. L'enum `[Flags]` `CustomizeRefreshScope` consente di controllarlo in modo granulare.

### Flag disponibili

| Membro | Valore | Effetto | P/Invoke |
|---|---|---|---|
| `None` | `0` | Nessun aggiornamento | — |
| `Settings` | `1 << 0` | Trasmette `WM_SETTINGCHANGE` affinché le app rileggano il registro | `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE)` |
| `Associations` | `1 << 1` | Avvisa la shell che le associazioni dei file o la cache delle icone sono cambiate | `SHChangeNotify(SHCNE_ASSOCCHANGED)` |
| `Desktop` | `1 << 2` | Forza il ridisegno dell'elenco delle icone del desktop (`SysListView32`) | `LVM_REFRESH` + `LVM_UPDATE` |
| `Taskbar` | `1 << 3` | Trasmette un `WM_SETTINGCHANGE` diretto alla barra delle applicazioni ("TraySettings") | `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, "TraySettings")` |
| `PolicyUpdate` | `1 << 4` | Invia `SystemParametersInfo` con `SPIF_SENDCHANGE` per i parametri per utente | `SystemParametersInfo` |
| `Theme` | `1 << 5` | Trasmette `WM_THEMECHANGED` per le modifiche a tema e aspetto | `SendMessageTimeout(HWND_BROADCAST, WM_THEMECHANGED)` |
| `DesktopIconCache` | `1 << 6` | Commuta il valore di registro HideIcons e invia `WM_COMMAND 0x7402` al desktop | Lettura del registro + `SendMessage(Progman, WM_COMMAND)` |

### Combinazioni con nome

| Nome | Composizione | Caso d'uso |
|---|---|---|
| `Default` | `Settings \| Associations` | Impostazioni generali a livello di Esplora file |
| `DesktopIcons` | `Settings \| Desktop` | Mostrare/nascondere singole icone del desktop (Questo PC, Cestino) |
| `HideDesktopIcons` | `Settings \| DesktopIconCache` | Interruttore globale "Nascondi tutte le icone del desktop" |
| `TaskbarSettings` | `Settings \| Taskbar` | Allineamento della barra delle applicazioni, widget, visualizzazione attività, termina attività |
| `ExplorerView` | `Settings \| Associations \| PolicyUpdate` | Estensioni dei file, file nascosti, visualizzazione compatta |

### Come si propaga l'aggiornamento

```
Commutazione impostazione → BaseCustomizeSetting.ApplyAsync(value)
  ├─ Scrive i RegistryToggles (se presenti) o applica le associazioni dell'opzione selezionata
  ├─ Controlla NeedsPostAction (true se RefreshScope != None)
  └─ Task.Run → ExecutePostActionAsync()
       ├─ Controlla ciascun flag di CustomizeRefreshScope
       ├─ Chiama i metodi di SystemRefreshService (P/Invoke)
       └─ Notifiche Win32 inviate a Windows
```

Se esegui l'override di `ApplyAsync`, **devi** chiamare tu stesso `await ExecutePostActionAsync()` (vedi gli esempi sopra). La classe base lo fa automaticamente solo quando si usa l'applicazione predefinita basata su `RegistryToggles` o sulle associazioni del menu a discesa.

# Creare nuove funzionalità

Se vuoi aggiungere una nuova pagina o un nuovo strumento (ad es. un "Network Monitor"):

1. **Apri prima una Issue su GitHub**: descrivi la funzionalità, il caso d'uso e la progettazione. Attendi il parere dei maintainer.
2. **Ordine di implementazione**:

```csharp
// 1. Livello dei servizi in Services/UI o Services/System/YourService.cs
public class YourService(ILogger<YourService> logger) { ... }

// 2. ViewModel in UI/ViewModels/Pages/YourViewModel.cs
//    Estende ViewModel (che estende ObservableValidator + INavigationAware)

// 3. Pagina XAML in UI/Pages/YourPage.xaml (+ code-behind)

// 4. Registrazione come singleton in App.xaml.cs
services.AddSingleton<YourViewModel>();
services.AddSingleton<YourPage>();

// 4b. Le finestre di dialogo sono transient (nuova istanza a ogni apertura, supporta lingua/tema a runtime)
services.AddTransient<YourDialogViewModel>();
services.AddTransient<YourDialog>();
```

- ViewModel e pagine **devono** essere registrati come singleton in `App.xaml.cs`. Le finestre di dialogo **devono** essere transient.
- La navigazione è gestita da WPF UI (`INavigationService`). Le finestre di dialogo vengono risolte tramite `App.AppHost.Services.GetRequiredService<T>()` (vedi `MainWindow.xaml.cs` → `LegalDialog`).
- Segui gli schemi esistenti: guarda `DashboardPage`, `OptimizePage`, `BloatwarePage`, `DiskCleanupPage`, `ScheduledTasksPage`, `StartupManagerPage` e `LegalDialog` (ViewModel + registrazione transient) ecc.

### Schema di registrazione DI (da App.xaml.cs)

```csharp
// Pagine + ViewModel: una coppia per funzionalità (singleton)
services.AddSingleton<DashboardViewModel>();
services.AddSingleton<DashboardPage>();

services.AddSingleton<OptimizeViewModel>();
services.AddSingleton<OptimizePage>();

services.AddSingleton<SettingsViewModel>();
services.AddSingleton<SettingsPage>();

services.AddSingleton<BloatwareViewModel>();
services.AddSingleton<BloatwarePage>();

services.AddSingleton<DiskCleanupViewModel>();
services.AddSingleton<DiskCleanupPage>();

services.AddSingleton<StartupManagerViewModel>();
services.AddSingleton<StartupManagerPage>();

services.AddSingleton<ScheduledTasksViewModel>();
services.AddSingleton<ScheduledTasksPage>();

// Finestre di dialogo: transient (nuova istanza a ogni apertura)
services.AddTransient<LegalDialogViewModel>();
services.AddTransient<LegalDialog>();

// Personalizzazione
services.AddSingleton<CustomizeViewModel>();
services.AddSingleton<CustomizePage>();

// Registrazione automatica delle pagine (pagine di categoria tramite reflection)
services.AddAllCustomizeCategoryPages();   // esamina gli attributi [CustomizeCategory]
services.AddAllOptimizationPages();        // esamina gli attributi [OptimizationCategory]

// Manager
services.AddSingleton<ConfigManager>();
services.AddSingleton<RevertManager>();

// Servizi
services.AddSingleton<OptimizationRegistry>();
services.AddSingleton<CustomizeRegistry>();
services.AddSingleton<OptimizationService>();
services.AddSingleton<BloatwareService>();
services.AddSingleton<DiskCleanupService>();
services.AddSingleton<StartupManagerService>();
services.AddSingleton<SystemInfoService>();
services.AddSingleton<StreamService>();
services.AddSingleton<UpdaterService>();
services.AddSingleton<IRegistryWatcher, RegistryWatcher>();
```

> Questa è un'istantanea a scopo orientativo: la fonte di verità per le registrazioni attuali è `App.xaml.cs`. Nota anche le chiamate all'avvio: `RevertManager.RemoveOrphanedTempFiles(_logger)` (pulizia dei file `.tmp` obsoleti) e `WmiHelper.Initialize()`, oltre alla proprietà esposta `App.AppHost`, usata per risolvere le finestre di dialogo transient.

### Riferimento dei servizi di sistema

| Servizio | Scopo |
|---|---|
| `SystemInfoService` | Fornisce le `SystemInfo` (Windows, CPU, memoria, GPU, firmware, sicurezza, alimentazione, archiviazione) usate da `OptimizationContext` e dal sistema delle condizioni. |
| `StreamService` | Scarica risorse remote (ad es. file aggiornati delle combinazioni per il risparmio di energia). Si usa tramite `OptimizationContext.StreamService`. |
| `UpdaterService` | Controlla gli aggiornamenti nelle release di GitHub. Mostra l'avviso di aggiornamento nella Dashboard. |
| `RegistryWatcher` | Sorveglia le chiavi di registro per rilevare modifiche esterne e notifica all'interfaccia di aggiornarsi. Implementa `IRegistryWatcher`. |
| `BloatwareService` | Elenca i pacchetti AppX preinstallati e li classifica come Safe/Caution/Dangerous. |
| `DiskCleanupService` | Analizza i dischi alla ricerca di elementi da ripulire (file temporanei, cache, log). |
| `StartupManagerService` | Elenca e gestisce le applicazioni di avvio e le attività pianificate. |
| `ConditionEvaluator` | Punto di ingresso statico per valutare le condizioni di compatibilità (vedi [Il sistema delle condizioni](#il-sistema-delle-condizioni)). |

---

# Il sistema di ripristino

Ogni ottimizzazione applicata crea un file JSON in `%localappdata%\optimizerDuck\Revert\{optimizationId}.json`.

### Come funziona

```
ApplyAsync(progress, context)   ← context È l'OpCall (Changes + Logger + CancellationToken)
  │
  ├─ RegistryService.Write(item, context)            ← registra Change + RegistryRevertStep, restituisce OpResult
  ├─ await ServiceProcessService.ChangeServiceStartupTypeAsync(item, context)  ← registra Change + ServiceRevertStep
  ├─ await context.Shell.CMDAsync(cmd, context, revertCmd)  ← registra Change + ShellRevertStep
  │
  └─ return context.Changes.ToApplyResult();         ← ricavato dalle modifiche registrate

OptimizationService.ApplyAsync salva context.Changes tramite RevertManager.SaveRevertDataAsync().
```

### Registrazione delle modifiche

| Concetto | Scopo |
|---|---|
| `OpCall` | Contesto esplicito per singola operazione: `Changes`, `Logger`, `CancellationToken`. L'`OptimizationContext` passato ad `ApplyAsync` ne è uno: passalo direttamente. |
| `ChangeSet` | Raccoglitore thread-safe. I provider aggiungono elementi tramite `call.Changes.Add(key, name, description, ok, revert, error)`. |
| `OpResult` | Esito di una singola operazione (`Ok`, `Revert`, `Error`, `ErrorDetail`). Controlla `result.Ok`; registra nel log `result.Error`. |
| `context.Changes.ToApplyResult()` | Converte le modifiche registrate in `ApplyResult`. Qualsiasi successo (completo o parziale) è un successo; il fallimento totale riporta il primo errore. |

### Tipi di passaggio

| Tipo di passaggio | Cosa registra | Creato automaticamente da |
|---|---|---|
| **`RegistryRevertStep`** | Valore di registro originale prima della modifica | `RegistryService.Write()`, `DeleteValue()`, `CreateSubKey()`, `DeleteSubKeyTree()` (con `OpCall` esplicito) |
| **`ServiceRevertStep`** | Tipo di avvio originale del servizio | `ServiceProcessService.ChangeServiceStartupTypeAsync()` (con `OpCall` esplicito) |
| **`ScheduledTaskRevertStep`** | Stato originale dell'attività (abilitata/disabilitata) | `ScheduledTaskService.DisableTask()`, `EnableTask()` (con `OpCall` esplicito) |
| **`ShellRevertStep`** | Comando shell per annullare la modifica | `context.Shell.CMDAsync()`, `PowerShellAsync()`: passa un parametro `revertCommand` |
| **`UsbPowerRevertStep`** | Impostazioni di alimentazione USB (per dispositivo) | Ottimizzazioni relative all'USB (manualmente tramite `context.Changes.Add(...)`) |

### Aggiungere un comando di ripristino alle chiamate shell

Quando chiami `CMDAsync` o `PowerShellAsync`, puoi passare facoltativamente un `revertCommand`, che viene salvato per l'annullamento:

```csharp
// Il comando di ripristino "powercfg /h on" viene memorizzato per annullare questa modifica
await context.Shell.CMDAsync("powercfg /h off", context, "powercfg /h on");
```

### Formato dei dati di ripristino

```json
{
  "SchemaVersion": 1,
  "OptimizationId": "guid",
  "OptimizationName": "DisableTelemetry",
  "AppliedAt": "2026-06-02T12:00:00Z",
  "Steps": [
    { "Index": 1, "Type": "Registry", "Data": { "..." } },
    { "Index": 2, "Type": "Service", "Data": { "..." } }
  ]
}
```

Struttura compatta: ogni passaggio che porta con sé una compensazione viene salvato, ciascuno con un nuovo indice, senza buchi nulli. Viene salvato anche un passaggio che ha modificato il sistema e poi è fallito, così un'applicazione parziale resta annullabile. Una nuova applicazione accoda i passaggi; i passaggi recuperati con un nuovo tentativo vengono accodati tramite `AppendRevertStepAsync` (senza mai sovrascrivere).

### Dettagli fondamentali

- Lo **stato applicato** è dedotto dalla presenza del file su disco (`RevertManager.IsAppliedAsync(id)`).
- **Scritture atomiche**: `.tmp` tramite `FileStream(WriteThrough)` + fsync, poi `File.Replace()`, a prova di arresto anomalo. I file `.tmp` obsoleti vengono eliminati all'avvio.
- **Accesso concorrente**: blocchi `SemaphoreSlim` per file impediscono le race condition; timeout di 30 secondi. Le voci di blocco non vengono mai eliminate mentre sono in uso.
- **Il ripristino esegue i passaggi in ordine inverso** (l'ultimo applicato è il primo annullato).
- **Successo parziale**: il ripristino continua anche se alcuni passaggi falliscono. I passaggi falliti portano con sé azioni per ritentare.
- **Un passaggio che ha modificato il sistema conserva la sua compensazione**: un passaggio che scrive più di una destinazione deve allegare la compensazione ogni volta che una scrittura precedente è andata a buon fine, anche quando il passaggio termina con un fallimento. `ServiceProcessService` (flag di avvio automatico ritardato rifiutato dopo la scrittura del tipo di avvio) e `DisableUSBPowerSaving` (alcuni dispositivi modificati, uno rifiutato) sono i due provider che già lo fanno. Il motore salva ogni passaggio che porta una compensazione, quindi un passaggio fallito resta annullabile e l'esecuzione viene segnalata come successo parziale invece che come "nessuna modifica".
- **Registra una modifica solo quando hai scritto qualcosa**: un provider che ha trovato la macchina già corretta, una destinazione che non esiste o un rifiuto di Windows registra un salto, un esito non applicabile o un rifiuto, mai una modifica. Registrare una modifica per un passaggio che non ha scritto nulla è un difetto.
- **Nuovo tentativo**: `OptimizationService.RetryFailedStepsWithResultsAsync()` richiama `Retry` con un nuovo `OpCall`; i passaggi recuperati vengono accodati tramite `AppendRevertStepAsync`.
- **Verifica**: ogni passaggio di ripristino verifica il proprio effetto all'interno di `ExecuteAsync` (rilettura del registro, nuova interrogazione del servizio, nuovo controllo dell'attività). L'accesso negato è un fallimento; i tipi di passaggio sconosciuti falliscono in modo evidente invece di sparire.
- **Registro dei passaggi**: la deserializzazione dei passaggi di ripristino usa `_stepRegistry`, basato su reflection: i nuovi tipi di passaggio si registrano automaticamente implementando `IRevertStep` con un metodo statico `FromData(JObject)`.

> **Importante**: quando chiami i servizi provider (`RegistryService.Write`, `context.Shell.CMDAsync`, ecc. con l'`OpCall`), i passaggi di ripristino vengono registrati automaticamente. NON creare passaggi di ripristino manualmente, a meno che tu non stia implementando un provider personalizzato (come `UsbPowerRevertStep`, registrato tramite `context.Changes.Add(...)`).

---

# Test

I test usano **xUnit v3** e seguono un approccio di tipo integrazione con I/O reale.

### Schemi di test

| Schema | Dettaglio |
|---|---|
| **Nessuna libreria di mocking** | Tutti i sostituti di test sono classi scritte a mano che implementano interfacce |
| **I/O reale** | File system reale (file JSON di ripristino), registro reale (`HKCU\Software\TestOptimizerDuck*`), esecuzione reale di processi (CMD, PowerShell) |
| **Pulizia** | Usa `try/finally` o `IDisposable` per ripulire gli artefatti dei test |
| **Denominazione** | `{Method}_{Scenario}_{ExpectedResult}`, ad es. `ApplyAsync_Success_PersistsRevertDataFile` |
| **Logging** | Usa `NullLogger<T>.Instance` / `NullLoggerFactory.Instance` per i parametri di logging della DI |
| **Thread STA** | I test che coinvolgono componenti WPF devono usare la funzione di supporto `RunInStaThreadAsync` (thread STA + `TaskCompletionSource`) |

### Struttura dei test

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
    ├── OptimizationServices/
    └── ApplyRevertComprehensiveTests.cs
```

Rispecchia la struttura dell'app: i test per `Services/OptimizationServices/` vanno in `Services/OptimizationServices/`, i test per i modelli di dominio vanno nella sottocartella `Domain/` corrispondente.

### Eseguire i test

```bash
# Dopo la compilazione
dotnet test optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build

# Compilazione + test in un solo passaggio
dotnet test optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release

# Esegue un singolo test per nome
dotnet test optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build --filter "FullyQualifiedName~TestName"
```

### Integrazione con la CI

La pipeline di CI (`.github/workflows/ci.yml`) esegue:

```bash
dotnet restore optimizerDuck.slnx
dotnet build optimizerDuck.slnx --configuration Release --no-restore
dotnet test optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build --blame-hang --blame-hang-timeout 30s
```

I flag `--blame-hang --blame-hang-timeout 30s` assicurano che i test non restino bloccati per più di 30 secondi, aspetto fondamentale per i test di tipo integrazione che interagiscono con servizi reali di Windows.

### Scrivere test per i servizi provider

```csharp
public class MyOptimizationTests
{
    [Fact]
    public async Task ApplyAsync_Success_PersistsRevertDataFile()
    {
        var optimization = new TestOptimization
        {
            ApplyImpl = args =>
            {
                args.context.Changes.Add("Test", "Step 1", true);
            },
        };

        var service = CreateService();
        var result = await service.ApplyAsync(optimization, new Progress<ProcessingProgress>());

        Assert.Equal(OptimizationSuccessResult.Success, result.Status);
    }

    private static OptimizationService CreateService()
    {
        return new OptimizationService(
            new RevertManager(
                NullLogger<RevertManager>.Instance,
                new ShellService(new ProcessRunner(120000)),
                TimeProvider.System
            ),
            NullLoggerFactory.Instance,
            new SystemInfoService(NullLogger<SystemInfoService>.Instance),
            new StreamService(NullLogger<StreamService>.Instance),
            null!,
            new ShellService(new ProcessRunner(120000)),
            NullLogger<OptimizationService>.Instance
        );
    }
}
```

---

# Standard di codice

### Funzionalità del linguaggio

| Funzionalità | Usata? | Note |
|---|---|---|
| Namespace con ambito di file | Sì | `namespace X.Y;` |
| Espressioni di raccolta | Sì | `[]` per il vuoto, `[item1, item2]` per gli elenchi |
| Costruttori primari | Sì | Usati nei servizi e nei tipi semplici |
| Using impliciti | Sì | Abilitati nel `.csproj` |
| Tipi riferimento nullable | Sì | `<Nullable>enable</Nullable>`: gestisci correttamente i valori null |
| Metodi di estensione (`extension(T type)`) | Sì | Funzionalità di C# 13, usata in `OptimizationTagsToDisplay` |

### Convenzioni di denominazione

| Elemento | Convenzione | Esempio |
|---|---|---|
| Classi, enum, interfacce, metodi, proprietà | `PascalCase` | `RegistryService`, `ApplyAsync` |
| Campi privati | `_camelCase` | `_lastError` |
| Variabili locali, parametri | `camelCase` | `progress`, `serviceName` |
| Metodi asincroni | suffisso `*Async` | `ChangeServiceStartupTypeAsync`, `CMDAsync` |
| Costanti | `PascalCase` / `_PascalCase` | `MaxRetries` / `_defaultTimeout` |

### Formattazione

| Impostazione | Valore |
|---|---|
| Rientro | 4 spazi (niente tabulazioni) |
| Fine riga | LF |
| Codifica | UTF-8 |
| Lunghezza massima della riga | 100 caratteri |
| Spazi a fine riga | Rimossi |
| Riga vuota finale | Obbligatoria |
| Formattatore | **CSharpier**: esegui `csharpier format .` prima del commit (`csharpier check .` per verificare) |
| CA1416 | Disattivato tramite `.editorconfig`: tutto il codice è solo per Windows |

### Stile del codice

- **Nessuna stringa scritta direttamente nel codice**: usa sempre `Translations.KeyName` o `Loc.Instance["Key"]`
- **Commenta con parsimonia**: il codice esistente non ha quasi commenti. Non aggiungerne di superflui.
- **Preferisci le librerie esistenti** a nuove dipendenze.
- **Preferisci modifiche piccole e mirate** ai grandi refactoring.
- **Non fare mai il commit di percorsi specifici della macchina o di segreti.**

### Dependency injection

- Servizi, ViewModel e pagine sono registrati come singleton in `App.xaml.cs`.
- Usa l'iniezione tramite costruttore: `public class Foo(Bar bar, Baz baz)` o `public class Foo(ILogger<Foo> logger)`.
- `ShellService` + `ProcessRunner` sono singleton della DI. `RegistryService`, `ScheduledTaskService` e `ServiceProcessService` sono **statici**: chiamali direttamente. I passaggi di ripristino che eseguono comandi ricevono il servizio shell dell'app da `RevertManager` tramite `IRevertStep.ExecuteAsync(ShellService, ILogger)`, quindi il timeout configurato si applica anche all'annullamento.
- I sostituti di test sono scritti a mano (nessuna libreria di mocking).

### Gestione degli errori

| Livello | Prassi |
|---|---|
| **Ottimizzazioni** | Per i fallimenti dell'intera operazione restituisci `ApplyResult.False("reason")` invece di lanciare eccezioni. I fallimenti a livello di passaggio confluiscono automaticamente in `call.Changes` tramite `OpResult`. |
| **Servizi provider** | Usa try/catch attorno alle chiamate di sistema e registra gli errori nel log. Registra i passaggi falliti con azioni per ritentare. |
| **ViewModel** | Intercetta le eccezioni nei gestori dei comandi e mostra snackbar comprensibili per l'utente. |
| **Condizioni** | Restituisci `ConditionResult.Error()` o lancia un'eccezione: `ConditionEvaluator` la intercetta e la converte in `Error` (che non blocca mai). |
| **Da non fare** | Intercettare eccezioni che non sai gestire. Ignorare silenziosamente tutte le eccezioni. |

### Gestione globale degli errori

`App.xaml.cs` registra tre gestori globali delle eccezioni:

- `AppDomain.CurrentDomain.UnhandledException`: intercetta le eccezioni fatali
- `TaskScheduler.UnobservedTaskException`: intercetta le eccezioni non osservate dei task
- `DispatcherUnhandledException`: intercetta le eccezioni non gestite del thread dell'interfaccia

Tutti i dettagli degli arresti anomali vengono registrati in `%localappdata%\optimizerDuck\Crashes\crash_*.log`.

---

# Localizzazione

### File RESX

Tutte le stringhe rivolte all'utente si trovano in `Resources/Languages/Translations.resx` (l'inglese predefinito). In C# usa la classe fortemente tipizzata `Translations`, oppure `Loc.Instance["Key"]` per la ricerca dinamica.

- **Non modificare** direttamente `Translations.Designer.cs`: è generato automaticamente.
- Usa [ResXManager](https://marketplace.visualstudio.com/items?itemName=TomEnglert.ResXManager) (VS) o l'editor di risorse integrato di Rider.
- Conserva esattamente i parametri di formato come `{0}`, `{1}`.
- Mantieni le stringhe concise: alcune schede dell'interfaccia hanno limiti di larghezza.

### Lingue disponibili

L'app include **17 lingue** e l'elenco continua a crescere. Invece di elencarle qui (l'elenco diventerebbe obsoleto), controlla:

- **I file delle lingue**: `optimizerDuck/Resources/Languages/`, un `Translations.{locale}.resx` per lingua, più `Translations.resx` come inglese predefinito.
- **L'unica fonte di verità**: `Domain/UI/SupportedLanguages.cs`. `SupportedLanguages.All` è l'elenco ufficiale mostrato nell'interfaccia (usato da `SettingsViewModel` e `LegalDialogViewModel`). Non duplicare l'elenco.

### Aggiungere una nuova lingua

1. Crea `Translations.{locale}.resx` (ad es. `Translations.de-DE.resx`) con tutte le stesse chiavi di `Translations.resx`.
2. Registra la lingua in `Domain/UI/SupportedLanguages.cs`:

```csharp
new() { DisplayName = "Deutsch", Culture = new CultureInfo("de-DE") },
```

Impostazioni e finestre di dialogo la rilevano automaticamente tramite `SupportedLanguages.All`: non occorre aggiornare altri file.

### Cambio di lingua a runtime

L'app supporta il cambio di lingua senza riavvio (`Loc.Instance.ChangeCulture`). Buone prassi:

- Usa `Loc.Instance["Key"]` o `Loc.Instance["Key", arg0, arg1]` (che internamente esegue `string.Format`) per le stringhe C# che devono aggiornarsi a runtime.
- Salva la scelta tramite `ConfigManager.SetAsync(x => x.App.Language, cultureName)` con uno schema fire-and-forget + ripristino in caso di errore (vedi `SettingsViewModel` e `LegalDialogViewModel`).
- Per le finestre di dialogo che restano aperte durante il cambio di lingua, associa le proprietà di `ContentDialog` a `Loc.Instance`, così titolo e pulsanti si aggiornano in tempo reale:

```csharp
dialog.SetBinding(ContentDialog.TitleProperty,
    new Binding("[LegalDialog.Title]") { Source = Loc.Instance, Mode = BindingMode.OneWay });
dialog.SetBinding(ContentDialog.PrimaryButtonTextProperty,
    new Binding("[Button.Accept]") { Source = Loc.Instance, Mode = BindingMode.OneWay });
```

- Riutilizza `SupportedLanguages.All` per il selettore della lingua (`ComboBox` con `DisplayMemberPath="DisplayName"`, `SelectedValuePath="Culture.Name"`, `SelectedValue="{Binding SelectedCultureName}"`).
- Mostra un suggerimento discreto sul fatto che l'inglese è la versione più accurata: `LegalDialog.Language.Tip` / `LegalDialog.Theme.Tip`, con `Caption` + `Italic` + `TextFillColorTertiaryBrush`.

### Localizzazione delle finestre di dialogo

Le finestre di dialogo come `LegalDialog` sono `Transient` e ricreano il proprio `ViewModel` a ogni apertura. Caricano l'`App.Language`/`App.Theme` correnti in `InitializeOnceAsync` ed espongono `SelectedCultureName`/`CurrentApplicationTheme` per l'associazione bidirezionale. Il tema usa `ApplicationThemeManager.Apply` + `ThemeToIndexConverter`; l'icona di GitHub usa `ThemeToGitHubIconConverter` per le risorse chiare/scure.

### Regola sulle stringhe scritte nel codice

**Non scrivere mai stringhe direttamente nel codice**. Usa sempre:

```csharp
// Fortemente tipizzato (consigliato)
string title = Translations.Features_Desktop_Name;

// Con argomenti di formato: preferisci l'indicizzatore di Loc a string.Format
string msg = Loc.Instance["Dashboard.SystemInfo.Storage.DiskInfo", used, total, percent];

// Ricerca dinamica della chiave (per chiavi basate su convenzioni)
string title = Loc.Instance[$"Optimizer.{category}.{key}.Name"];
```

In XAML:

```xml
<!-- Senza argomenti -->
<ui:TextBlock Text="{ext:Loc Dashboard.Header.Title}" />

<!-- Con argomenti associati -->
<ui:TextBlock Text="{ext:Loc Dashboard.UpdateInfoBar.Message, {Binding ViewModel.LatestVersion}}" />

<!-- Associazione in tempo reale nelle finestre di dialogo (si aggiorna quando cambia Loc) -->
<ui:TextBlock Text="{ext:Loc LegalDialog.Intro.Title}" />
```

---

# Processo delle pull request

1. **Crea un branch da `master`**: non lavorare mai direttamente su master:

   ```bash
   git checkout -b feature/your-feature-name
   # oppure
   git checkout -b fix/issue-number
   ```

2. **Usa Conventional Commits per i commit**:

   | Prefisso | Quando usarlo |
   |---|---|
   | `feat:` | Nuove ottimizzazioni o funzionalità |
   | `fix:` | Correzioni di bug |
   | `refactor:` | Ristrutturazione del codice senza cambi di comportamento |
   | `docs:` | Aggiornamenti della documentazione |
   | `test:` | Aggiunta o correzione di test |
   | `i18n:` | Aggiornamenti delle traduzioni |
   | `chore:` | Manutenzione, configurazione di build, dipendenze |

3. **Prima del push, verifica**:

   ```bash
   # 1. Compilazione
   dotnet build optimizerDuck.slnx --configuration Release

   # 2. Test
   dotnet test optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build

   # 3. Formattazione
   csharpier format .

   # 4. Controlla lo stato di git: assicurati che siano in stage solo i file voluti
   git status
   git diff --cached
   ```

4. **Apri la PR**:
   - Descrivi **cosa** è cambiato e **perché**.
   - Se la tua PR modifica l'interfaccia, **includi uno screenshot**.
   - Collega le issue correlate: `Closes #42`.
   - Contrassegnala come bozza se il lavoro è ancora in corso.

5. **Revisione**: un maintainer la esaminerà. Accogli i commenti e rispondi con sollecitudine.

### Lista di controllo per la PR

- [ ] Il codice segue gli schemi esistenti (rilevamento, attributi, denominazione dei metodi asincroni)
- [ ] Chiavi di localizzazione aggiunte almeno in `Translations.resx`
- [ ] Condizioni dichiarate dove pertinente (vedi [Il sistema delle condizioni](#il-sistema-delle-condizioni))
- [ ] `dotnet build` va a buon fine (0 errori)
- [ ] `dotnet test` viene superato (tutti i test verdi)
- [ ] È stato eseguito `csharpier format .` (`csharpier check .` per verificare)
- [ ] Nessuna stringa scritta direttamente nel codice
- [ ] I passaggi di ripristino sono registrati correttamente (se applicabile)
- [ ] Le modifiche all'interfaccia includono uno screenshot

---

# Linee guida per le segnalazioni

- **Segnalazioni di bug**: usa il modello Bug Report. Includi i passaggi per riprodurre il problema, il comportamento atteso e quello effettivo, i log da `%localappdata%\optimizerDuck\optimizerDuck.log` e le specifiche del sistema.
- **Richieste di funzionalità**: descrivi il caso d'uso, il problema che risolve e come dovrebbe funzionare.
- **Suggerimenti di ottimizzazione**: includi percorsi di registro, nomi dei servizi o comandi da riga di comando. Collega la documentazione o fonti attendibili.
- **Domande**: usa GitHub Discussions o entra nel [server Discord](https://discord.gg/tDUBDCYw9Q).

---

# FAQ e risoluzione dei problemi

### La compilazione fallisce con errori "CA1416"

Il file `.editorconfig` disattiva CA1416. Se lo vedi ancora, assicurati di avere l'ultimo `.editorconfig` di master. Questo progetto è solo per Windows: non aggiungere protezioni `SupportedOSPlatform`.

### La mia ottimizzazione non compare nell'interfaccia

Lista di controllo:

- È una **classe pubblica annidata** all'interno di una classe di categoria?
- La classe di categoria implementa `IOptimizationCategory`?
- La classe dell'ottimizzazione estende `BaseOptimization`?
- Ha l'attributo `[Optimization(Id = "...", ...)]`?
- Le chiavi di localizzazione sono state aggiunte a `Translations.resx`?
- La categoria di ottimizzazione è stata precaricata? (Controlla `OptimizationRegistry.IsPreloaded`)
- Una `Condition` la sta bloccando? (Vedi la domanda successiva)

### La mia ottimizzazione/impostazione risulta "non supportata" (bloccata)

- Controlla la `Condition = typeof(...)` dichiarata sull'attributo.
- Conferma che il tipo della condizione implementi `ICondition`, sia concreto e abbia un costruttore pubblico senza parametri (`ConditionValidation` lo impone all'avvio).
- Ricorda che l'elemento viene bloccato solo quando **non** è già applicato; gli elementi applicati mostrano sempre la loro scheda normale.

### La mia impostazione di personalizzazione non compare

- Ha `[CustomizeSetting(Section = ..., Icon = ...)]`? (`Icon` è obbligatorio.)
- Il valore di `Section` è scritto correttamente?
- La classe di categoria usa il corretto attributo `[CustomizeCategory(PageType = ...)]`?
- Una `Condition` la sta bloccando?

### Nessun file con i dati di ripristino dopo i test

I test che controllano i dati di ripristino si aspettano i file in `%localappdata%\optimizerDuck\Revert\`. La pulizia dei test viene eseguita nei blocchi `finally`: assicurati che le asserzioni vengano eseguite prima della pulizia.

### L'interfaccia si blocca applicando un'ottimizzazione

Assicurati che il tuo `ApplyAsync` usi `async`/`await` per tutte le chiamate asincrone ai provider (`ChangeServiceStartupTypeAsync`, `CMDAsync`, `PowerShellAsync`). Se usi `Task.FromResult` o blocchi con `.Result` / `.Wait()`, il thread dell'interfaccia si congela.

### Come si genera un GUID?

```powershell
# PowerShell
[guid]::NewGuid()
```

```bash
# Riga di comando (se uuidgen è disponibile)
uuidgen
```

### Nell'interfaccia compaiono i nomi delle chiavi al posto delle traduzioni

Non hai aggiunto le chiavi di localizzazione a `Translations.resx`. Consulta la sezione [Localizzazione](#localizzazione) per gli schemi di chiavi previsti.

### Errore "No revert data" durante il ripristino

Controlla che il GUID `Id` dell'ottimizzazione non sia cambiato. I file di ripristino sono indicizzati per `Id`. Se rigeneri il GUID, le ottimizzazioni applicate in precedenza non avranno file di ripristino corrispondenti.

### Come si aggiunge un nuovo tipo di passaggio di ripristino?

1. Crea in `Domain/Revert/Steps/` una nuova classe che implementi `IRevertStep`.
2. Aggiungi un metodo statico `FromData(JObject data)` per la deserializzazione.
3. Il `_stepRegistry` di `RevertManager`, basato su reflection, la rileverà automaticamente.
4. Registrala tramite `call.Changes.Add(key, name, description, ok, revertStep)`, passando il tuo passaggio come parametro `revertStep`.

### Come gestisce l'app la protezione dagli arresti anomali?

- I file di ripristino usano scritture atomiche (`.tmp` + `File.Replace`).
- I log degli arresti anomali vengono scritti in `%localappdata%\optimizerDuck\Crashes\crash_*.log`.
- `WmiHelper.Initialize()` all'avvio registra la pulizia WMI in caso di terminazione anomala.
- `App.xaml.cs` registra 3 gestori globali delle eccezioni.

---

<div align="center">

## Riconoscimenti

I collaboratori con PR integrate sono elencati nelle note di rilascio. Se contribuisci in modo significativo a un modulo, puoi aggiungere un tag autore in cima all'intestazione del file.

---

## Licenza

Contribuendo a optimizerDuck accetti che i tuoi contributi siano concessi in licenza secondo la [Licenza GPL v3](../../LICENSE) del progetto.

---

<p><i>Grazie per contribuire a migliorare optimizerDuck.</i></p>

[![Contributors](https://contrib.rocks/image?repo=itsfatduck/optimizerDuck)](https://github.com/itsfatduck/optimizerDuck/graphs/contributors)

</div>
