<div align="center">

<a href="https://optimizerduck.app/"><img src="../assets/optimizerDuck.png" alt="optimizerDuck Afişi" title="optimizerDuck"/></a>

[English](../../CONTRIBUTING.md) | [日本語](CONTRIBUTING.ja-JP.md) | **Türkçe** | [Italiano](CONTRIBUTING.it-IT.md)

[Giriş](#introduction) • [Başlangıç](#getting-started) • [Mimariye Genel Bakış](#architecture-overview) • [Katkıda Bulunma Yolları](#ways-to-contribute) • [Optimizasyon Oluşturma](#creating-an-optimization) • [Özelleştirme Ayarı Oluşturma](#creating-a-customize-setting) • [Koşul Sistemi](#the-condition-system) • [Yenileme Kapsamı Sistemi](#the-refresh-scope-system) • [Yeni Özellikler Geliştirme](#building-new-features) • [Geri Alma Sistemi](#revert-system) • [Test Etme](#testing) • [Kodlama Standartları](#coding-standards) • [Yerelleştirme](#localization) • [Çekme İsteği Süreci](#pull-request-process) • [Sorun (Issue) Yönergeleri](#issue-guidelines) • [SSS ve Sorun Giderme](#faq--troubleshooting) • [Lisans](#license)

</div>

---

<h1 id="introduction">Giriş</h1>

**.NET 10 üzerinde WPF ile oluşturulmuş ücretsiz, açık kaynaklı bir Windows optimizasyon aracı** olan **optimizerDuck**'a katkıda bulunduğunuz için teşekkür ederiz.

Birçok şekilde yardımcı olabilirsiniz:

- Açık yeniden üretme adımlarıyla hataları bildirmek
- Yeni optimizasyonlar veya özellikler önermek (önce bir sorun açın)
- Dokümantasyonu ve kılavuzları geliştirmek
- Çeviriler eklemek veya düzeltmek
- Kod katkısında bulunmak: optimizasyonlar, özelleştirme ayarları, hizmetler, kullanıcı arayüzü iyileştirmeleri
- Test eklemek veya mevcut testleri gözden geçirmek

> **Burada yeni misiniz?** Önce [Başlangıç](#getting-started) bölümünü, ardından [Mimariye Genel Bakış](#architecture-overview) bölümünü okuyun. En yaygın iki kod katkısı [Optimizasyon Oluşturma](#creating-an-optimization) ve [Özelleştirme Ayarı Oluşturma](#creating-a-customize-setting) bölümleridir.

---

<h1 id="getting-started">Başlangıç</h1>

<h3 id="environment-setup">1. Ortam Kurulumu</h3>

| Gereksinim | Notlar |
|---|---|
| **Windows 10/11 x64 veya ARM64** | Uygulama sistem ayarlarını değiştirdiği için yönetici hakları gerektirir. |
| **.NET 10 SDK** | [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) adresinden indirin |
| **IDE** | [Visual Studio 2026](https://visualstudio.microsoft.com/) (`.NET masaüstü geliştirme` iş yükü), [JetBrains Rider](https://www.jetbrains.com/rider/) veya VS Code + C# Dev Kit |
| **Git** | Sürüm kontrolü |

Kurulumunuzu doğrulayın:

```bash
dotnet --version
# 10.x çıktısını vermelidir
```

<h3 id="fork-and-clone">2. Forklayın ve Klonlayın</h3>

```powershell
# Önce GitHub'da depoyu forklayın, ardından kendi çatalınızı klonlayın
git clone --recurse-submodules "https://github.com/<kullanici-adiniz>/optimizerDuck.git"
Set-Location -LiteralPath optimizerDuck

# Ana depo ile senkronize kalmak için upstream remote ekleyin
git remote add upstream https://github.com/itsfatduck/optimizerDuck.git

# Çalışmanız için bir dal oluşturun (asla master dalında çalışmayın)
git checkout -b feature/sizin-ozellik-adiniz
```

Mevcut bir klonda, pull işleminden sonra `git submodule update --init --recursive` komutunu çalıştırmadan önce [WPF UI alt modülündeki](../../upstream/README.md) yerel değişiklikleri kontrol edin.

<h3 id="restore-build-test">3. Geri Yükleme, Derleme ve Test</h3>

Komutları depo kökünde çalıştırın. Denetim kitaplığının test projesi `optimizerDuck.slnx` içinde yer almadığından bu testleri ayrı çalıştırın.

```powershell
# Bağımlılıkları geri yükle
dotnet restore optimizerDuck.slnx

# Derle (CI Release kullanır, Debug da çalışır)
dotnet build optimizerDuck.slnx --configuration Release --no-restore

# Uygulama testleri
dotnet run --project optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build -- -longRunning 30

# Denetim kitaplığı testleri
dotnet test --project upstream/wpfui/tests/Wpf.Ui.UnitTests/Wpf.Ui.UnitTests.csproj --configuration Release
```

Biçimlendirmeyi `csharpier check .` ile denetleyin. Değişiklikleri biçimlendirmek için `csharpier format .` kullanın.

Uygulamayı çalıştırmak için yönetici olarak açtığınız terminalde `dotnet run --project optimizerDuck/optimizerDuck.csproj` komutunu kullanın. Ayarları uyguladığınızda Windows yapılandırması değişir.

> Yeni NuGet bağımlılıkları eklerseniz, `dotnet restore` komutunu tekrar çalıştırın (sonraki derlemelerde `--no-restore` kullanabilirsiniz).

<h3 id="publishing">4. Yayımlama (yalnızca bakımcılar)</h3>

`publish.bat`, seçilen profille yayımlamadan önce uygulama testlerini çalıştırır. `--no-pause` ile betik bitince girdi beklemez. `--skip-tests` seçeneğini yalnızca aynı revizyonu test ettiyseniz kullanın.

```powershell
.\publish.bat portable x64
.\publish.bat single arm64 --no-pause
```

[Sürüm iş akışı](../../.github/workflows/release.yml) kaynak kodu, x64 ve ARM64 yürütülebilir dosyalarını paketler. Etiketin üç parçalı sürüm numarası [optimizerDuck.csproj](../../optimizerDuck/optimizerDuck.csproj) içindeki `Version` ve `FileVersion` ile eşleşmelidir. Yalnızca eksik dosyaları yükleyin. Yayımlanan dosyaların üzerine yazmayın. Düzeltmeler için yeni bir sürüm kullanın.

<h3 id="quick-start-checklist">5. Hızlı Başlangıç Kontrol Listesi</h3>

İlk katkınızdan önce:

- [ ] Depoyu forkladınız ve klonladınız
- [ ] `dotnet build` başarılı oldu (0 hata)
- [ ] [CI Entegrasyonu](#ci-integration-tr) bölümündeki uygulama ve denetim kitaplığı testleri geçti
- [ ] `csharpier format .` hatasız şekilde kodunuzu biçimlendiriyor (`csharpier check .` ile doğrulayın)
- [ ] Aşağıdaki [Mimariye Genel Bakış](#architecture-overview) bölümünü okudunuz

---

<h1 id="architecture-overview">Mimariye Genel Bakış</h1>

<h3 id="solution-structure">Çözüm Yapısı</h3>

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
│   │   ├── Execution/                      # OpCall, OpResult, ChangeSet — açık çağrı bağlamı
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
│   │   ├── Styles/                         # FluentDesign.xaml, NavigationViewOverride.xaml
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
├── optimizerDuck.Test/                     # xUnit v3 test project (InternalsVisibleTo)
└── upstream/wpfui/src/                     # Wpf.Ui, Wpf.Ui.Abstractions, Wpf.Ui.DependencyInjection
```

> **Yukarıdaki ağacı katı bir referans olarak almayın.** Bu bir haritadır, şartname değildir — klasörler ve dosyalar gelişir. Şüpheye düştüğünüzde gerçek klasörlere bakın. Bu bölümün sonundaki [Proje Yapısı](#project-structure) notuna da bakın.

<h3 id="key-design-decisions">Temel Tasarım Kararları</h3>

| Karar | Gerekçe |
|---|---|
| **Yansıma tabanlı keşif** | Güncellenecek DI kayıt dizisi yok. `ReflectionHelper.FindImplementationsInLoadedAssemblies<T>()` `optimizerDuck.*` derlemelerini tarar. Yeni optimizasyonlar/ayarlar otomatik keşfedilir. |
| **Sağlayıcı hizmetler** | Statik `RegistryService`, `ScheduledTaskService` ve `ServiceProcessService` metotlarına geçerli `OpCall` nesnesini iletin. `Shell` ve `PowerPlans` hizmetlerine `OptimizationContext` üzerinden erişin. Güç planı değişikliklerini `PowerPlanChanges` ile kaydedin. |
| **Dosya tabanlı geri alma takibi** | `%LocalAppData%\optimizerDuck\Revert\{id}.json` dosyası geri alma adımlarını tutar. Uygulama, Windows ayarlarının hâlâ hedeflenen değerlerle eşleşip eşleşmediğini denetlemek için güncel değerleri okur. |
| **Koşul sistemi (açık kalma)** | Optimizasyonlar ve ayarlar uyumluluk koşulları bildirebilir. Değerlendirme hataları asla bir öğeyi gizlemez — [Koşul Sistemi](#the-condition-system) bölümüne bakın. |
| **Entegrasyon tarzı testler** | Gerçek dosya sistemi, gerçek kayıt defteri (`HKCU\Software\TestOptimizerDuck*` altında), gerçek süreç yürütme. Mock kütüphanesi yok — yalnızca elle yazılmış test ikizleri. |
| **Asenkron işlemler** | Sağlayıcıların döndürdüğü görevleri `await` ile bekleyin. Metot `Task` döndürse bile engelleyici Windows çağrılarını arayüz iş parçacığı dışında çalıştırın. |
| **WMI yardımcısı** | `WmiHelper.Initialize()` önbellekteki WMI kapsamlarını `ProcessExit` sırasında temizleyen bir işleyici kaydeder. |
| **Bekleyen değişiklik takibi** | `App.HasPendingChanges`, kapanışta yeniden başlatma isteminin gösterilip gösterilmeyeceğini belirler. Hem uygulama hem de geri alma işlemi sistemi değiştirdiğinde bu bayrağı ayarlayabilir. |

<h3 id="project-structure">Proje Yapısı</h3>

[optimizerDuck.slnx](../../optimizerDuck.slnx), `optimizerDuck/` altındaki uygulamayı, `optimizerDuck.Test/` altındaki testleri ve [denetim kitaplığı alt modülündeki](../../upstream/README.md) üç projeyi içerir.

Dosya taşırken [optimizerDuck.csproj](../../optimizerDuck/optimizerDuck.csproj) içindeki kaynakları ve başvuruları denetleyin. [App.xaml.cs](../../optimizerDuck/App.xaml.cs) uygulamanın `Host` nesnesini oluşturur ve [ApplicationServiceCollectionExtensions.cs](../../optimizerDuck/ApplicationServiceCollectionExtensions.cs) içindeki `AddOptimizerApplication` metodunu çağırır.

---

<h1 id="ways-to-contribute">Katkıda Bulunma Yolları</h1>

| Katkı Türü | Açıklama | Nereden Başlamalı |
|---|---|---|
| **Yeni Optimizasyonlar** | Kayıt defteri ayarları, hizmet değişiklikleri, sistem ayarları | `Domain/Optimizations/Categories/*.cs` |
| **Yeni Özelleştirme Ayarları** | Windows ayarları için UI anahtarları (Oyun Modu, Fare Hızlandırma, Görev Çubuğu, vb.) | `Domain/Customize/Categories/*.cs` |
| **Yeni Koşullar** | Optimizasyon/ayarlar için uyumluluk kapıları (Windows sürümü, donanım, ...) | `Domain/Conditions/` |
| **Yeni Uygulama Özellikleri** | Yeni sayfalar, araçlar veya işlevler | Önce bir sorun açın |
| **Hata Düzeltmeleri** | Çökme düzeltmeleri, mantık hataları, UI sorunları | Herhangi bir yer |
| **Çeviriler** | Yeni diller veya mevcut çevirileri düzeltme | `Resources/Languages/Translations.*.resx` |
| **Dokümantasyon** | README, CONTRIBUTING vb. | `*.md` dosyaları |
| **Test Etme** | Mevcut veya yeni optimizasyonlar için test ekleme/gözden geçirme | `optimizerDuck.Test/` |

---

<h1 id="creating-an-optimization">Optimizasyon Oluşturma</h1>

<h3 id="how-discovery-works">Keşif Nasıl Çalışır</h3>

Başlangıçta `OptimizationRegistry.EnsurePreloadedAsync()` arka plan iş parçacığında keşfi başlatır:

1. `ReflectionHelper.FindImplementationsInLoadedAssemblies<IOptimizationCategory>()` her kategori sınıfını bulur.
2. Her kategori için `IOptimization` uygulayan **iç içe public sınıfları** tarar.
3. Her optimizasyon örneklenir, `OwnerType` atanır ve `[Optimization]` meta verisi (`Condition` dahil) doğrulanır.
4. `OptimizationService.UpdateOptimizationStateAsync` keşif sırasında yedekleri kontrol eder. Sonraki yenilemede sistemin anlık görüntüsünü kullanarak güncel ayarları denetler.
5. Optimize sayfası bağlamadan önce aynı yöntemi çağırır. Keşif sürüyorsa tamamlanmasını bekler.

Kategoriye iç içe bir `public` sınıf ekleyip `[Optimization]` özniteliğiyle işaretleyin. Keşif sırasında otomatik olarak kaydedilir.

<h3 id="optimization-categories">Optimizasyon Kategorileri</h3>

Kategoriler `Domain/Optimizations/Categories/` içinde, her dosyada bir kategori olacak şekilde bulunur. Kesin küme zamanla değişir — yetkili liste için o klasöre bakın. Bu yazı yazıldığı sırada kategoriler şunlardır:

| Dosya | Odak |
|---|---|
| `Performance.cs` | RAM ayarı, süreç önceliği, klavye gecikmesi, multimedya zamanlayıcı, erişilebilirlik kısayol tuşları |
| `SecurityAndPrivacy.cs` | Telemetri, hata raporlama, reklam kimliği, konum, etkinlik geçmişi, teslimat optimizasyonu vb. |
| `Gpu.cs` | AMD/NVIDIA/Intel kayıt defteri ayarları, güç durumları, saat geçitleme, ASPM, asenkron çevirme |
| `PowerManagement.cs` | Hazırda bekletme, Hızlı Başlatma, desteklenen USB kök hub’larında güç tasarrufu, özel güç planı |
| `BloatwareAndServices.cs` | OEM önceden yüklü uygulama engelleme, Windows hizmeti başlangıç türü optimizasyonu |
| `UserExperience.cs` | Menü gecikmesi, görsel efektler, Başlat menüsünde web araması ve Dosya Gezgini arama önerileri |
| `AI.cs` | Recall, Click To Do, Copilot, AI Fabric başlangıcı, Edge, Paint ve Not Defteri'ndeki yapay zekâ özellikleri |

Her kategori sınıfı, onu UI sayfasına bağlayan bir `[OptimizationCategory(typeof(SomePage))]` özniteliği taşır.

<h3 id="step-by-step-add-to-existing-category">Adım Adım: Mevcut Kategoriye Ekleme</h3>

1. [`Performance.ProcessPriority`](../../optimizerDuck/Domain/Optimizations/Categories/Performance.cs) örneğini izleyerek yeni sınıfa benzersiz bir GUID, risk düzeyi ve etiketler verin. Mevcut kimlikler yedekleri belirlediği için bunları değiştirmeyin.
2. Sabit hedefler için [`DeclarativeOptimization`](../../optimizerDuck/Domain/Optimizations/Models/DeclarativeOptimization.cs) sınıfından türetin. Gereken `RegistryItems`, `DeleteRegistryValues`, `Services` veya `ScheduledTasks` hedeflerini tanımlayın. Taban sınıf, değişiklikleri uygularken ve güncel durumu denetlerken aynı hedefleri kullanır.
3. Özel işlemler için `BaseOptimization` sınıfından türetin ve `ApplyAsync` ile `IsSystemAtTargetAsync` metotlarını aynı hedef ve seçeneklerle uygulayın. Durumu doğrulayamıyorsanız denetimden `null` döndürün. Yapılandırılabilir bir örnek için [`PowerManagement.DisableHibernateAndFastStartup`](../../optimizerDuck/Domain/Optimizations/Categories/PowerManagement.cs) sınıfına bakın.
4. `Metadata` içinde etkileri ve başlığı olan en az bir HTTPS kaynağını belirtin. Gerekiyorsa `RequiresRestart` değerini ayarlayın ve [yerelleştirme anahtarlarını](#localization-keys-optimization) ekleyin.
5. Desteklenen Windows derlemelerinde uygulama, tekrar uygulama, hata ve geri alma durumlarını test edin. Kimlikleri, meta verileri ve kullanıcıya gösterilen metinleri [OptimizationValidationTests](../../optimizerDuck.Test/Services/OptimizationValidationTests.cs) ile doğrulayın.

<h3 id="key-rules">Temel Kurallar</h3>

| Kural | Detay |
|---|---|
| **`Id` yeni bir GUID olmalı** | Geri alma dosyası adlandırma ve uygulanma durumu takibi için kullanılır. PowerShell'de `[guid]::NewGuid()` ile oluşturun. |
| **Taban sınıfı kullanın** | `BaseOptimization`, `Name`, `ShortDescription`, `RiskVisual` ve `TagDisplays` değerlerini sağlar. |
| **`OwnerType` otomatik atanır** | Keşif bunu ayarlar — kendiniz ayarlamayın. |
| **`OpCall` olarak `context` geçirin** | Kayıt defteri ve hizmet yazma işlemlerinde ilk bağımsız değişken olarak bağlamı geçirin. Örnek çağrı `RegistryService.Write(context, item)`. |
| **`context.Changes.ToApplyResult()` döndürün** | Sağlayıcının işlemlerini özetler. `OperationRunner` geri alma verilerini kaydetmeyi denedikten sonra nihai durumu belirler. |
| **İlerlemeyi bildirin** | UI diyaloğunu güncellemek için `progress.Report(new ProcessingProgress { ... })` kullanın. |
| **Tüm istisnaları yakalamayın** | `OperationRunner` istisnaları işler ve hatadan önce kaydedilen geri alma adımlarını saklamayı dener. |
| **Sağlayıcının geri alma adımlarını kullanın** | Sağlayıcılar sonuçları `context.Changes` içine kaydeder. Güç planı işlemlerini `PowerPlanChanges` ile kaydedin. |
| **`context.Logger` kullanın** | Önemli tanılama bilgileri için günlük kaydı sağlar. |
| **`context.Snapshot` kullanın** | `OptimizationContext.Snapshot` (`SystemInfo`) RAM, GPU, CPU, OS bilgisi verir. Koşullu mantık için kullanın. |
| **`context.StreamService` kullanın** | Uzak kaynaklar için ortak indirme hizmetini kullanın. Yerleşik güç planı uygulamayla birlikte gelir. |
| **Gerekirse `Condition` bildirin** | Windows sürümü veya donanımla kapılayın — [Koşul Sistemi](#the-condition-system) bölümüne bakın. |

<h3 id="available-service-providers">Mevcut Hizmet Sağlayıcılar</h3>

[Services/System/Primitives](../../optimizerDuck/Services/System/Primitives) altındaki statik sağlayıcılara aynı `OpCall` nesnesini iletin. Kabuk hizmetine `OptimizationContext.Shell` üzerinden erişin.

| Hizmet | Temel Metotlar | Neden Kullanılır |
|---|---|---|
| **`RegistryService`** | `Write(call, item)`, `Write(call, item1, item2)`, `ReadValue(item, logger)`, `Read<T>(item, logger)`, `DeleteValue(call, item)`, `CreateSubKey(call, item)`, `DeleteSubKeyTree(call, item)`, `KeyExists(item)`, `CleanupEmptyKeys(keys)` | Kayıt defterini okur ve değiştirir. Geri alma için önceki değerleri kaydeder. |
| **`context.Shell`** (`ShellService`) | `CMDAsync()`, `PowerShellAsync()` ve salt okunur sorgular için `QueryCMDAsync()` ile `QueryPowerShellAsync()` | Geri alma için `revertCommand` veya `IRevertStep` geçirin. Standart dışı çıkış kodları için `ShellPolicy` sınıfına bakın. |
| **`ScheduledTaskService`** | `DisableTask(call, path)`, `EnableTask(call, path)`, `GetTaskEnabledState(path)`, `DeleteTask(...)`, `GetAllTasks()`, `RegisterTask(...)`, `RunTask(...)`, `StopTask(...)` | Etkinleştirme ve devre dışı bırakma işlemlerinde geri alma adımı kaydedilebilir. Çalıştırma, durdurma, kaydetme ve silme işlemleri geri alınamaz. |
| **`ServiceProcessService`** | `ChangeServiceStartupTypeAsync(call, item)`, `ChangeServiceStartupTypeAsync(call, items)`, `GetStartupTypeAsync(name)` | Başlangıç türü sorgusuna erişim reddedilirse işlem başarısız olarak kaydedilir. Windows yazma isteğini başlangıç türü değişmeden reddederse sağlayıcı `Refused` kaydeder. Windows yazma sonrasında gecikmeli başlatma bayrağını reddederse başarısız adım önceki başlangıç türünü saklar. |
| **`PowerPlanService`** (DI singleton, yalın) + **`PowerPlanChanges`** (statik kenar kaydedici) | `GetActiveSchemeId()`, `ListSchemes()`, `SetActiveScheme()`, `SetSetting()`, `ImportSchemeAsync()`, `InstallSchemeAsync()` | id'leri doğrudan okuyun, yazmalarda yalnızca logger kullanın. Çok değerli dönüşler adlandırılmış record'tur (`ActivationResult`, `SettingWriteResult`, `SchemeRefResult`, `InstallResult`). Üyelere erişin, konumsal parçalama yapmayın. Tek `InstallAsync` çağrısı tek geri alma adımını kaydeder. |

> **Toplu çağrılar** için `RegistryService.Write(context, item1, item2)` ve `ServiceProcessService.ChangeServiceStartupTypeAsync(context, [item1, item2])` kullanabilirsiniz.

Yazma sonucuna göre karar verirken `OpResult` değerini kontrol edin. Durum denetiminde `Present`, `Missing` ve `Error` sonuçlarını ayırt etmek için `RegistryService.ReadValue(item)` kullanın. `Read<T>()` değer eksikse ya da okuma veya dönüştürme başarısız olursa varsayılan değeri döndürür.

```csharp
// Senkron kayıt defteri yazma — birden çok öğeyi tek seferde
RegistryService.Write(
    context,
    new RegistryItem(@"HKLM\...", "Value1", 1),
    new RegistryItem(@"HKLM\...", "Value2", 0)
);
RegistryService.DeleteValue(context, new RegistryItem(@"HKCU\...", "OldValue"));

await ServiceProcessService.ChangeServiceStartupTypeAsync(
    context,
    [new ServiceItem("DiagTrack", ServiceStartupType.Disabled),
     new ServiceItem("dmwappushservice", ServiceStartupType.Disabled)]);

// Geri alma komutunu önceki duruma göre belirleyin.
var result = await context.Shell.CMDAsync(command, context, revertCommand, ct: context.CancellationToken);
if (!result.Ok)
{
    context.Logger.LogError("Command failed: {Error}", result.Error);
    return context.Changes.ToApplyResult();
}

// Ham PowerShell sorgusu (değişiklik kaydetmez — salt okuma içindir)
var usbStates = await context.Shell.QueryPowerShellAsync(
    "Get-CimInstance -Namespace root\\wmi -ClassName MSPower_DeviceEnable",
    context.Logger,
    ct: context.CancellationToken);
```

<h3 id="handling-async">Asenkron İşlemleri Yönetme</h3>

Senkron kayıt defteri işlemi tamamlandığında `Task.FromResult(context.Changes.ToApplyResult())` döndürebilirsiniz. Sağlayıcı görev döndürüyorsa `await` ile bekleyin. Destekleyen metotlara `context.CancellationToken` iletin.

[Tek hizmet işleyen sürüm](../../optimizerDuck/Services/System/Primitives/ServiceProcessService.cs), Hizmet Denetim Yöneticisi’ni senkron çağırıp tamamlanmış bir görev döndürür. Toplu işlemde her hizmetten önce iptal isteği denetlenir.

<h3 id="new-category">Yeni Kategori Oluşturma</h3>

Yalnızca optimizasyonlarınız hiçbir mevcut kategoriye uymuyorsa. Aşırı spesifik kategorilerden kaçının.

1. `Domain/Optimizations/Categories/YourCategory.cs` oluşturun.
2. `IOptimizationCategory` uygulayın.
3. `[OptimizationCategory(typeof(YourPage))]` uygulayın — bir XAML sayfasına da ihtiyacınız olacak ([Yeni Özellikler Geliştirme](#building-new-features) bölümüne bakın).
4. Kategorinin doğru sıralanması için `Domain/UI/OptimizationCategoryOrder.cs` içindeki `OptimizationCategoryOrder` enum'una bir üye ekleyin.
5. XAML sayfası `ApplicationServiceCollectionExtensions.cs` içindeki `services.AddAllOptimizationPages()` ile otomatik kaydedilir.

<h3 id="helper-base-class">Optimizasyon Yardımcı Taban Sınıfı Oluşturma</h3>

Birden fazla optimizasyonda ortak olan işlemleri soyut bir ara sınıfta toplayın. [GpuRegistryOptimization](../../optimizerDuck/Domain/Optimizations/Categories/Gpu.cs), her GPU için kayıt defterindeki sınıf anahtarının yolunu PnP cihaz kimliğinden belirler. Yolu belirleyemediği GPU’ları atlar. Durum denetimi ve uygulama aynı `CreateItems(path)` metodunu kullanır. Yol belirlenemiyorsa denetim `null` döndürür.

<h3 id="localization-keys-optimization">Yerelleştirme Anahtarları</h3>

`Name` ve `ShortDescription` anahtarlarını ekleyin. Risk `Moderate` veya `Risky` ise ya da bir etki `ImpactDirection.TradeOff` yönündeyse `TradeOff` da gereklidir. Gerektiğinde `Progress` ve `Error` anahtarlarını ekleyin.

```
Optimizer.{CategoryName}.{OptimizationKey}.Name
Optimizer.{CategoryName}.{OptimizationKey}.ShortDescription
Optimizer.{CategoryName}.{OptimizationKey}.TradeOff
Optimizer.{CategoryName}.{OptimizationKey}.Progress.{CustomKey}
Optimizer.{CategoryName}.{OptimizationKey}.Error.{CustomKey}
```

Burada `CategoryName` = kategori sınıf adı (örn. `Performance`), `OptimizationKey` = iç içe sınıf adı.

> [!IMPORTANT]
> `Translations.resx` ve tüm çeviri dosyalarında anahtarlar ve yer tutucular eşleşmelidir.

---

<h1 id="creating-a-customize-setting">Özelleştirme Ayarı Oluşturma</h1>

Özelleştirme ayarları, Windows ayarlarını AÇIK/KAPALI duruma getiren UI kontrolleridir (anahtar düğmeler, açılır menüler, sayı girişleri). `Domain/Customize/Categories/` içinde bulunurlar.

<h3 id="customize-categories">Özelleştirme Kategorileri</h3>

[CustomizeRegistry](../../optimizerDuck/Services/Customize/CustomizeRegistry.cs) 47 ayarı altı sayfaya ayırır. Geçmiş kimlikleri, ayarı içeren türü de kullandığı için görev çubuğu ve Dosya Gezgini ayarlarını `Preferences.cs` içinde tutun. `Taskbar` ve `Explorer` bölümleri bu ayarların hangi sayfada görüneceğini belirler.

| Dosya | Odak |
|---|---|
| `Desktop.cs` | Masaüstü simgeleri (Bu PC, Geri Dönüşüm Kutusu, Ağ, Kullanıcı Dosyaları, Denetim Masası), genel göster/gizle, kısayol oku görünürlüğü |
| `Preferences.cs` | Kişiselleştirme, görev çubuğu ve Dosya Gezgini ayarlarının tanımları |
| `TaskbarSettings.cs` | Hizalama, düğme gruplama, widget, Görev Görünümü, arama ve saat ayarlarının sayfası |
| `FileExplorerSettings.cs` | Uzantıların, gizli dosyaların, kompakt görünümün ve başlangıç konumunun ayar sayfası |
| `Gaming.cs` | Oyun Modu, Oyun Çubuğu, arka plan kaydı, fare hızlandırma, tam ekran optimizasyonları, GPU zamanlaması |
| `SystemFeatures.cs` | Önyüklemede Num Lock, Geliştirici Modu, uzun yollar, pil yüzdesi |

Her kategori sınıfı, onu UI sayfasına bağlayan bir `[CustomizeCategory(PageType = typeof(SomePage))]` özniteliği taşır.

<h3 id="step-by-step-simple-registry-toggle">Adım Adım: Basit Kayıt Defteri Anahtarı</h3>

[`Preferences.TaskbarTaskViewButton`](../../optimizerDuck/Domain/Customize/Categories/Preferences.cs), Görev Görünümü düğmesini tek bir kayıt defteri değeriyle gösterir veya gizler.

1. `BaseCustomizeSetting` sınıfından türetin. `[CustomizeSetting]` içinde bölümü ve simgeyi belirtin.
2. `RegistryToggles` içinde yolu, değer adını, türünü ve açık/kapalı değerlerini tanımlayın. Bu örnekte `ShowTaskViewButton` yoksa düğme görünür kabul edilir.
3. Değişiklikten sonra gereken [yenileme kapsamını](#the-refresh-scope-system) seçin. Bu örnekte `CustomizeRefreshScope.TaskbarSettings` kullanılır.

<h3 id="registrytoggle-properties">RegistryToggle Özellikleri</h3>

| Özellik | Tür | Varsayılan | Açıklama |
|---|---|---|---|
| `Path` | `string` | zorunlu | Tam kayıt defteri anahtarı yolu (örn. `@"HKCU\Software\..."`) |
| `Name` | `string` | zorunlu | Kayıt defteri değer adı |
| `OnValues` | `IReadOnlyList<object?>` | `[1]` | Açık durumunu belirleyen değerlerdir. Liste `null` içeriyorsa eksik değer açık sayılır. |
| `OffValues` | `IReadOnlyList<object?>` | `[0]` | Kapalı durumu için kullanılan değerlerdir. Liste `null` içeriyorsa eksik değer kapalı sayılır. |
| `DefaultValue` | `object?` | `0` | Kayıt defteri değeri eksikse ve `OnValues` ile `OffValues` listelerinin hiçbirinde `null` yoksa kullanılır. |
| `IsOptional` | `bool` | `false` | Zorunlu anahtar varsa `true` işaretli öğeler durum denetiminin dışında kalır. |
| `ValueKind` | `RegistryValueKind` | `DWord` | Kayıt defteri değer türü (DWord, String, vb.). |

`BaseCustomizeSetting.GetStateAsync()` tüm zorunlu anahtarlar açıksa `true` döndürür. Tümü isteğe bağlıysa hepsini denetler. Liste boşsa `false` döndürür. Okunamayan bir değer okuma hatasına yol açar. `RegistryToggle.SetState` hedef listenin ilk değerini yazar. İlk değer `null` ise kayıt defteri değerini siler.

<h3 id="control-types">Kontrol Türleri</h3>

| Tür | Görüntülenen | Kullanım |
|---|---|---|
| `Toggle` | Aç/kapat anahtarı | Çoğu ayar (varsayılan) |
| `Dropdown` | `ComboBox` | Arama kutusu görünümü veya görev çubuğu hizalaması gibi tek seçimli ayarlar |
| `Option` | Yatay `ListBox` | Listeden tek seçim |
| `NumberInt` | `NumberBox` | Tam sayı |
| `NumberFloat` | `NumberBox` | Ondalık sayı |
| `String` | Metin girişi | Serbest biçimli metin |

[Düzenleyiciyi](../../optimizerDuck/UI/Pages/Customize/Categories/SettingEditors.xaml) seçmek için `ControlType` özelliğini geçersiz kılın. Taban sınıf anahtarları ve açılır menü bağlamalarını işler. Diğer türlerde değeri okuma ve uygulama mantığını yazın.

```csharp
public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;
```

<h3 id="dropdown-with-options">Seçenekli Açılır Menü</h3>

[`Preferences.TaskbarAlignment`](../../optimizerDuck/Domain/Customize/Categories/Preferences.cs) açılır menüsü `Windows11Condition` kullanır. `Option()` ile `Center` ve `Left` seçeneklerini `TaskbarAl` değerine bağlar. `Center` için `matchMissingAsDefault: true` belirtildiğinden değer eksikse ortalama seçilir. Etiket anahtarları `Customize.{Category}.{Feature}.Options.{key}` biçimindedir.

**Birden çok** kayıt defteri değerine dokunan seçenekler için açık bağlamalar geçirin:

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

Taban sınıf mevcut değeri bağlamalardan okur, canlı değer hiçbir bildirilen seçenekle eşleşmediğinde yalnızca bellek içi bir **"Özel"** (veya **"Ayarlanmadı"**) yedeği gösterir ve seçilen seçeneğin tüm bağlamalarını yazar. Yaygın durum için özel bir `ApplyAsync` gerekmez.

<h3 id="dynamic-options">Dinamik Seçenekler (Platforma Duyarlı)</h3>

[`SearchBoxTaskbarMode`](../../optimizerDuck/Domain/Customize/Categories/Preferences.cs), Windows 10 ve Windows 11 için farklı seçenekler ve değerler kullanır.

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

<h3 id="custom-logic-override">Özel Mantık (GetStateAsync / ApplyAsync'i Geçersiz Kılma)</h3>

[MouseAcceleration](../../optimizerDuck/Domain/Customize/Categories/Gaming.cs) anahtarın durumunu belirlemek için `MouseSpeed` değerini okur. `MouseSpeed` ile iki eşik değerini tek bir `RegistryService.Write(call, ...)` çağrısında yazar.

`ApplyAsync(object? value, OpCall call)` metodunu geçersiz kıldığınızda sağlayıcının `OpResult` sonucunu döndürün. `NeedsPostAction && call.Changes.HasConfirmedMutation` koşulu sağlanıyorsa `await ExecutePostActionAsync()` çağrısını yapın. Sonraki yazma işlemi başarısız olsa bile önceki bir değişikliğin yansıması için yenileme gerekebilir.

<h3 id="state-detection-retry">Yeniden Denemeli Durum Algılama</h3>

Yazma işleminden sonra `CustomizeItemViewModel`, `GetStateWithRetryAsync()` ile anahtarın durumunu 80 ms arayla en fazla üç kez okur. Ardışık iki okuma eşleşirse o değer kullanılır. Eşleşme olmazsa son deneme belirleyicidir. Son okuma başarısız olursa ayar yeniden okunabilene kadar arayüzde kullanılamaz. Açılır menüdeki seçili değer ayrı okunur.

<h3 id="non-registry-deps">Kayıt Defteri Dışı Bağımlılıklarla Özel Mantık</h3>

[ShortcutArrow](../../optimizerDuck/Domain/Customize/Categories/Desktop.cs) mevcut simge katmanını ve gömülü simgeyi denetler. Değer yalnızca yoksa yazılır. Mevcut değer ancak daha önce okunan değerle hâlâ eşleşiyorsa silinir. Yazma işleminden sonra sonucu Windows ayarını yeniden okuyarak doğrulayın.

<h3 id="recommendation-system">Öneri Sistemi</h3>

`[CustomizeSetting]` içinde `Recommendation` değerini belirtin. Örneğin `TaskbarWidgets`, `RecommendationState.Off` kullanır.

- **`On`**: AÇIK önerilir — sistemi iyileştirir
- **`Off`**: KAPALI önerilir — sistemi iyileştirir
- **`Depends`**: Kullanıcının özel ihtiyaçlarına/yapılandırmasına bağlıdır
- **`Experimental`**: Kararsız olabilir, dikkatli kullanın
- **`None`** (varsayılan): Öneri gösterilmez

Yerelleştirme anahtarıyla isteğe bağlı bir neden ekleyin: `Customize.{Category}.{Feature}.Recommendation.Reason`.

<h3 id="what-to-override-per-pattern">Desene Göre Geçersiz Kılınacaklar</h3>

| Senaryo | Geçersiz Kılma |
|---|---|
| Basit kayıt defteri anahtarı | `RegistryToggles` + `RefreshScope` |
| Birden çok kayıt defteri anahtarı (örn. Oyun Modu: 2 değer) | `RegistryToggles` (hepsini listeleyin) |
| Açılır menü / seçenekler | `ControlType` → `Dropdown` + `Option(...)` bağlamalarıyla `GetOptions()` |
| Çok değerli mantık (örn. fare hızlandırma: 3 değer) | `GetStateAsync()` + `ApplyAsync()` + `GetWatchedRegistryPaths()` |
| Kayıt defteri etkileşimi olmayan ayar | `GetStateAsync()` + `ApplyAsync()` (tamamen özel) |
| Özel yenileme davranışı | `RefreshScope` (yalnızca bayraklar) veya `ExecutePostActionAsync()` (tam geçersiz kılma) |
| Yakınsamalı durum algılama | `GetStateWithRetryAsync()` (yerleşik — geçersiz kılmayın) |
| Windows sürümüne göre dinamik seçenekler | `GetOptions()`'ı koşullu mantıkla geçersiz kılın |
| Gömülü kaynak çıkarma | Özel `ApplyAsync` içinde `EmbeddedResourceHelper.TryExtract()` |
| Uyumluluk kapısı | `[CustomizeSetting]` özniteliğinde `Condition = typeof(...)` |

<h3 id="create-a-new-customize-category">Yeni Kategori Oluşturma</h3>

1. `Domain/Customize/Categories/YourCategory.cs` oluşturun.
2. `[CustomizeCategory(PageType = typeof(YourPage))]` ile `ICustomizeCategory` uygulayın.
3. `Domain/UI/CustomizeOrder.cs` içindeki `CustomizeOrder` enum'una bir üye ekleyin.
4. XAML sayfasını oluşturun (`UI/Pages/Customize/Categories/` içinde yeni bir sınıf).
5. Sayfa `ApplicationServiceCollectionExtensions.cs` içindeki `services.AddAllCustomizeCategoryPages()` ile otomatik kaydedilir.

<h3 id="localization-keys-customize">Özelleştirme Ayarları için Yerelleştirme Anahtarları</h3>

```
Customize.{CategoryName}.{SettingKey}.Name
Customize.{CategoryName}.{SettingKey}.Description
Customize.{CategoryName}.{SettingKey}.Options.{OptionKey}    (SettingOption kullanılıyorsa)
Customize.{CategoryName}.{SettingKey}.Recommendation.Reason   (Recommendation != None ise)
Customize.{CategoryName}.Section.{SectionName}                (bölüm başlıkları için)
```

---

<h1 id="the-condition-system">Koşul Sistemi</h1>

Koşullar, bir optimizasyonu veya özelleştirme ayarını bir uyumluluk kontrolünün arkasına kapılamanıza olanak tanır; böylece UI, çalışmayacak bir şeyi uygulamak yerine "bu, sisteminizde desteklenmiyor" diyebilir.

<h3 id="core-concepts">Temel Kavramlar</h3>

Koşullar `Domain/Conditions/` içinde bulunur ve `Services/Conditions/` içindeki statik `ConditionEvaluator` tarafından değerlendirilir.

| Parça | Amaç |
|---|---|
| `ICondition` | Sözleşme: `ConditionResult Evaluate(SystemInfo snapshot)`. Uygulamaların public parametresiz yapıcıya ihtiyacı vardır (yansıma ile örneklenirler). |
| `ConditionBase` | Paylaşılan yardımcılara sahip isteğe bağlı taban sınıf (örn. OS derleme numarası ayrıştırmak için `TryGetOsBuild`). |
| `ConditionResult` | Sonuç: `Available`, `Unsupported(title, description)` veya `Error()`. Yerelleştirilmiş metin sağlayıcılar üzerinden tembel çözülür. |
| `ConditionState` | `Available`, `Unsupported`, `Error`. |
| `ConditionValidation` | Keşif sırasında `Condition = typeof(...)` meta verisini doğrular; yanlış yapılandırmalar başlangıçta hızlıca başarısız olur. |
| `WindowsBuilds` | OS derleme numarası sabitleri (örn. `Windows11`, `Windows11_24H2`). |

Yalnızca `Unsupported` işlemi engeller. `Error` durumunda ayar kullanılabilir. Anlık görüntü henüz dolmamışsa `ConditionEvaluator` değerlendirmeyi atlar. Optimize Et bölümünde uygulanan veya yedeği bulunan öğeler geri alma için erişilebilir kalır. Özelleştir bölümünde desteklenmeyen ayarlar düzenlenemez.

<h3 id="declaring-a-condition">Koşul Bildirme</h3>

`Condition` değerini `[Optimization]` veya `[CustomizeSetting]` üzerinde belirtin. [`DisableRecall`](../../optimizerDuck/Domain/Optimizations/Categories/AI.cs) için `RecallInstalledCondition`, [`TaskbarWidgets`](../../optimizerDuck/Domain/Customize/Categories/Preferences.cs) için `Windows11Condition` kullanılır.

<h3 id="built-in-conditions">Yerleşik Koşullar</h3>

Hazır koşullar `Domain/Conditions/BuiltIn/` içinde bulunur — tam ve güncel liste için o klasöre bakın. Örnekler:

| Koşul | Eşleştiği |
|---|---|
| `Windows10Condition` / `Windows11Condition` | Derleme numarasına göre OS sürümü |
| `Windows11_24H2OrGreaterCondition` | Windows 11 24H2 (derleme 26100) veya üstü |
| `CpuBrandCondition` / `GpuBrandCondition` | CPU/GPU satıcısı (Intel, AMD, NVIDIA) |
| `MinimumRamCondition` (taban) / `SixteenGbRamCondition` | Minimum kurulu RAM |
| `RegistryKeyExistsCondition` | Bir kayıt defteri anahtarının varlığı |
| `ServiceExistsCondition` | Bir Windows hizmetinin varlığı |
| `RecallInstalledCondition` | Windows Recall'ın varlığı |

<h3 id="writing-a-custom-condition">Özel Koşul Yazma</h3>

```csharp
public sealed class MyCondition : ConditionBase
{
    public override ConditionResult Evaluate(SystemInfo snapshot)
    {
        // ConditionBase.TryGetOsBuild "22631.xxxx" -> 22631 olarak ayrıştırır
        if (TryGetOsBuild(snapshot, out var build) && build >= 22000)
            return ConditionResult.Available;

        return ConditionResult.Unsupported(
            () => Loc.Instance["Condition.MyCondition.Title"],
            () => Loc.Instance["Condition.MyCondition.Description"]);
    }
}
```

Yönergeler:

- Sistem geçtiğinde **`Available`**; geçmediğinde **`Unsupported(title, description)`** döndürün.
- Beklenmeyen hatalar için `ConditionResult.Error()` kullanın (veya fırlatın — `ConditionEvaluator` yakalar ve `Error`'a eşler). Hatalar engellemez.
- Kullanıcıya dönük metni yerelleştirme sağlayıcılarının arkasına koyun (`() => Loc.Instance[...]`), böylece okuma sırasında güncel kültür kazanır.
- Sınıfa bir **public parametresiz yapıcı** verin (hiç eklemeyin veya açık boş bir yapıcı ekleyin).

<h3 id="how-conditions-evaluated">Nasıl Değerlendirilir</h3>

1. Keşif, bildirilen türün `ICondition` uyguladığını ve oluşturulabilir olduğunu doğrulamak için `ConditionValidation.Validate(...)` çağırır.
2. UI, `ConditionEvaluator.Evaluate(conditionType, snapshot, logger)` çağırır; bu, koşul örneklerini önbelleğe alır ve asla fırlatmaz.
3. Arayüz, sonuca göre düzenlemeyi engeller. Yedeği olan optimizasyonlarda [geri alma](#revert-system) seçeneğini erişilebilir tutun.

---

<h1 id="the-refresh-scope-system">Yenileme Kapsamı Sistemi</h1>

Bir özelleştirme ayarı durum değiştirdiğinde, farklı Windows yüzeyleri farklı yenileme stratejilerine ihtiyaç duyar. `CustomizeRefreshScope` `[Flags]` enum'u bunu ayrıntılı olarak kontrol eder.

<h3 id="available-flags">Mevcut Bayraklar</h3>

| Üye | Değer | Etki | P/Invoke |
|---|---|---|---|
| `None` | `0` | Yenileme yok | — |
| `Settings` | `1 << 0` | Uygulamalar kayıt defterini yeniden okusun diye `WM_SETTINGCHANGE` yayınla | `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE)` |
| `Associations` | `1 << 1` | Dosya ilişkilendirmelerinin veya simge önbelleğinin değiştiğini kabuğa bildir | `SHChangeNotify(SHCNE_ASSOCCHANGED)` |
| `Desktop` | `1 << 2` | Masaüstü simge listesinin (`SysListView32`) yeniden çizilmesini zorla | `LVM_REFRESH` + `LVM_UPDATE` |
| `Taskbar` | `1 << 3` | Görev çubuğu hedefli `WM_SETTINGCHANGE` ("TraySettings") yayınla | `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, "TraySettings")` |
| `PolicyUpdate` | `1 << 4` | Kullanıcı başına parametreler için `SPIF_SENDCHANGE` ile `SystemParametersInfo` it | `SystemParametersInfo` |
| `Theme` | `1 << 5` | Tema/görsel ayarlar için `WM_THEMECHANGED` yayınla | `SendMessageTimeout(HWND_BROADCAST, WM_THEMECHANGED)` |
| `DesktopIconCache` | `1 << 6` | `HideIcons` değerini okur ve görünürlük farklıysa `WM_COMMAND 0x7402` gönderir | `SendMessageTimeout` |

<h3 id="named-composites">Adlandırılmış Bileşimler</h3>

| Ad | Bileşim | Kullanım |
|---|---|---|
| `Default` | `Settings \| Associations` | Genel gezgin düzeyi ayarlar |
| `DesktopIcons` | `Settings \| Desktop` | Bireysel masaüstü simgelerini göster/gizle (Bu PC, Geri Dönüşüm Kutusu) |
| `HideDesktopIcons` | `Settings \| DesktopIconCache` | Genel "Tüm masaüstü simgelerini gizle" anahtarı |
| `TaskbarSettings` | `Settings \| Taskbar` | Görev çubuğu hizalaması, widget'lar, görev görünümü, görevi sonlandır |
| `ExplorerView` | `Settings \| Associations \| PolicyUpdate` | Dosya uzantıları, gizli dosyalar, kompakt görünüm |

<h3 id="how-refresh-flows">Yenileme Akışı</h3>

1. `BaseCustomizeSetting.ApplyAsync(value, call)` anahtarları veya seçilen seçeneğin bağlamalarını uygular.
2. `NeedsPostAction && call.Changes.HasConfirmedMutation` koşulunda `await ExecutePostActionAsync()` çağrısını yapar. Sonraki yazma başarısız olsa bile önceki değişikliğin yansıması için yenileme gerekebilir.
3. Varsayılan uygulama, `RefreshScope` değerine göre `SystemRefreshService` metotlarını çağırır.

`ApplyAsync` metodunu geçersiz kılıp taban sınıfı çağırmıyorsanız `await ExecutePostActionAsync()` öncesinde aynı koşulu denetleyin.

---

<h1 id="building-new-features">Yeni Özellikler Geliştirme</h1>

Yeni bir sayfa veya araç eklemek istiyorsanız (örn. bir "Ağ Monitörü"):

1. **Önce bir GitHub Sorunu açın** — özelliği, kullanım durumunu ve tasarımı açıklayın. Bakımcı geri bildirimini bekleyin.
2. Windows işlemlerini `Services/UI/` veya `Services/System/` altındaki uygun hizmete ekleyin. Değişiklikleri `OperationRunner` üzerinden yürütün.
3. `UI/ViewModels/Pages/` altına bir görünüm modeli ekleyin. [ViewModel](../../optimizerDuck/UI/ViewModels/ViewModel.cs) taban sınıfı `LocalizedObject` sınıfından türetilmiştir ve `INavigationAware` arayüzünü uygular.
4. `UI/Pages/` altına XAML sayfasını ve kod dosyasını ekleyin. Görünüm modelini yapıcıya geçirin.

<h3 id="di-registration-pattern">DI Kayıt Deseni</h3>

Sayfayı ve görünüm modelini [`AddOptimizerApplication`](../../optimizerDuck/ApplicationServiceCollectionExtensions.cs) içinde singleton olarak kaydedin. Gezinme için `INavigationService` kullanın. Optimize Et ve Özelleştir kategori sayfaları otomatik kaydedilir.

Aracı kenar çubuğunda göstermek için [`MainWindow.xaml`](../../optimizerDuck/UI/Windows/MainWindow.xaml) dosyasına bir gezinme öğesi ekleyin ve `TargetPageType` özelliğini yeni sayfaya ayarlayın.

```csharp
services.AddSingleton<StartupManagerService>();
services.AddSingleton<StartupManagerViewModel>();
services.AddSingleton<StartupManagerPage>();

services.AddTransient<LegalDialogViewModel>();
services.AddTransient<optimizerDuck.UI.Dialogs.LegalDialog>();
```

[MainWindow](../../optimizerDuck/UI/Windows/MainWindow.xaml.cs) her açılışta yeni bir `LegalDialog` örneği alır. `ChangeSet` gibi işleme özgü durumu DI içine kaydetmeyin.

<h3 id="system-services">Sistem Hizmetleri Referansı</h3>

| Hizmet | Amaç |
|---|---|
| `SystemInfoService` | `OptimizationContext` ve koşul sisteminin kullandığı `SystemInfo`'ı (CPU, RAM, GPU, OS, disk) sağlar. |
| `StreamService` | `TryDownloadAsync()` metoduna `OptimizationContext.StreamService` üzerinden erişilir. Yerleşik güç planı gömülü bir kaynaktan alınır. |
| `UpdaterService` | Güncellemeler için GitHub sürümlerini kontrol eder. Dashboard'da güncelleme istemi gösterir. |
| `RegistryWatcher` | Kayıt defteri anahtarlarını dış değişiklikler için izler ve UI'ya yenileme bildirir. `IRegistryWatcher` uygular. |
| `BloatwareService` | AppX paketlerini listeler ve `Safe`, `Caution` veya `Unknown` olarak sınıflandırır. |
| `DiskCleanupService` | Diskleri temizlik fırsatları için tarar (geçici dosyalar, önbellekler, günlükler). |
| `StartupManagerService` | Başlangıç uygulamalarını ve zamanlanmış görevleri listeler ve yönetir. |
| `ConditionEvaluator` | Uyumluluk koşullarını değerlendirmek için statik giriş noktası ([Koşul Sistemi](#the-condition-system) bölümüne bakın). |

---

<h1 id="revert-system">Geri Alma Sistemi</h1>

`OperationRunner` optimizasyonların geri alma adımlarını `%LocalAppData%\optimizerDuck\Revert\{optimizationId}.json` dosyasına kaydeder. Atlanan veya geri alınamayan adımlar dosyaya eklenmez. Özelleştirme ve araç işlemlerinde bu kayıt özelliği devre dışıdır.

<h3 id="how-it-works-tr">Nasıl Çalışır</h3>

1. `OptimizationService.ApplyAsync`, `RevertPersistence.Enabled` ile bir `OperationRequest` gönderir. `OperationRunner` ilgili kimliğin kilidini alır. Sağlayıcıyı çağırmadan önce yedeğe ve geçici dosyaya erişimi kontrol eder.
2. Sağlayıcılar sonuçları `context.Changes` içine kaydeder. Sonraki bir işlem başarısız olsa bile tamamlanan yazma işleminin geri alma adımını koruyun.
3. `OperationRunner` sonucu bildirmeden önce bu adımları `RevertManager.SaveRevertDataAsync` ile kaydetmeyi dener. İstisna veya iptal öncesindeki kısmi değişiklikler de buna dahildir. Kayıt başarısız olursa hata sonuçta görünür ve o çalışma için yeniden deneme devre dışı kalır.

<h3 id="call-context-tr">Çağrı Bağlamı (`OpCall` / `ChangeSet` / `OpResult`)</h3>

| Parça | Amaç |
|---|---|
| `OpCall` | Her işlem için `Changes`, `Logger` ve `CancellationToken` sağlar. `ApplyAsync` metoduna iletilen `OptimizationContext`, bunlara `Snapshot`, `StreamService`, `Shell`, `PowerPlans` ve `Options` ekler. |
| `ChangeSet` | İş parçacığı güvenli değişiklik koleksiyonu. Geri alınabilen adımları `call.Changes.Add(name, description, ok, revert, error)` ile kaydedin. |
| `OpResult` | Tek işlemin sonucu. `Ok` değerini denetleyin ve başarısızlık durumunda `Error` değerini günlüğe yazın. |
| `Change` | Tek bir adımın kaydı. İşlem sırasındaki `Index` ve geri alma dosyasındaki `Index` ayrı ayrı atanır. |
| `context.Changes.ToApplyResult()` | Kayıt yoksa veya en az bir adım başarılıysa başarı döndürür. Tüm adımlar başarısızsa ilk kullanılabilir hata iletisini veya varsayılan iletiyi içerir. |

Başarısız adımı `call.Changes` içine kaydedin ve başarısız bir `OpResult` döndürün. Aynı hata için ayrıca istisna fırlatmayın. `Retry` işlevini yalnızca adımı tekrarlamak güvenliyse tanımlayın ve bu işleve verilen yeni `OpCall` nesnesini kullanın. Yeniden denemeleri `OptimizationService` yönetir. Optimizasyondan doğrudan `RevertManager` çağırmayın.

Hedef değer zaten ayarlıysa `Skip`, hedef yoksa `NotApplicable`, Windows yazma isteğini reddeder ve değişiklik yapılmazsa `Refused` kaydedin. Çalışmanın tüm adımları bu türlerdense sonuç `NothingToDo` olur. Değişiklik yapılmadan hata oluşursa sonuç `Failed` olur. Geri alınamayan değişiklikleri `Irreversible` olarak kaydedin. Uygulama **Ayrıntılar ve geçmiş** için `%LocalAppData%\optimizerDuck\History\{id}.json` dosyasına rapor yazmayı dener. Bu rapor ayarları geri yükleyemez veya güncel durumlarını doğrulayamaz.

<h3 id="provider-instances-tr">Sağlayıcı Örnekleri</h3>

| Kullanım | Detay |
|---|---|
| Optimizasyonlar | Statik sağlayıcılara `context` geçirin. Kabuk işlemleri için `context.Shell` kullanın. |
| Özelleştirme ayarları | `ApplyAsync(value, call)` içinden statik sağlayıcılara `call` geçirin. |
| DI tekilleri | `ShellService` ve `ProcessRunner` tekil olarak kaydedilir. |
| Salt okunur sorgular | `context.Shell.QueryCMDAsync(cmd, logger)` ve `context.Shell.QueryPowerShellAsync(cmd, logger)` değişiklik kaydetmez. |

<h3 id="step-types-tr">Adım Türleri</h3>

| Adım Türü | Kaydettiği | Kaydeden |
|---|---|---|
| **`RegistryRevertStep`** | Önceki kayıt defteri değeri veya anahtar durumu | `RegistryService.Write()`, `DeleteValue()`, `CreateSubKey()`, `DeleteSubKeyTree()` (açık `OpCall` ile) |
| **`ServiceRevertStep`** | Orijinal hizmet başlangıç türü | `ServiceProcessService.ChangeServiceStartupTypeAsync()` (açık `OpCall` ile) |
| **`ScheduledTaskRevertStep`** | Orijinal görev durumu (etkin/devre dışı) | `ScheduledTaskService.DisableTask()`, `ScheduledTaskService.EnableTask()` (açık `OpCall` ile) |
| **`ShellRevertStep`** | Değişikliği tersine çeviren kabuk komutu | `context.Shell.CMDAsync()`, `context.Shell.PowerShellAsync()` — bir `revertCommand` parametresi geçirin |
| **`UsbPowerRevertStep`** | Her cihazın USB güç ayarları | `DisableUSBPowerSaving` |
| **`HibernationRevertStep`** | Hazırda bekletme dosyasının daha önce var olup olmadığı | `DisableHibernateAndFastStartup` |
| **`PowerPlanRevertStep`** | Önceki veya yüklenen güç planının kimliği | `PowerPlanChanges.Activate()` ve `InstallAsync()` |
| **`PowerSettingRevertStep`** | Önceki AC ve DC değerleri | `PowerPlanChanges.WriteSetting()` |

<h3 id="revert-command">Kabuk Çağrılarına Geri Alma Komutu Ekleme</h3>

`CMDAsync` veya `PowerShellAsync` çağrısına yalnızca önceki durumu geri yükleyen bir `revertCommand` geçirin. `ShellRevertStep` komutun çıkış kodunu denetler. Ayarı tekrar okuyarak doğrulamak gerekiyorsa ayara özgü bir geri alma adımı kullanın.

<h3 id="revert-data-format-tr">Geri Alma Veri Formatı</h3>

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

Bir optimizasyonu yeniden uyguladığınızda veya yeniden denediğinizde `RevertManager` yeni geri alma adımlarını dosyanın sonuna ekler. Her kayda ayrı bir `Index` ve `EntryId` atar. Başka adımlar kaldığı sürece başarıyla geri alınan kaydın yerinde `null` bulunur. Son adım kaldırıldığında dosya silinir.

<h3 id="key-details-tr">Temel Detaylar</h3>

- Uygulama dışında yapılan bir değişiklikten sonra **yedek** hâlâ mevcut olabilir. Yedek varsa ve güncel ayar hedefle eşleşmiyorsa durum `Drifted`, sonuç belirlenemiyorsa `Unverified` olur. Seçenek bilgisi içermeyen eski yedeklerle de işlem geri alınabilir.
- **Atomik yazma** kaydedilmiş dosyayı korur. `RevertManager` geçici dosyadaki verileri diske yazdıktan sonra dosyayı hedef konuma taşır veya mevcut dosyanın yerine koyar. Windows ayarının değiştirilmesi ile kayıt arasında bir çökme veya depolama hatası olursa değişikliğin geri alma verileri kaybolabilir.
- Uygulama, yeniden deneme ve geri alma işlemleri süreçler arasında **her kimlik için aynı dosya kilidini** kullanır. Paylaşım çakışmasında işlem kilidi alana veya iptal edilene kadar bekler.
- Geri alma adımları **azalan dizin sırasıyla** çalışır. Bir adım başarısız olursa aynı hedefleri etkileyen eski adımlar bekler. Bağımsız adımlar devam edebilir. İlerleme kaydedilemezse işlem durur.
- **Geri alma işlemi daha sonra yeniden denendiğinde** özgün kaydın hâlâ eşleştiği ve daha yeni bir kaydın işlemi engellemediği kontrol edilir.
- Kayıt defteri, hizmet ve zamanlanmış görev değişikliklerini yeniden okuyarak **doğrulayın**. Okunamayan veya türü bilinmeyen adımları kurtarma için dosyada bırakın.

---

<h1 id="testing">Test Etme</h1>

Testler **xUnit v3** kullanır ve gerçek I/O ile entegrasyon tarzı bir yaklaşım izler.

<h3 id="test-patterns-tr">Test Desenleri</h3>

| Desen | Detay |
|---|---|
| **Mock kütüphanesi yok** | Tüm test ikizleri arayüzleri uygulayan elle yazılmış sınıflardır |
| **Gerçek I/O** | Gerçek dosya sistemi (geri alma JSON dosyaları), gerçek kayıt defteri (`HKCU\Software\TestOptimizerDuck*`), gerçek süreç yürütme (CMD, PowerShell) |
| **Temizlik** | Test artefakt temizliği için `try/finally` veya `IDisposable` kullanın |
| **Adlandırma** | `{Method}_{Scenario}_{ExpectedResult}` — örn. `ApplyAsync_Success_PersistsRevertDataFile` |
| **Günlük** | DI günlük parametreleri için `NullLogger<T>.Instance` / `NullLoggerFactory.Instance` kullanın |
| **STA iş parçacığı** | WPF bileşenleri içeren testler `RunInStaThreadAsync` yardımcısını (STA iş parçacığı + `TaskCompletionSource`) kullanmalıdır |

<h3 id="test-structure-tr">Test Yapısı</h3>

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

`Services/System/Primitives/` altındaki sağlayıcıların testlerini [optimizerDuck.Test/Services/OptimizationServices](../../optimizerDuck.Test/Services/OptimizationServices) içine, etki alanı modeli testlerini `optimizerDuck.Test/Domain/` altındaki ilgili klasöre ekleyin. Uygulama testleri süreç genelinde durum paylaştığı için testleri sırayla çalıştırın.

<h3 id="running-tests-tr">Testleri Çalıştırma</h3>

Depo kökünde `dotnet test` komutunu Microsoft.Testing.Platform ile çalıştırın. Sınıf ve metot örnekleri mevcut Release derlemesini kullanır.

```powershell
# Uygulama testlerini derleyip çalıştırın
dotnet test --project optimizerDuck.Test/optimizerDuck.Test.csproj -c Release

# Tek bir sınıfı çalıştırın
dotnet test --project optimizerDuck.Test/optimizerDuck.Test.csproj -c Release --no-build --filter-class "*UpdaterServiceTests*"

# Tek bir metodu çalıştırın
dotnet test --project optimizerDuck.Test/optimizerDuck.Test.csproj -c Release --no-build --filter-method "*BuildUserAgentHeader_NamesTheRunningBuild"
```

<h3 id="ci-integration-tr">CI Entegrasyonu</h3>

[CI](../../.github/workflows/ci.yml) uygulama testleri için xUnit konsol çalıştırıcısını kullanır. Denetim kitaplığı testlerini ayrı bir adımda çalıştırır.

```powershell
dotnet restore optimizerDuck.slnx
dotnet build optimizerDuck.slnx --configuration Release --no-restore
dotnet run --project optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build -- -longRunning 30
dotnet test --project upstream/wpfui/tests/Wpf.Ui.UnitTests/Wpf.Ui.UnitTests.csproj --configuration Release
```

`-longRunning 30`, 30 saniyeyi aşan testleri bildirir. Testleri durdurmaz.

<h3 id="writing-tests-tr">Sağlayıcı Hizmetler için Test Yazma</h3>

[OptimizationServiceTests](../../optimizerDuck.Test/Services/OptimizationServiceTests.cs) içindeki `ApplyAsync_Success_PersistsRevertDataFile`, geri alınabilen bir adım kaydeder ve hem sonucu hem de kaydedilen dosyayı denetler. Temizlikten önce optimizasyon kimliğini ve beklenen geri alma adımlarını doğrulayın.

[OperationRunnerTests](../../optimizerDuck.Test/Services/OperationRunnerTests.cs) kısmi çalışmaları, kalıcı kaydın devre dışı olduğu durumları ve yazma işlemi öncesinde veya sonrasında oluşan depolama hatalarını kapsar.

---

<h1 id="coding-standards">Kodlama Standartları</h1>

<h3 id="language-features-tr">Dil Özellikleri</h3>

| Özellik | Kullanım | Notlar |
|---|---|---|
| Dosya kapsamlı ad alanları | Evet | `namespace X.Y;` |
| Koleksiyon ifadeleri | Evet | Boş için `[]`, listeler için `[item1, item2]` |
| Birincil yapıcılar | Evet | Hizmetlerde ve basit tiplerde kullanılır |
| Örtük using'ler | Evet | `.csproj` içinde etkin |
| Null atanabilir referans tipleri | Evet | `<Nullable>enable</Nullable>` — null'ları düzgün işleyin |
| Uzantı metotları (`extension(T type)`) | Evet | C# 13 özelliği, `OptimizationTagsToDisplay` içinde kullanılır |

<h3 id="naming-conventions-tr">Adlandırma Kuralları</h3>

| Öğe | Kural | Örnek |
|---|---|---|
| Sınıflar, enum'lar, arayüzler, metotlar, özellikler | `PascalCase` | `RegistryService`, `ApplyAsync` |
| Özel alanlar | `_camelCase` | `_lastError` |
| Yerel değişkenler, parametreler | `camelCase` | `progress`, `serviceName` |
| Asenkron metotlar | `*Async` eki | `ChangeServiceStartupTypeAsync`, `CMDAsync` |
| Sabitler | `PascalCase` / `_PascalCase` | `MaxRetries` / `_defaultTimeout` |

<h3 id="formatting-tr">Biçimlendirme</h3>

| Ayar | Değer |
|---|---|
| Girinti | 4 boşluk (sekme yok) |
| Satır sonu | LF |
| Kodlama | UTF-8 |
| Maksimum satır uzunluğu | 100 karakter |
| Sondaki boşluk | Kırpılır |
| Sondaki yeni satır | Zorunlu |
| Biçimlendirici | **CSharpier** — commit öncesi `csharpier format .` çalıştırın (`csharpier check .` ile doğrulayın) |
| CA1416 | `.editorconfig` ile susturulur — tüm kod Windows'a özeldir |

<h3 id="code-style-tr">Kod Stili</h3>

- **Sabit kodlanmış dize yok** — her zaman `Translations.KeyName` veya `Loc.Instance["Key"]`
- **Yorumları seyrek tutun** — mevcut kodda neredeyse hiç yok. Gereksiz yorum eklemeyin.
- **Yeni bağımlılıklar yerine mevcut kütüphaneleri tercih edin**.
- **Büyük yeniden düzenlemeler yerine küçük, odaklı değişiklikleri tercih edin**.
- **Makineye özgü yolları veya sırları asla commit etmeyin**.

<h3 id="dependency-injection-tr">Bağımlılık Enjeksiyonu</h3>

- Hizmetleri, görünüm modellerini ve sayfaları `ApplicationServiceCollectionExtensions.cs` içinde kaydedin. Çoğu singleton olarak kaydedilir. `LegalDialog` ve görünüm modeli transient olarak kaydedilir.
- Yapıcı enjeksiyonu kullanın: `public class Foo(Bar bar, Baz baz)` veya `public class Foo(ILogger<Foo> logger)`.
- `ShellService` ve `ProcessRunner` DI tekilleridir. `RegistryService`, `ScheduledTaskService` ve `ServiceProcessService` statiktir. Uygulama, kabuk ve güç planı hizmetlerini `IRevertStep.ExecuteAsync(RevertContext, ILogger)` çağrısındaki bağlam üzerinden iletir.
- Test ikizleri elle yazılır (mock kütüphanesi yok).

<h3 id="error-handling-tr">Hata İşleme</h3>

| Katman | Uygulama |
|---|---|
| **Optimizasyonlar** | Fırlatmak yerine `ApplyResult.False("reason")` döndürün. Adım düzeyi başarısızlık takibini `ChangeSet`'e bırakın. |
| **Sağlayıcı hizmetler** | Hataları günlüğe yazın ve başarısız adımları kaydedin. Yalnızca güvenle tekrarlanabilen adımlara yeniden deneme işlevi ekleyin. |
| **ViewModel'ler** | Komut işleyicilerinde istisnaları yakalayın, kullanıcı dostu snackbar'lar gösterin. |
| **Koşullar** | `ConditionResult.Error()` döndürün veya fırlatın — `ConditionEvaluator` yakalar ve `Error`'a (asla engellemez) eşler. |
| **Yapmayın** | İşleyemeyeceğiniz istisnaları yakalamayın. Tüm istisnaları sessizce yutmayın. |

<h3 id="global-error-handling-tr">Genel Hata İşleme</h3>

`App.xaml.cs` üç genel istisna işleyicisi kaydeder:

- `AppDomain.CurrentDomain.UnhandledException` — ölümcül istisnaları yakalar
- `TaskScheduler.UnobservedTaskException` — gözlemlenmemiş görev istisnalarını yakalar
- `DispatcherUnhandledException` — işlenmemiş UI iş parçacığı istisnalarını yakalar

Uygulama istisna ayrıntılarını `%LocalAppData%\optimizerDuck\Crashes\crash_*.log` konumuna yazmayı dener. Yazma başarısız olursa günlük oluşmayabilir.

---

<h1 id="localization">Yerelleştirme</h1>

<h3 id="resx-files-tr">RESX Dosyaları</h3>

Kullanıcıya gösterilen metinleri `Resources/Languages/Translations.resx` ve tüm çeviri dosyalarına ekleyin. Anahtarlar ve yer tutucular eşleşmelidir. C# içinde `Loc.Instance["Key"]` kullanın.

- `Translations.Designer.cs`'i **doğrudan düzenlemeyin** — otomatik oluşturulur.
- [ResXManager](https://marketplace.visualstudio.com/items?itemName=TomEnglert.ResXManager) (VS) veya Rider'ın yerleşik kaynak düzenleyicisini kullanın.
- `{0}`, `{1}` gibi biçim parametrelerini tam olarak koruyun.
- Dizeleri kısa tutun — bazı UI kartlarının genişlik sınırları vardır.

<h3 id="available-locales-tr">Mevcut Yerel Ayar</h3>

Uygulama İngilizce ve 19 çeviri içerir. Dil seçicileri [SupportedLanguages.All](../../optimizerDuck/Domain/UI/SupportedLanguages.cs) listesini kullanır. [Resources/Languages](../../optimizerDuck/Resources/Languages) klasöründe İngilizce `Translations.resx` ve her çeviri için bir `Translations.{locale}.resx` bulunur.

<h3 id="adding-a-new-language-tr">Yeni Dil Ekleme</h3>

1. `Translations.resx` ile aynı anahtar ve yer tutucuları kullanarak `Translations.{locale}.resx` dosyasını oluşturun.
2. `de-DE` gibi mevcut bir girdiyi örnek alarak `SupportedLanguages.All` listesine görünen adı ve kültürü ekleyin.
3. [optimizerDuck.csproj](../../optimizerDuck/optimizerDuck.csproj) içindeki `SatelliteResourceLanguages` listesine kültürü ekleyin.
4. [LanguageManagerTests](../../optimizerDuck.Test/Services/Configuration/LanguageManagerTests.cs) testlerini çalıştırın ve depo kökünde kaynak dosyalarını kontrol edin.

```powershell
python .agents/skills/resx-translation/helpers/resx_audit.py optimizerDuck/Resources/Languages --check-designer --no-untranslated
```

<h3 id="runtime-language-switching-tr">Çalışma Anında Dil Değiştirme</h3>

Uygulama yeniden başlatmadan dil değiştirmeyi destekler (`Loc.Instance.ChangeCulture`). En iyi uygulamalar:

- Çalışma anında güncellenmesi gereken C# dizeleri için `Loc.Instance["Key"]` veya `Loc.Instance["Key", arg0, arg1]` (dahili olarak `string.Format`) kullanın.
- Dil önizlemesi ve kaydetme için [LegalDialogViewModel](../../optimizerDuck/UI/ViewModels/Dialogs/LegalDialogViewModel.cs) örneğine bakın. `SettingEdit`, yalnızca en son yazma işlemi başarısız olduğunda kayıtlı dile döner.
- Dil değişirken açık kalan diyaloglar için `ContentDialog` özelliklerini `Loc.Instance`'a bağlayın, böylece başlık/düğmeler canlı güncellenir:

```csharp
dialog.SetBinding(ContentDialog.TitleProperty,
    new Binding("[LegalDialog.Title]") { Source = Loc.Instance, Mode = BindingMode.OneWay });
dialog.SetBinding(ContentDialog.PrimaryButtonTextProperty,
    new Binding("[Button.Accept]") { Source = Loc.Instance, Mode = BindingMode.OneWay });
```

- Dil seçici için `SupportedLanguages.All`'ı yeniden kullanın (`ComboBox` içinde `DisplayMemberPath="DisplayName"`, `SelectedValuePath="Culture.Name"`, `SelectedValue="{Binding SelectedCultureName}"`).

<h3 id="dialog-localization-tr">Diyalog Yerelleştirmesi</h3>

[LegalDialog](../../optimizerDuck/UI/Dialogs/LegalDialog.xaml) ve görünüm modeli her gösterimde yeniden oluşturulur. `InitializeOnceAsync`, `App.Language` ve `App.Theme` değerlerini okur. Seçicileri `SelectedCultureName` ve `SelectedTheme` özelliklerine bağlayın.

<h3 id="hardcoded-string-rule-tr">Sabit Dize Kuralı</h3>

**Asla dize sabit kodlamayın**. Her zaman şunları kullanın:

```csharp
string title = Loc.Instance["Dashboard.Header.Title"];
string message = Loc.Instance["Dashboard.SystemInfo.Storage.DiskInfo", used, total, free];
string name = Loc.Instance[$"Optimizer.{category}.{key}.Name"];
```

XAML içinde:

```xml
<!-- Argümansız -->
<ui:TextBlock Text="{ext:Loc Dashboard.Header.Title}" />

<!-- Bağlı argümanlarla -->
<ui:TextBlock Text="{ext:Loc Dashboard.UpdateInfoBar.Message, {Binding ViewModel.LatestVersion}}" />

<!-- Canlı diyalog bağlaması (Loc değiştiğinde güncellenir) -->
<ui:TextBlock Text="{ext:Loc LegalDialog.Intro.Title}" />
```

---

<h1 id="pull-request-process">Çekme İsteği Süreci</h1>

1. **`master`'dan dallanın** — asla doğrudan master üzerinde çalışmayın:

   ```bash
   git checkout -b feature/sizin-ozellik-adiniz
   # veya
   git checkout -b fix/sorun-numarasi
   ```

2. **Conventional Commits ile commit edin**:

   | Önek | Ne Zaman Kullanılır |
   |---|---|
   | `feat:` | Yeni optimizasyonlar veya özellikler |
   | `fix:` | Hata düzeltmeleri |
   | `refactor:` | Davranış değişikliği olmadan kod yeniden yapılandırma |
   | `docs:` | Dokümantasyon güncellemeleri |
   | `test:` | Test ekleme veya düzeltme |
   | `i18n:` | Çeviri güncellemeleri |
   | `chore:` | Bakım, derleme yapılandırması, bağımlılıklar |

3. Uygulama ve denetim kitaplığı için [CI komutlarını](#ci-integration-tr) çalıştırın. Göndermeden önce biçimlendirmeyi ve hazırlanan değişiklikleri kontrol edin.

   ```powershell
   csharpier check .
   git status
   git diff --cached
   ```

4. **PR'ı açın**:
   - **Neyin** değiştiğini ve **neden** değiştiğini açıklayın.
   - UI değişikliği içeren PR'lar **bir ekran görüntüsü içermelidir**.
   - İlgili sorunları bağlayın: `Closes #42`.
   - Hâlâ devam eden bir çalışmaysa taslak olarak işaretleyin.

5. **İnceleme**: Bir bakımcı inceleyecektir. Geri bildirime açık olun ve hızlı yanıt verin.

<h3 id="pr-checklist-tr">PR Kontrol Listesi</h3>

- [ ] Kod mevcut desenleri izliyor (keşif, öznitelikler, asenkron adlandırma)
- [ ] `Translations.resx` ile tüm çevirilerdeki anahtarlar ve yer tutucular eşleşiyor
- [ ] İlgiliyse koşullar bildirildi ([Koşul Sistemi](#the-condition-system) bölümüne bakın)
- [ ] `dotnet build` başarılı (0 hata)
- [ ] Uygulama ve denetim kitaplığı testleri geçti
- [ ] `csharpier format .` çalıştırıldı (`csharpier check .` ile doğrulayın)
- [ ] Sabit kodlanmış dize yok
- [ ] Geri alma adımları düzgün kaydedildi (geçerliyse)
- [ ] UI değişiklikleri bir ekran görüntüsü içeriyor

---

<h1 id="issue-guidelines">Sorun (Issue) Yönergeleri</h1>

- Hata raporu şablonunu kullanın. Yeniden üretme adımlarını, beklenen ve gerçekleşen sonuçları, Windows derlemesini ve ilgili donanımı belirtin. `%LocalAppData%\optimizerDuck\optimizerDuck.log` dosyasından yalnızca ilgili bölümleri paylaşın. Önce kullanıcı adlarını, yolları ve cihaz kimliklerini silin.
- **Özellik istekleri**: Kullanım durumunu, çözdüğü sorunu ve nasıl çalışması gerektiğini açıklayın.
- **Optimizasyon önerileri**: Kayıt defteri yollarını, hizmet adlarını veya CLI komutlarını ekleyin. Dokümantasyona veya güvenilir kaynaklara bağlantı verin.
- **Sorular**: GitHub Discussions'ı kullanın veya [Discord](https://discord.gg/tDUBDCYw9Q) sunucusuna katılın.

---

<h1 id="faq--troubleshooting">SSS ve Sorun Giderme</h1>

<h3>Derleme "CA1416" hatalarıyla başarısız oluyor</h3>

`.editorconfig` CA1416'yı susturur. Hâlâ görüyorsanız, master'dan en son `.editorconfig`'e sahip olduğunuzdan emin olun. Bu proje Windows'a özeldir — `SupportedOSPlatform` korumaları eklemeyin.

<h3>Optimizasyonum UI'da görünmüyor</h3>

Kontrol listesi:

- Kategori sınıfı içinde **iç içe public bir sınıf** mı?
- Kategori sınıfı `IOptimizationCategory` uyguluyor mu?
- Optimizasyon sınıfı `BaseOptimization`'dan mı türüyor?
- Bir `[Optimization(Id = "...", ...)]` özniteliği var mı?
- Yerelleştirme anahtarları `Translations.resx` içine eklendi mi?
- Optimizasyon kategorisi önceden yüklendi mi? (`OptimizationRegistry.IsPreloaded`'ı kontrol edin)
- Bir `Condition` onu engelliyor mu? (Bir sonraki soruya bakın)

<h3>Optimizasyonum/ayarım "desteklenmiyor" (engelli) olarak görünüyor</h3>

- Öznitelikte bildirilen `Condition = typeof(...)` değerini kontrol edin.
- Koşul türünün `ICondition` uyguladığını, somut olduğunu ve public parametresiz yapıcıya sahip olduğunu doğrulayın (`ConditionValidation` bunu başlangıçta zorlar).
- Uygulanan veya yedeği bulunan optimizasyonlara geri alma için erişebilirsiniz. Desteklenmeyen özelleştirme ayarlarını düzenleyemezsiniz.

<h3>Özelleştirme ayarım görünmüyor</h3>

- `[CustomizeSetting(Section = ..., Icon = ...)]` var mı? (`Icon` zorunludur.)
- `Section` değeri doğru yazıldı mı?
- Kategori sınıfı doğru `[CustomizeCategory(PageType = ...)]` özniteliğini mi kullanıyor?
- Bir `Condition` onu engelliyor mu?

<h3>Testten sonra geri alma veri dosyası yok</h3>

`TestAppDataFixture`, `Shared.RootDirectory` yolunu geçici bir klasöre ayarlar. Temizlikten önce `Shared.RevertDirectory` klasörünü kontrol edin. Kalıcı kaydın etkin olduğundan ve testin geri alınabilen bir adım kaydettiğinden emin olun.

<h3>Optimizasyon uygularken UI donuyor</h3>

Arayüz iş parçacığında engelleyici Windows çağrıları, `.Result` veya `.Wait()` kullanılıp kullanılmadığını kontrol edin. Sağlayıcı görevlerini `await` ile bekleyin. `Task.FromResult` için sonucu üreten senkron işlem, çağrıyı yapan iş parçacığında çalışır.

<h3>GUID nasıl üretirim?</h3>

```powershell
# PowerShell
[guid]::NewGuid()
```

```bash
# Komut satırı (uuidgen mevcutsa)
uuidgen
```

<h3>Çeviriler UI'da anahtar adları olarak görünüyor</h3>

`Translations.resx` içine yerelleştirme anahtarlarını eklemeyi kaçırdınız. Beklenen anahtar desenleri için [Yerelleştirme](#localization) bölümüne bakın.

<h3>Geri alırken "No revert data" hatası</h3>

Optimizasyonun `Id` değerini kontrol edin. Yeni GUID eski yedekle eşleşmez. Okunabilir yedekler için **Optimize Et > Eski yedekler** bölümüne bakın. `*.json.unreadable-*` dosyasının saklanmış olması kurtarmayı garanti etmez.

<h3>Yeni bir geri alma adımı türü nasıl eklenir?</h3>

1. `Domain/Revert/Steps/` içinde `IRevertStep` uygulayan yeni bir sınıf oluşturun.
2. `RevertManager` sınıfının adımı bulabilmesi için benzersiz bir `Type`, parametresiz bir `public` kurucu ve `public static` bir `FromData(JsonObject data)` metodu tanımlayın.
3. `ToData()` ve `ExecuteAsync(RevertContext context, ILogger logger)` metotlarını uygulayın. Başarı döndürmeden önce eski durumun geri yüklendiğini doğrulayın.
4. Adımı `call.Changes.Add(name, description, ok, revertStep)` ile kaydedin.

<h3>Uygulama çökme güvenliğini nasıl ele alır?</h3>

- Geri alma dosyaları atomik olarak yazılır. Kayıt öncesinde uygulama çökerse değişikliğin geri alma verileri eksik kalabilir. [Geri Alma Sistemi](#revert-system) bölümüne bakın.
- Çökme günlükleri `%localappdata%\optimizerDuck\Crashes\crash_*.log` konumuna yazılır.
- `WmiHelper.Initialize()` WMI kapsamlarını `ProcessExit` sırasında temizleyen bir işleyici kaydeder.
- `App.xaml.cs` 3 genel istisna işleyicisi kaydeder.

---

<div align="center">

<h2 id="credits">Krediler</h2>

Birleştirilmiş PR'ları olan katkıda bulunanlar sürüm notlarında listelenir. Bir modüle önemli ölçüde katkıda bulunursanız, dosya başlığının üstüne bir yazar etiketi ekleyebilirsiniz.

---

<h2 id="license">Lisans</h2>

optimizerDuck'a katkıda bulunarak, katkılarınızın projenin [GPL v3 Lisansı](../../LICENSE) altında lisanslanacağını kabul etmiş olursunuz.

---

<p><i>optimizerDuck'ı daha iyi hale getirdiğiniz için teşekkürler.</i></p>

[![Contributors](https://contrib.rocks/image?repo=itsfatduck/optimizerDuck)](https://github.com/itsfatduck/optimizerDuck/graphs/contributors)

</div>
