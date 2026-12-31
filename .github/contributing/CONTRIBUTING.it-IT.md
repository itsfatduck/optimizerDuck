<div align="center">

<a href="https://optimizerduck.app/"><img src="../assets/optimizerDuck.png" alt="optimizerDuck Banner" title="optimizerDuck"/></a>

[English](../../CONTRIBUTING.md) | [日本語](CONTRIBUTING.ja-JP.md) | [Türkçe](CONTRIBUTING.tr-TR.md) | **Italiano**

[Per iniziare](#per-iniziare) • [Modi per contribuire](#modi-per-contribuire) • [Test](#test) • [Traduzioni](#traduzioni) • [Pull request](#pull-request) • [Licenza](#licenza)

</div>

# Introduzione

Grazie per il tuo contributo a **optimizerDuck**, uno strumento di ottimizzazione per Windows gratuito e open source, realizzato con WPF su .NET 10.

Puoi dare una mano in molti modi:

- Segnalando bug con passaggi chiari per riprodurli
- Proponendo nuove ottimizzazioni o funzionalità (apri prima una issue)
- Migliorando la documentazione e le guide
- Aggiungendo o correggendo traduzioni
- Contribuendo al codice: ottimizzazioni, impostazioni di personalizzazione, servizi, miglioramenti dell'interfaccia
- Scrivendo o revisionando test

Questa guida sintetizza i passaggi per iniziare. La [guida completa in inglese](../../CONTRIBUTING.md) descrive i servizi, le condizioni di compatibilità e il sistema di ripristino.

---

# Per iniziare

### 1. Configurazione dell'ambiente

| Requisito | Note |
|---|---|
| **Windows 10/11 x64 o ARM64** | L'app viene eseguita come amministratore e modifica il sistema: solo Windows |
| **.NET 10 SDK** | Scaricalo da [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) |
| **IDE** | [Visual Studio 2026](https://visualstudio.microsoft.com/) (carico di lavoro `.NET desktop development`), [JetBrains Rider](https://www.jetbrains.com/rider/) o VS Code + C# Dev Kit |
| **Git** | Controllo di versione |

Verifica la configurazione:

```powershell
dotnet --version
```

### 2. Fork e clone

Crea un fork su GitHub, sostituisci `<your-username>` con il tuo nome utente e clona il progetto con il sottomodulo dei controlli.

```powershell
git clone --recurse-submodules "https://github.com/<your-username>/optimizerDuck.git"
Set-Location -LiteralPath optimizerDuck
git remote add upstream https://github.com/itsfatduck/optimizerDuck.git
git checkout -b feature/your-feature-name
```

In un clone già esistente, controlla che non ci siano modifiche locali nel [sottomodulo optimizerDuck Controls](../../upstream/README.md) prima di eseguire `git submodule update --init --recursive` dopo un pull.

### 3. Ripristino e compilazione

Dalla radice del repository, esegui:

```powershell
dotnet restore optimizerDuck.slnx
dotnet build optimizerDuck.slnx --configuration Release --no-restore
```

Per avviare l'app usa `dotnet run --project optimizerDuck/optimizerDuck.csproj` da un terminale con privilegi di amministratore. Le modifiche applicate nell'app agiscono sul sistema Windows in uso.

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

# Panoramica dell'architettura

I percorsi delle funzionalità sono relativi a `optimizerDuck/`. Il progetto di test e il sottomodulo dei controlli si trovano nella radice del repository.

# Creare un'ottimizzazione

### Come funziona il rilevamento

All'avvio, `OptimizationRegistry.EnsurePreloadedAsync()` avvia il rilevamento su un thread in background:

1. `ReflectionHelper.FindImplementationsInLoadedAssemblies<IOptimizationCategory>()` trova tutte le classi di categoria.
2. Per ogni categoria cerca le **classi pubbliche annidate** che implementano `IOptimization`.
3. Ogni ottimizzazione viene istanziata, le viene assegnato `OwnerType` e i suoi metadati `[Optimization]` (compresa l'eventuale `Condition`) vengono convalidati: GUID `Id` malformati o duplicati falliscono subito qui, indicando la classe responsabile.
4. `OptimizationService.UpdateOptimizationStateAsync` verifica la presenza di backup durante il rilevamento. Un aggiornamento successivo controlla lo stato effettivo delle impostazioni tramite un’istantanea del sistema.
5. La pagina Ottimizza usa la stessa chiamata prima del binding. Se il rilevamento è già in corso, attende quell'esecuzione.

Per una nuova ottimizzazione, segui le [regole per la categoria](../../CONTRIBUTING.md#creating-an-optimization). Verifica i valori correnti prima di applicare la modifica e registra solo i passaggi necessari al ripristino. Se lo stato non è leggibile, non considerare la modifica già applicata.

# Creare un'impostazione di personalizzazione

Le impostazioni di personalizzazione sono controlli dell'interfaccia (interruttori, menu a discesa, campi numerici) che attivano o disattivano le impostazioni di Windows. Si trovano in `Domain/Customize/Categories/`.


Consulta gli esempi di [impostazioni di personalizzazione](../../CONTRIBUTING.md#creating-a-customize-setting) e scegli l'ambito di aggiornamento richiesto da Windows. Queste impostazioni non creano i backup della sezione Ottimizza.

# Test

```powershell
dotnet run --project optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build -- -longRunning 30
dotnet test optimizerDuck.slnx --no-build -c Release --filter-class "*OperationRunnerTests*"
```

Il progetto di test dei controlli è separato dalla soluzione. Se modifichi il sottomodulo, esegui anche:

```powershell
dotnet test --project upstream/wpfui/tests/Wpf.Ui.UnitTests/Wpf.Ui.UnitTests.csproj --configuration Release
```

Usa dati di prova isolati e rimuovili al termine del test. Per gli esempi consulta la [guida ai test](../../CONTRIBUTING.md#testing).

# Standard di codice

### Funzionalità del linguaggio

| Funzionalità | Usata? | Note |
|---|---|---|
| Namespace con ambito di file | Sì | `namespace X.Y;` |
| Espressioni di raccolta | Sì | `[]` per il vuoto, `[item1, item2]` per gli elenchi |
| Costruttori primari | Sì | Usati nei servizi e nei tipi semplici |
| Using impliciti | Sì | Abilitati nel `.csproj` |
| Tipi riferimento nullable | Sì | `<Nullable>enable</Nullable>`: gestisci correttamente i valori null |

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

# Traduzioni

Usa `Resources/Languages/Translations.resx` come riferimento. Mantieni invariati i nomi delle chiavi e i segnaposto come `{0}` e `{1}`. Controlla anche i testi nelle finestre di dialogo. Per aggiungere una lingua, segui le [istruzioni sulla localizzazione](../../CONTRIBUTING.md#localization).

```powershell
python .agents/skills/resx-translation/helpers/resx_audit.py optimizerDuck/Resources/Languages --check-designer --no-untranslated
```

# Pull request

Apri una pull request verso `master`. Descrivi il problema, la modifica e le verifiche eseguite. Se hai modificato l'interfaccia, allega uno screenshot privo di dati personali.

- [ ] Compilazione e test completati.
- [ ] È stato eseguito `csharpier format .` (`csharpier check .` per verificare)
- [ ] Nessuna stringa scritta direttamente nel codice
- [ ] I passaggi di ripristino sono registrati correttamente (se applicabile)

---

# Linee guida per le segnalazioni

- **Segnalazioni di bug**: indica la versione di Windows, come riprodurre il problema e il risultato atteso e osservato. Rimuovi dai log nomi utente, percorsi personali e identificativi dei dispositivi.
- **Richieste di funzionalità**: descrivi il caso d'uso, il problema che risolve e come dovrebbe funzionare.
- **Suggerimenti di ottimizzazione**: includi percorsi di registro, nomi dei servizi o comandi da riga di comando. Collega la documentazione o fonti attendibili.
- **Domande**: usa GitHub Discussions o entra nel [server Discord](https://discord.gg/tDUBDCYw9Q).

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
