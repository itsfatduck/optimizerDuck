<div align="center">

<a href="https://optimizerduck.app/"><img src="../assets/optimizerDuck.png" alt="optimizerDuck Banner" title="optimizerDuck"/></a>

[English](../../CONTRIBUTING.md) | **日本語** | [Türkçe](CONTRIBUTING.tr-TR.md) | [Italiano](CONTRIBUTING.it-IT.md)

[はじめに](#introduction) • [セットアップ](#getting-started) • [アーキテクチャ概要](#architecture-overview) • [貢献の方法](#ways-to-contribute) • [最適化の作成](#creating-an-optimization) • [カスタマイズ設定の作成](#creating-a-customize-setting) • [条件システム](#the-condition-system) • [リフレッシュスコープシステム](#the-refresh-scope-system) • [新機能の構築](#building-new-features) • [リバートシステム](#revert-system) • [テスト](#testing) • [コーディング規約](#coding-standards) • [ローカライズ](#localization) • [プルリクエストの手順](#pull-request-process) • [Issue ガイドライン](#issue-guidelines) • [FAQ とトラブルシューティング](#faq--troubleshooting) • [ライセンス](#license)

</div>

---

<h1 id="introduction">はじめに</h1>

**.NET 10 上の WPF で構築された、無料のオープンソース Windows 最適化ツール**である **optimizerDuck** への貢献ありがとうございます。

以下のような形でお手伝いいただけます：

- 再現手順を明確にしたバグ報告
- 新しい最適化や機能の提案（まず Issue を作成してください）
- ドキュメントやガイドの改善
- 翻訳の追加や修正
- コードの貢献：最適化、カスタマイズ設定、サービス、UI の改善
- テストの追加や既存テストのレビュー

> **初めての方へ**：まず [セットアップ](#getting-started)、次に [アーキテクチャ概要](#architecture-overview) を読んでください。最も一般的なコード貢献は [最適化の作成](#creating-an-optimization) と [カスタマイズ設定の作成](#creating-a-customize-setting) です。

---

<h1 id="getting-started">セットアップ</h1>

<h3 id="environment-setup">1. 環境のセットアップ</h3>

| 要件 | 備考 |
|---|---|
| **Windows 10/11 x64 または ARM64** | システム設定を変更するため、アプリの実行には管理者権限が必要です。 |
| **.NET 10 SDK** | [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) からダウンロード |
| **IDE** | [Visual Studio 2026](https://visualstudio.microsoft.com/)（`.NET desktop development` ワークロード）、[JetBrains Rider](https://www.jetbrains.com/rider/)、または VS Code + C# Dev Kit |
| **Git** | バージョン管理 |

セットアップを確認します：

```bash
dotnet --version
# 10.x と表示されるはずです
```

<h3 id="fork-and-clone">2. フォークとクローン</h3>

```powershell
# まず GitHub でリポジトリをフォークし、自分のフォークをクローンします
git clone --recurse-submodules "https://github.com/<your-username>/optimizerDuck.git"
Set-Location -LiteralPath optimizerDuck

# メインリポジトリと同期するために upstream を追加します
git remote add upstream https://github.com/itsfatduck/optimizerDuck.git

# 作業用のブランチを作成します（master で直接作業しないこと）
git checkout -b feature/your-feature-name
```

既存のクローンでは、pull 後に [WPF UI サブモジュール](../../upstream/README.md) に未保存の変更やローカルコミットがないことを確認してから `git submodule update --init --recursive` を実行してください。

<h3 id="restore-build-test">3. 復元、ビルド、テスト</h3>

リポジトリのルートで実行してください。コントロールのテストプロジェクトは `optimizerDuck.slnx` に含まれていないため、別途実行します。

```powershell
# 依存関係を復元
dotnet restore optimizerDuck.slnx

# ビルド（CI は Release、Debug でも動作します）
dotnet build optimizerDuck.slnx --configuration Release --no-restore

# アプリのテスト
dotnet run --project optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build -- -longRunning 30

# コントロールのテスト
dotnet test --project upstream/wpfui/tests/Wpf.Ui.UnitTests/Wpf.Ui.UnitTests.csproj --configuration Release
```

書式を検証するには `csharpier check .`、整形するには `csharpier format .` を使います。

アプリを起動するには、管理者権限のプロンプトで `dotnet run --project optimizerDuck/optimizerDuck.csproj` を実行します。設定を適用すると Windows の構成が変わります。

> 新しい NuGet 依存関係を追加した場合は、再度 `dotnet restore` を実行してください（以降のビルドでは `--no-restore` を使用します）。

<h3 id="publishing">4. 公開（メンテナーのみ）</h3>

`publish.bat` はアプリのテストを実行してから、指定したプロファイルで発行します。`--no-pause` を付けると終了時に入力を待ちません。`--skip-tests` は同じリビジョンをテスト済みの場合にのみ使用してください。

```powershell
.\publish.bat portable x64
.\publish.bat single arm64 --no-pause
```

[リリースワークフロー](../../.github/workflows/release.yml) はソースと x64、ARM64 用の実行ファイルをパッケージ化します。タグの 3 つの数値を [optimizerDuck.csproj](../../optimizerDuck/optimizerDuck.csproj) の `Version` と `FileVersion` に合わせてください。未登録のファイルだけをアップロードします。公開済みのファイルを上書きせず、修正版には新しいバージョンを使用してください。

<h3 id="quick-start-checklist">5. クイックスタートチェックリスト</h3>

初めて貢献する前に：

- [ ] リポジトリをフォークしてクローンする
- [ ] `dotnet build` が成功する（エラー 0 件）
- [ ] [CI 統合](#ci-integration-jp) のアプリとコントロールのテストが両方とも成功する
- [ ] `csharpier format .` がエラーなく整形できる（`csharpier check .` で検証）
- [ ] 下記の [アーキテクチャ概要](#architecture-overview) を読む

---

<h1 id="architecture-overview">アーキテクチャ概要</h1>

<h3 id="solution-structure">ソリューション構成</h3>

```
optimizerDuck.slnx                          # ソリューションファイル（.slnx 形式）
├── optimizerDuck/                          # メイン WPF アプリ（net10.0-windows）
│   ├── App.xaml.cs                         # ホストの起動、テーマ、ログ
│   ├── ApplicationServiceCollectionExtensions.cs  # DI 登録
│   ├── optimizerDuck.csproj                # TargetFramework net10.0-windows, UseWPF=true
│   ├── app.manifest                        # requireAdministrator UAC レベル
│   │
│   ├── Domain/                             # モデル、インターフェイス、属性、設定の定義
│   │   ├── Abstractions/                   # IOptimization, ICustomizeSetting, IRevertStep, IWindow,
│   │   │                                   #   ICustomizeCategory, IOptimizationCategory
│   │   ├── Attributes/                     # [Optimization], [CustomizeSetting],
│   │   │                                   #   [OptimizationCategory], [CustomizeCategory]
│   │   ├── Conditions/                     # 互換性条件システム（「条件システム」を参照）
│   │   │   ├── BuiltIn/                    # 既製の条件（Windows バージョン、GPU/CPU ブランド、
│   │   │   │                               #   最小 RAM、レジストリキー/サービスの存在など）
│   │   │   ├── ICondition.cs               # 条件のコントラクト
│   │   │   ├── ConditionBase.cs            # 共通ヘルパー（OS ビルド番号の解析など）
│   │   │   ├── ConditionResult.cs          # Available / Unsupported / Error の結果
│   │   │   ├── ConditionState.cs           # 結果の列挙型
│   │   │   ├── ConditionValidation.cs      # 検出時のメタデータ検証
│   │   │   └── WindowsBuilds.cs            # OS ビルド番号の定数
│   │   ├── Configuration/                  # AppSettings モデル
│   │   ├── Exceptions/                     # StepExecutionException
│   │   ├── Execution/                      # OpCall（明示的な操作ごとのコンテキスト：変更記録・ロガー・キャンセル）、ChangeSet（スレッドセーフな変更コレクター）、OpResult（単一操作の結果）
│   │   ├── Customize/                      # カスタマイズ設定
│   │   │   ├── Categories/                 # ネストされた設定クラスを持つカテゴリクラス
│   │   │   └── Models/                     # BaseCustomizeSetting, RegistryToggle, RegistryBinding,
│   │   │                                   #   CustomizeRefreshScope, SettingOption,
│   │   │                                   #   CustomizeControlType, RecommendationState など
│   │   ├── Optimizations/                  # 最適化
│   │   │   ├── Categories/                 # ネストされた最適化クラスを持つカテゴリクラス
│   │   │   └── Models/                     # BaseOptimization, ApplyResult, OptimizationContext,
│   │   │       ├── Bloatware/              # プリインストールアプリ用の AppXPackage モデル
│   │   │       ├── Cleanup/                # ディスククリーンアップ用の CleanupItem
│   │   │       ├── ScheduledTask/          # ScheduledTaskModel
│   │   │       ├── Services/               # RegistryItem, ServiceItem, ShellResult, ServiceStartupType
│   │   │       └── StartupManager/         # StartupApp, StartupTask モデル
│   │   ├── Revert/                         # RevertData, RevertResult, リバートステップ型
│   │   │   └── Steps/                      # 型別のリバート手順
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
│   │                                       #   GitHubSourceHelper.cs, ThemeResource.cs など
│   │
│   ├── Services/                           # ビジネスロジック層
│   │   ├── Conditions/                     # ConditionEvaluator（静的評価のエントリポイント）
│   │   ├── Configuration/                  # ConfigManager, Loc
│   │   ├── Customize/                      # CustomizeRegistry（リフレクションベースの検出）
│   │   ├── History/                        # ChangeRecordStore
│   │   ├── Optimization/                   # OptimizationRegistry, OptimizationService, OperationRunner
│   │   ├── Revert/                         # RevertManager (revert JSON files)
│   │   ├── System/                         # RegistryWatcher, SystemInfoService, PowerPlanService,
│   │   │   │                               #   StreamService, UpdaterService, CrossPageEventBus
│   │   │   └── Primitives/                 # RegistryService, ScheduledTaskService, ServiceProcessService,
│   │   │                                   #   ShellService, ProcessRunner, PowerPlanChanges, ...
│   │   └── UI/                             # BloatwareService, DiskCleanupService, StartupManagerService
│   │
│   ├── UI/                                 # WPF ページ、ViewModel、コントロール、スタイル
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
│   └── Resources/                          # 画像、埋め込みアセット、ローカライズ
│       ├── Embedded/                       # Icons/ と PowerPlans/（optimizerDuck.pow）
│       ├── Images/                         # Duck.png, GitHub ロゴ, Discord ロゴ
│       └── Languages/                      # Translations.resx（デフォルト）+ ロケール版
│
├── optimizerDuck.Test/                     # xUnit v3 テストプロジェクト（InternalsVisibleTo）
└── upstream/wpfui/src/                     # Wpf.Ui, Wpf.Ui.Abstractions, Wpf.Ui.DependencyInjection
```

> **上のツリーを厳密な仕様として参照しないでください。** これは地図であり仕様ではありません — フォルダやファイルは進化します。迷ったら実際のフォルダを確認してください。本セクション末尾の「プロジェクト構造」も参照してください。

<h3 id="key-design-decisions">主要な設計判断</h3>

| 判断 | 理由 |
|---|---|
| **リフレクションによる自動検出** | DI 登録配列を更新する必要がありません。`ReflectionHelper.FindImplementationsInLoadedAssemblies<T>()` が `optimizerDuck.*` アセンブリをスキャンします。新しい最適化や設定は自動的に検出されます。 |
| **プロバイダーサービス** | `RegistryService`、`ScheduledTaskService`、`ServiceProcessService` は静的メソッドに現在の `OpCall` を渡して使います。`OptimizationContext` から `Shell` と `PowerPlans` を利用できます。電源プランの変更は `PowerPlanChanges` で記録します。 |
| **ファイルベースのリバート追跡** | `%LocalAppData%\optimizerDuck\Revert\{id}.json` にリバート手順を保存します。現在の Windows の設定が目標値と一致するかは、実際の値を読み取って確認します。 |
| **条件システム（フェイルオープン）** | 最適化や設定は互換性条件を宣言できます。評価の失敗がアイテムを隠すことはありません — [条件システム](#the-condition-system) を参照。 |
| **統合スタイルのテスト** | 実際のファイルシステム、実際のレジストリ（`HKCU\Software\TestOptimizerDuck*` 配下）、実際のプロセス実行。モックライブラリは使用せず、手書きのテストダブルのみ。 |
| **非同期処理** | プロバイダーが返すタスクを `await` します。戻り値が `Task` でも、時間のかかる同期処理は UI スレッドの外で実行してください。 |
| **WMI ヘルパー** | `WmiHelper.Initialize()` は `ProcessExit` 時にキャッシュ済みの WMI スコープを解放する処理を登録します。 |
| **保留中の変更トラッキング** | `App.HasPendingChanges` は終了時に再起動を促すかどうかを制御します。適用時もリバート時も、システムを変更するとこのフラグが立つことがあります。 |

<h3 id="project-structure">プロジェクト構造</h3>

[optimizerDuck.slnx](../../optimizerDuck.slnx) は `optimizerDuck/` のアプリ、`optimizerDuck.Test/` のテスト、[コントロールのサブモジュール](../../upstream/README.md) にある 3 つのプロジェクトで構成されます。

ファイルを移動する際は [optimizerDuck.csproj](../../optimizerDuck/optimizerDuck.csproj) のリソースと参照を確認してください。[App.xaml.cs](../../optimizerDuck/App.xaml.cs) がホストを作成し、[ApplicationServiceCollectionExtensions.cs](../../optimizerDuck/ApplicationServiceCollectionExtensions.cs) の `AddOptimizerApplication` を呼び出します。

---

<h1 id="ways-to-contribute">貢献の方法</h1>

| 貢献の種類 | 説明 | 着手場所 |
|---|---|---|
| **新しい最適化** | レジストリの調整、サービスの変更、システムの調整 | `Domain/Optimizations/Categories/*.cs` |
| **新しいカスタマイズ設定** | Windows 設定の UI トグル（ゲームモード、マウス加速度、タスクバーなど） | `Domain/Customize/Categories/*.cs` |
| **新しい条件** | 最適化/設定の互換性ゲート（Windows バージョン、ハードウェアなど） | `Domain/Conditions/` |
| **新しいアプリ機能** | 新しいページ、ツール、機能 | まず Issue を作成 |
| **バグ修正** | クラッシュ修正、ロジックエラー、UI の問題 | 任意の場所 |
| **翻訳** | 新しい言語の追加や既存翻訳の修正 | `Resources/Languages/Translations.*.resx` |
| **ドキュメント** | README、CONTRIBUTING など | `*.md` ファイル |
| **テスト** | 新規・既存のテストの追加・レビュー | `optimizerDuck.Test/` |

---

<h1 id="creating-an-optimization">最適化の作成</h1>

<h3 id="how-discovery-works">検出の仕組み</h3>

起動時は `OptimizationRegistry.EnsurePreloadedAsync()` でバックグラウンドスレッド上の検出を開始します：

1. `ReflectionHelper.FindImplementationsInLoadedAssemblies<IOptimizationCategory>()` がすべてのカテゴリクラスを検出します。
2. 各カテゴリについて、`IOptimization` を実装する**ネストされた public クラス**をスキャンします。
3. 各最適化をインスタンス化し、`OwnerType` を割り当て、`[Optimization]` メタデータ（`Condition` を含む）を検証します。
4. `OptimizationService.UpdateOptimizationStateAsync` は検出時にバックアップの有無を調べます。その後、システムのスナップショットを使って状態を更新する際に、実際の設定を確認します。
5. Optimize ページもバインド前に同じメソッドを呼び出します。検出中なら、その処理の完了を待ちます。

カテゴリに `public` の入れ子クラスを追加し、`[Optimization]` を付けます。検出処理によって自動登録されます。

<h3 id="optimization-categories">最適化カテゴリ</h3>

カテゴリは `Domain/Optimizations/Categories/` にファイル単位で配置されています。正確な一覧はそのフォルダを確認してください（セットは時間とともに変わります）。執筆時点のカテゴリは次のとおりです：

| ファイル | 対象 |
|---|---|
| `Performance.cs` | RAM 調整、プロセス優先度、キーボードレイテンシ、マルチメディアスケジューラ、アクセシビリティホットキー |
| `SecurityAndPrivacy.cs` | テレメトリ、エラー報告、広告 ID、位置情報、アクティビティ履歴、配信最適化など |
| `Gpu.cs` | AMD/NVIDIA/Intel レジストリ調整、電源状態、クロックゲーティング、ASPM、非同期フリップ |
| `PowerManagement.cs` | 休止状態、高速スタートアップ、対応する USB ルートハブの省電力機能、カスタム電源プラン |
| `BloatwareAndServices.cs` | OEM プリインストールアプリのブロック、Windows サービス起動タイプの最適化 |
| `UserExperience.cs` | メニューの表示遅延、視覚効果、スタートメニューの Web 検索、エクスプローラーの検索候補 |
| `AI.cs` | Recall、Click To Do、Copilot、AI Fabric の起動、Edge、ペイント、メモ帳の AI 機能 |

各カテゴリクラスは `[OptimizationCategory(typeof(SomePage))]` 属性で UI ページと紐づけられています。

<h3 id="step-by-step-add-to-existing-category">ステップバイステップ：既存カテゴリへの追加</h3>

1. [`Performance.ProcessPriority`](../../optimizerDuck/Domain/Optimizations/Categories/Performance.cs) を参考に、新しい GUID、リスク評価、タグを設定します。既存の ID はバックアップの識別に使うため変更しないでください。
2. 対象が固定なら [`DeclarativeOptimization`](../../optimizerDuck/Domain/Optimizations/Models/DeclarativeOptimization.cs) を継承し、`RegistryItems`、`DeleteRegistryValues`、`Services`、`ScheduledTasks` を必要に応じて定義します。基底クラスは変更の適用にも状態の確認にも同じ定義を使います。
3. 独自の処理が必要なら `BaseOptimization` を継承し、`ApplyAsync` と `IsSystemAtTargetAsync` を実装します。両方で同じ対象とオプションを使い、状態を確認できない場合は `null` を返します。設定可能な例は [`PowerManagement.DisableHibernateAndFastStartup`](../../optimizerDuck/Domain/Optimizations/Categories/PowerManagement.cs) を参照してください。
4. `Metadata` に影響と、タイトル付きの HTTPS 参照元を 1 件以上指定します。再起動の要否は `RequiresRestart` で指定し、[ローカライズキー](#localization-keys-optimization) を追加します。
5. 対応する Windows ビルドごとに適用、再適用、失敗、リバートをテストします。[OptimizationValidationTests](../../optimizerDuck.Test/Services/OptimizationValidationTests.cs) で ID、メタデータ、表示テキストを検証してください。

<h3 id="key-rules">重要なルール</h3>

| ルール | 詳細 |
|---|---|
| **`Id` は新しい GUID であること** | リバートファイルの命名と適用状態の追跡に使用。PowerShell で `[guid]::NewGuid()` で生成。 |
| **基底クラスを使う** | `BaseOptimization` は `Name`、`ShortDescription`、`RiskVisual`、`TagDisplays` を提供します。 |
| **`OwnerType` は自動で割り当てられる** | 検出処理が設定します — 自分で設定しないこと。 |
| **`OpCall` として `context` を渡す** | レジストリやサービスへの書き込みでは `RegistryService.Write(context, item)` のように最初の引数に渡します。 |
| **`context.Changes.ToApplyResult()` を返す** | プロバイダーの処理結果をまとめます。`OperationRunner` がリバートデータの保存を試みた後で最終結果を決めます。 |
| **進捗を報告する** | `progress.Report(new ProcessingProgress { ... })` で UI ダイアログを更新。 |
| **すべての例外をキャッチしない** | `OperationRunner` が例外を処理し、失敗するまでに記録されたリバート手順の保存を試みます。 |
| **プロバイダーのリバート手順を使う** | プロバイダーは結果を `context.Changes` に記録します。電源プランの操作は `PowerPlanChanges` で記録します。 |
| **`context.Logger` を使用する** | 重要な診断情報の記録に使用。 |
| **`context.Snapshot` を使用する** | `OptimizationContext.Snapshot`（`SystemInfo`）が RAM、GPU、CPU、OS 情報を提供。条件分岐に使用。 |
| **`context.StreamService` を使用する** | リモートリソースの取得には共通のダウンローダーを使います。組み込みの電源プランはアプリに同梱されています。 |
| **必要なら `Condition` を宣言する** | Windows バージョンやハードウェアでゲート — [条件システム](#the-condition-system) を参照。 |

<h3 id="available-service-providers">利用可能なサービスプロバイダー</h3>

[Services/System/Primitives](../../optimizerDuck/Services/System/Primitives) の静的プロバイダーには、同じ `OpCall` を渡してください。シェルは `OptimizationContext.Shell` から利用できます。

| サービス | 主要メソッド | 使用理由 |
|---|---|---|
| **`RegistryService`**（static） | `Write()`、`ReadValue()`、`Read<T>()`、`DeleteValue()`、`CreateSubKey()`、`DeleteSubKeyTree()`、`KeyExists()`、`CleanupEmptyKeys()` | レジストリキーの読み書き/削除。リバート用に元の値をバックアップ。params 配列でバッチ書き込み可能。単体は `Write(context, item)`、バッチは `Write(context, items)`。 |
| **`context.Shell`**（`ShellService`） | `CMDAsync()`、`PowerShellAsync()`、読み取り専用の `QueryCMDAsync()` と `QueryPowerShellAsync()` | リバートには `revertCommand` または `IRevertStep` を渡します。標準以外の終了コードは `ShellPolicy` を参照してください。 |
| **`ScheduledTaskService`**（static） | `DisableTask(context, path)`、`EnableTask(context, path)`、`GetTaskEnabledState()`、`DeleteTask()`、`GetAllTasks()`、`RegisterTask()`、`RunTask()`、`StopTask()` | 有効化と無効化ではリバート手順を記録できます。実行、停止、登録、削除は元に戻せません。 |
| **`ServiceProcessService`**（static） | `ChangeServiceStartupTypeAsync(context, item)`（単体／配列）、`GetStartupTypeAsync()` | 起動の種類の読み取りが拒否された場合は失敗を記録します。書き込みが拒否され、起動の種類が変更されなかった場合は `Refused` を記録します。変更後に遅延開始フラグの設定が拒否された場合は、失敗したステップに元の起動の種類を保持します。 |
| **`PowerPlanService`**（DI シングルトン、lean）+ **`PowerPlanChanges`**（static エッジ記録） | `GetActiveSchemeId()`、`ListSchemes()`、`SetActiveScheme()`、`SetSetting()`、`ImportSchemeAsync()`、`InstallSchemeAsync()` | id を直接読み、書き込みはロガーのみ。複数値の戻り値は名前付き record（`ActivationResult`、`SettingWriteResult`、`SchemeRefResult`、`InstallResult`）。メンバーで読み、位置分解しない。`InstallAsync` 1 回で単一のリバートステップを記録。 |

> **レジストリへの一括書き込み**には `RegistryService.Write(context, item1, item2, item3)` を使えます。

書き込み結果で分岐する場合は `OpResult` を確認します。状態の判定には `RegistryService.ReadValue(item)` を使い、`Present`、`Missing`、`Error` を区別してください。`Read<T>()` は値がない場合、読み取りに失敗した場合、型変換に失敗した場合のいずれも既定値を返します。

```csharp
// 同期レジストリ書き込み — 複数アイテムを一度に
RegistryService.Write(context,
    new RegistryItem(@"HKLM\...", "Value1", 1),
    new RegistryItem(@"HKLM\...", "Value2", 0)
);
RegistryService.DeleteValue(context, new RegistryItem(@"HKCU\...", "OldValue"));

await ServiceProcessService.ChangeServiceStartupTypeAsync(
    context,
    [new ServiceItem("DiagTrack", ServiceStartupType.Disabled),
     new ServiceItem("dmwappushservice", ServiceStartupType.Disabled)]);

// 変更前の状態に基づいてリバートコマンドを決める
var result = await context.Shell.CMDAsync(command, context, revertCommand, ct: context.CancellationToken);
if (!result.Ok)
{
    context.Logger.LogError("Command failed: {Error}", result.Error);
    return context.Changes.ToApplyResult();
}

// 読み取り専用の PowerShell クエリ
var usbStates = await context.Shell.QueryPowerShellAsync(
    "Get-CimInstance -Namespace root\\wmi -ClassName MSPower_DeviceEnable",
    context.Logger,
    ct: context.CancellationToken);
```

<h3 id="handling-async">非同期操作の扱い</h3>

同期のレジストリ操作では、処理後に `Task.FromResult(context.Changes.ToApplyResult())` を返せます。プロバイダーがタスクを返す場合は `await` を使い、指定できる場合は `context.CancellationToken` を渡します。

[単一サービス用のオーバーロード](../../optimizerDuck/Services/System/Primitives/ServiceProcessService.cs) はサービス制御マネージャーを同期的に呼び出し、完了済みのタスクを返します。一括処理ではサービスごとにキャンセルを確認します。

<h3 id="new-category">新しいカテゴリの作成</h3>

既存カテゴリに当てはまらない場合のみ。過度に細かいカテゴリは避けてください。

1. `Domain/Optimizations/Categories/YourCategory.cs` を作成します。
2. `IOptimizationCategory` を実装します。
3. `[OptimizationCategory(typeof(YourPage))]` を適用します — XAML ページも必要です（[新機能の構築](#building-new-features) を参照）。
4. `Domain/UI/OptimizationCategoryOrder.cs` の `OptimizationCategoryOrder` 列挙型にメンバーを追加し、並び順を整えます。
5. XAML ページは `ApplicationServiceCollectionExtensions.cs` の `services.AddAllOptimizationPages()` で自動登録されます。

<h3 id="helper-base-class">最適化ヘルパーベースクラスの作成</h3>

同じ処理を複数の最適化で使う場合は、中間の抽象クラスにまとめます。[GpuRegistryOptimization](../../optimizerDuck/Domain/Optimizations/Categories/Gpu.cs) は各 GPU の PnP デバイス ID からレジストリのクラスキーパスを特定します。特定できない GPU への書き込みはスキップします。状態の確認にも適用にも `CreateItems(path)` を使い、パスを特定できない場合は状態の確認で `null` を返します。

<h3 id="localization-keys-optimization">ローカライズキー</h3>

`Name` と `ShortDescription` を追加します。リスクが `Moderate` または `Risky` の場合と、`ImpactDirection.TradeOff` の影響がある場合は `TradeOff` も必要です。`Progress` と `Error` は処理に合わせて追加します。

```
Optimizer.{CategoryName}.{OptimizationKey}.Name
Optimizer.{CategoryName}.{OptimizationKey}.ShortDescription
Optimizer.{CategoryName}.{OptimizationKey}.TradeOff
Optimizer.{CategoryName}.{OptimizationKey}.Progress.{CustomKey}
Optimizer.{CategoryName}.{OptimizationKey}.Error.{CustomKey}
```

`CategoryName` = カテゴリクラス名（例：`Performance`）、`OptimizationKey` = ネストされたクラス名。

> [!IMPORTANT]
> `Translations.resx` と全翻訳ファイルでキーとプレースホルダーを揃えてください。

---

<h1 id="creating-a-customize-setting">カスタマイズ設定の作成</h1>

カスタマイズ設定は、Windows 設定を ON/OFF に切り替える UI コントロール（トグルスイッチ、ドロップダウン、数値入力）です。`Domain/Customize/Categories/` に配置されます。

<h3 id="customize-categories">カスタマイズカテゴリ</h3>

[CustomizeRegistry](../../optimizerDuck/Services/Customize/CustomizeRegistry.cs) は 47 項目を 6 ページに分けます。タスクバーとエクスプローラーの設定は履歴 ID に宣言元の型が含まれるため、`Preferences.cs` の入れ子クラスのままにします。`Taskbar` と `Explorer` の各セクションに応じて表示ページが決まります。

| ファイル | 対象 |
|---|---|
| `Desktop.cs` | デスクトップアイコン（PC、ごみ箱、ネットワーク、ユーザーファイル、コントロールパネル）、全体の表示/非表示、ショートカット矢印の表示 |
| `Preferences.cs` | 個人用設定およびタスクバーとエクスプローラーの設定定義 |
| `TaskbarSettings.cs` | 配置、ボタンの結合、ウィジェット、タスクビュー、検索、時計などを表示するページ |
| `FileExplorerSettings.cs` | 拡張子、隠しファイル、コンパクト表示、起動場所などを表示するページ |
| `Gaming.cs` | ゲームモード、ゲームバー、バックグラウンド録画、マウス加速度、フルスクリーン最適化、GPU スケジューリング |
| `SystemFeatures.cs` | 起動時の Num Lock、開発者モード、長いパス、バッテリー残量表示 |

各カテゴリクラスは `[CustomizeCategory(PageType = typeof(SomePage))]` 属性で UI ページと紐づけられています。

<h3 id="step-by-step-simple-registry-toggle">ステップバイステップ：シンプルなレジストリトグル</h3>

[`Preferences.TaskbarTaskViewButton`](../../optimizerDuck/Domain/Customize/Categories/Preferences.cs) は 1 つのレジストリ値でタスクビューボタンの表示を切り替えます。

1. `BaseCustomizeSetting` を継承し、`[CustomizeSetting]` でセクションとアイコンを指定します。
2. `RegistryToggles` にパス、値名、型、オンとオフの値を指定します。この例では `ShowTaskViewButton` がない場合、ボタンを表示する設定と判定します。
3. 変更後に必要な[リフレッシュスコープ](#the-refresh-scope-system)を選びます。この例では `CustomizeRefreshScope.TaskbarSettings` を使います。

<h3 id="registrytoggle-properties">RegistryToggle プロパティ</h3>

| プロパティ | 型 | デフォルト | 説明 |
|---|---|---|---|
| `Path` | `string` | 必須 | レジストリキーの完全パス（例：`@"HKCU\Software\..."`） |
| `Name` | `string` | 必須 | レジストリ値の名前 |
| `OnValues` | `IReadOnlyList<object?>` | `[1]` | オンと判定する値のリストです。`null` を含めると、値がない場合もオンになります。 |
| `OffValues` | `IReadOnlyList<object?>` | `[0]` | オフに設定する値のリストです。`null` を含めると、値がない場合もオフになります。 |
| `DefaultValue` | `object?` | `0` | 値が存在せず、`OnValues` と `OffValues` のどちらにも `null` がない場合の判定に使います。 |
| `IsOptional` | `bool` | `false` | 必須のトグルがある場合は、`true` の項目を状態判定から除外します。 |
| `ValueKind` | `RegistryValueKind` | `DWord` | レジストリ値の型（DWord、String など）。 |

`BaseCustomizeSetting.GetStateAsync()` は必須のトグルがすべてオンのときに `true` を返します。全項目が任意ならすべてを確認し、項目がなければ `false` を返します。読み取れない値はエラーになります。`RegistryToggle.SetState` は対象リストの先頭の値を書き込みます。先頭が `null` ならそのレジストリ値を削除します。

<h3 id="control-types">コントロールタイプ</h3>

| 型 | 表示形式 | 用途 |
|---|---|---|
| `Toggle` | ON/OFF スイッチ | ほとんどの設定（デフォルト） |
| `Dropdown` | `ComboBox` | 検索ボックスの表示やタスクバーの配置など、選択肢から 1 つ選ぶ設定 |
| `Option` | 横並びの `ListBox` | 選択肢の一覧から 1 つ選ぶ設定 |
| `NumberInt` | `NumberBox` | 整数 |
| `NumberFloat` | `NumberBox` | 小数 |
| `String` | テキスト入力 | 自由形式のテキスト |

[エディター](../../optimizerDuck/UI/Pages/Customize/Categories/SettingEditors.xaml) を指定するには `ControlType` をオーバーライドします。基底クラスはトグルとドロップダウンのバインディングを処理します。他の種類では値の取得と適用を実装してください。

```csharp
public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;
```

<h3 id="dropdown-with-options">オプション付きドロップダウン</h3>

[`Preferences.TaskbarAlignment`](../../optimizerDuck/Domain/Customize/Categories/Preferences.cs) は `Windows11Condition` を指定したドロップダウンです。`Option()` で `Center` と `Left` を `TaskbarAl` にバインドします。`Center` に `matchMissingAsDefault: true` を指定するため、値がないときは中央揃えになります。ラベルのキーは `Customize.{Category}.{Feature}.Options.{key}` です。

**複数**のレジストリ値に触れるオプションでは、明示的なバインディングを渡します：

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

基底クラスはバインディングから現在値を読み取り、ライブ値がどの宣言オプションにも一致しない場合はメモリ上だけの **「カスタム」**（または **「未設定」**）フォールバックを表示し、選択されたオプションのすべてのバインディングを書き込みます。一般的なケースではカスタムの `ApplyAsync` は不要です。

<h3 id="dynamic-options">動的オプション（プラットフォーム対応）</h3>

[`SearchBoxTaskbarMode`](../../optimizerDuck/Domain/Customize/Categories/Preferences.cs) は Windows 10 と Windows 11 で異なる選択肢と値を使います。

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

<h3 id="custom-logic-override">カスタムロジック（GetStateAsync / ApplyAsync のオーバーライド）</h3>

[MouseAcceleration](../../optimizerDuck/Domain/Customize/Categories/Gaming.cs) は `MouseSpeed` を読み取ってスイッチの状態を判断します。書き込み時は `RegistryService.Write(call, ...)` で `MouseSpeed` と 2 つのしきい値をまとめて設定します。

`ApplyAsync(object? value, OpCall call)` をオーバーライドする場合は、プロバイダーの `OpResult` を返します。`NeedsPostAction && call.Changes.HasConfirmedMutation` のときは `await ExecutePostActionAsync()` を呼び出します。後の書き込みが失敗しても、先に成功した変更を反映するために更新が必要な場合があります。

<h3 id="state-detection-retry">リトライ付きの状態検出</h3>

書き込み後、`CustomizeItemViewModel` は `GetStateWithRetryAsync()` で 80 ミリ秒間隔で最大 3 回、トグルの状態を読み取ります。連続する 2 回の値が一致すれば、その値を採用します。一致しなければ最後の読み取り結果を使います。最後の読み取りに失敗した場合は、再び読み取れるまで設定を操作できません。ドロップダウンの選択値は別に読み取ります。

<h3 id="non-registry-deps">非レジストリ依存のカスタムロジック</h3>

[ShortcutArrow](../../optimizerDuck/Domain/Customize/Categories/Desktop.cs) は既存のオーバーレイを確認し、埋め込みアイコンを検証します。値が存在しない場合だけ書き込み、削除するのは読み取った値と現在の値が一致する場合だけです。書き込み後は Windows の設定を再度読み取って結果を確認します。

<h3 id="recommendation-system">レコメンデーションシステム</h3>

`[CustomizeSetting]` で `Recommendation` を指定します。例として `TaskbarWidgets` は `RecommendationState.Off` を使います。

- **`On`**: オン推奨 — システム改善
- **`Off`**: オフ推奨 — システム改善
- **`Depends`**: ユーザーのニーズ/構成に依存
- **`Experimental`**: 不安定な可能性、注意して使用
- **`None`**（デフォルト）: レコメンデーション非表示

理由はローカライズキーで追加できます：`Customize.{Category}.{Feature}.Recommendation.Reason`。

<h3 id="what-to-override-per-pattern">パターンごとのオーバーライド</h3>

| シナリオ | オーバーライド |
|---|---|
| シンプルなレジストリトグル | `RegistryToggles` + `RefreshScope` |
| 複数のレジストリトグル（例：ゲームモード 2 値） | `RegistryToggles`（すべてリスト） |
| ドロップダウン / オプション | `ControlType` → `Dropdown` + `GetOptions()` で `Option(...)` バインディング |
| 複数値ロジック（例：マウス加速度 3 値） | `GetStateAsync()` + `ApplyAsync()` + `GetWatchedRegistryPaths()` |
| レジストリ操作のない設定 | `GetStateAsync()` + `ApplyAsync()`（完全カスタム） |
| カスタムリフレッシュ動作 | `RefreshScope`（フラグのみ）または `ExecutePostActionAsync()`（完全オーバーライド） |
| 収束チェック付き状態検出 | `GetStateWithRetryAsync()`（組み込み — オーバーライド不要） |
| Windows バージョンごとの動的オプション | `GetOptions()` を条件付きでオーバーライド |
| 埋め込みリソース抽出 | カスタム `ApplyAsync` で `EmbeddedResourceHelper.TryExtract()` |
| 互換性ゲート | `[CustomizeSetting]` 属性の `Condition = typeof(...)` |

<h3 id="create-a-new-customize-category">新しいカテゴリの作成</h3>

1. `Domain/Customize/Categories/YourCategory.cs` を作成します。
2. `[CustomizeCategory(PageType = typeof(YourPage))]` 付きで `ICustomizeCategory` を実装します。
3. `Domain/UI/CustomizeOrder.cs` の `CustomizeOrder` 列挙型にメンバーを追加します。
4. XAML ページを作成します（`UI/Pages/Customize/Categories/` に新しいクラス）。
5. ページは `ApplicationServiceCollectionExtensions.cs` の `services.AddAllCustomizeCategoryPages()` で自動登録されます。

<h3 id="localization-keys-customize">カスタマイズ設定のローカライズキー</h3>

```
Customize.{CategoryName}.{SettingKey}.Name
Customize.{CategoryName}.{SettingKey}.Description
Customize.{CategoryName}.{SettingKey}.Options.{OptionKey}    (SettingOption 使用時)
Customize.{CategoryName}.{SettingKey}.Recommendation.Reason   (Recommendation != None のとき)
Customize.{CategoryName}.Section.{SectionName}                (セクションヘッダー用)
```

---

<h1 id="the-condition-system">条件システム</h1>

条件を使うと、最適化やカスタマイズ設定を互換性チェックでゲートし、「お使いのシステムではサポートされていません」と UI に表示できます。動作しないものを適用する代わりになります。

<h3 id="core-concepts">中核概念</h3>

条件は `Domain/Conditions/` にあり、`Services/Conditions/` の静的 `ConditionEvaluator` が評価します。

| 要素 | 目的 |
|---|---|
| `ICondition` | コントラクト: `ConditionResult Evaluate(SystemInfo snapshot)`。実装には public のパラメータなしコンストラクタが必要（リフレクションでインスタンス化されるため）。 |
| `ConditionBase` | 共通ヘルパーを持つ任意の基底クラス（例：OS ビルド番号解析の `TryGetOsBuild`）。 |
| `ConditionResult` | 結果: `Available`、`Unsupported(title, description)`、または `Error()`。ローカライズテキストはプロバイダー経由で遅延解決。 |
| `ConditionState` | `Available`、`Unsupported`、`Error`。 |
| `ConditionValidation` | 検出時に `Condition = typeof(...)` メタデータを検証し、設定ミスを起動時に早期検出。 |
| `WindowsBuilds` | OS ビルド番号の定数（例：`Windows11`、`Windows11_24H2`）。 |

`Unsupported` のみが操作をブロックします。`Error` は操作を妨げません。スナップショットが未取得なら `ConditionEvaluator` は評価を省略します。最適化では適用済み、またはバックアップがある項目を元に戻す操作が可能です。カスタマイズでは非対応の設定を編集できません。

<h3 id="declaring-a-condition">条件の宣言</h3>

`[Optimization]` または `[CustomizeSetting]` で `Condition` を指定します。[`DisableRecall`](../../optimizerDuck/Domain/Optimizations/Categories/AI.cs) は `RecallInstalledCondition`、[`TaskbarWidgets`](../../optimizerDuck/Domain/Customize/Categories/Preferences.cs) は `Windows11Condition` を使います。

<h3 id="built-in-conditions">組み込み条件</h3>

既製の条件は `Domain/Conditions/BuiltIn/` にあります — 完全で最新の一覧はそのフォルダを確認してください。例：

| 条件 | 一致対象 |
|---|---|
| `Windows10Condition` / `Windows11Condition` | ビルド番号による OS バージョン |
| `Windows11_24H2OrGreaterCondition` | Windows 11 24H2（ビルド 26100）以降 |
| `CpuBrandCondition` / `GpuBrandCondition` | CPU/GPU ベンダー（Intel、AMD、NVIDIA） |
| `MinimumRamCondition`（基底）/ `SixteenGbRamCondition` | 最小搭載 RAM |
| `RegistryKeyExistsCondition` | レジストリキーの存在 |
| `ServiceExistsCondition` | Windows サービスの存在 |
| `RecallInstalledCondition` | Windows Recall の存在 |

<h3 id="writing-a-custom-condition">カスタム条件の作成</h3>

```csharp
public sealed class MyCondition : ConditionBase
{
    public override ConditionResult Evaluate(SystemInfo snapshot)
    {
        // ConditionBase.TryGetOsBuild は "22631.xxxx" を 22631 に解析
        if (TryGetOsBuild(snapshot, out var build) && build >= 22000)
            return ConditionResult.Available;

        return ConditionResult.Unsupported(
            () => Loc.Instance["Condition.MyCondition.Title"],
            () => Loc.Instance["Condition.MyCondition.Description"]);
    }
}
```

ガイドライン：

- システムが通過したら **`Available`** を、そうでなければ **`Unsupported(title, description)`** を返します。
- 予期しない失敗には `ConditionResult.Error()` を使う（または throw — `ConditionEvaluator` がキャッチして `Error` に変換）。エラーはブロックしません。
- ユーザー向けテキストはローカライズプロバイダー（`() => Loc.Instance[...]`）の後ろに置き、読み取り時に現在のカルチャが反映されるようにします。
- クラスに **public のパラメータなしコンストラクタ**を与えます（追加しないか、明示的な空コンストラクタを追加）。

<h3 id="how-conditions-evaluated">評価の仕組み</h3>

1. 検出処理が `ConditionValidation.Validate(...)` を呼び、宣言された型が `ICondition` を実装し構築可能であることを確認します。
2. UI は `ConditionEvaluator.Evaluate(conditionType, snapshot, logger)` を呼び出します。条件インスタンスをキャッシュし、決して例外を投げません。
3. UI が評価結果に応じて編集を制限します。バックアップのある最適化では[リバート](#revert-system)を利用できるようにしてください。

---

<h1 id="the-refresh-scope-system">リフレッシュスコープシステム</h1>

カスタマイズ設定が状態を変更すると、Windows の各サーフェスごとに異なるリフレッシュ戦略が必要です。`CustomizeRefreshScope` の `[Flags]` 列挙型がこれを細かく制御します。

<h3 id="available-flags">利用可能なフラグ</h3>

| メンバー | 値 | 効果 | P/Invoke |
|---|---|---|---|
| `None` | `0` | リフレッシュなし | — |
| `Settings` | `1 << 0` | `WM_SETTINGCHANGE` をブロードキャスト | `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE)` |
| `Associations` | `1 << 1` | ファイル関連付け/アイコンキャッシュの変更をシェルに通知 | `SHChangeNotify(SHCNE_ASSOCCHANGED)` |
| `Desktop` | `1 << 2` | デスクトップアイコンリスト（`SysListView32`）の再描画を強制 | `LVM_REFRESH` + `LVM_UPDATE` |
| `Taskbar` | `1 << 3` | タスクバー向け `WM_SETTINGCHANGE`（"TraySettings"）をブロードキャスト | `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, "TraySettings")` |
| `PolicyUpdate` | `1 << 4` | ユーザー単位パラメータのため `SPIF_SENDCHANGE` 付き `SystemParametersInfo` をプッシュ | `SystemParametersInfo` |
| `Theme` | `1 << 5` | `WM_THEMECHANGED` をブロードキャスト | `SendMessageTimeout(HWND_BROADCAST, WM_THEMECHANGED)` |
| `DesktopIconCache` | `1 << 6` | `HideIcons` を読み、表示状態が異なる場合だけ `WM_COMMAND 0x7402` を通知 | `SendMessageTimeout` |

<h3 id="named-composites">名前付きコンポジット</h3>

| 名前 | 構成 | 使用例 |
|---|---|---|
| `Default` | `Settings \| Associations` | 一般的なエクスプローラーレベルの設定 |
| `DesktopIcons` | `Settings \| Desktop` | 個別デスクトップアイコンの表示/非表示 |
| `HideDesktopIcons` | `Settings \| DesktopIconCache` | 「すべてのデスクトップアイコンを非表示」トグル |
| `TaskbarSettings` | `Settings \| Taskbar` | タスクバー配置、ウィジェット、タスクビュー、タスク終了 |
| `ExplorerView` | `Settings \| Associations \| PolicyUpdate` | ファイル拡張子、隠しファイル、コンパクトビュー |

<h3 id="how-refresh-flows">リフレッシュの流れ</h3>

1. `BaseCustomizeSetting.ApplyAsync(value, call)` がトグルまたは選択したオプションのバインディングを適用します。
2. `NeedsPostAction && call.Changes.HasConfirmedMutation` の場合に `await ExecutePostActionAsync()` を呼び出します。後の書き込みが失敗しても、先に変更した設定の反映が必要な場合があります。
3. 既定の実装は `RefreshScope` に応じて `SystemRefreshService` を呼び出します。

`ApplyAsync` をオーバーライドし、基底クラスの処理を使わない場合も、同じ条件を確認してから `await ExecutePostActionAsync()` を呼び出してください。

---

<h1 id="building-new-features">新機能の構築</h1>

新しいページやツール（例：「ネットワークモニター」）を追加する場合：

1. **まず GitHub Issue を作成する** — 機能、ユースケース、設計を説明し、メンテナのフィードバックを待ちます。
2. Windows の操作を `Services/UI/` または `Services/System/` に実装します。変更は `OperationRunner` を通してください。
3. `UI/ViewModels/Pages/` に ViewModel を追加します。[ViewModel](../../optimizerDuck/UI/ViewModels/ViewModel.cs) は `LocalizedObject` を継承し、`INavigationAware` を実装しています。
4. `UI/Pages/` に XAML ページとコードビハインドを追加し、コンストラクターで ViewModel を受け取ります。

<h3 id="di-registration-pattern">DI 登録パターン</h3>

ページと ViewModel は [`AddOptimizerApplication`](../../optimizerDuck/ApplicationServiceCollectionExtensions.cs) にシングルトンとして登録します。ナビゲーションには `INavigationService` を使います。最適化とカスタマイズのカテゴリページは自動登録されます。

サイドバーにツールを追加する場合は、[`MainWindow.xaml`](../../optimizerDuck/UI/Windows/MainWindow.xaml) にナビゲーション項目を追加し、`TargetPageType` に新しいページを指定します。

```csharp
services.AddSingleton<StartupManagerService>();
services.AddSingleton<StartupManagerViewModel>();
services.AddSingleton<StartupManagerPage>();

services.AddTransient<LegalDialogViewModel>();
services.AddTransient<optimizerDuck.UI.Dialogs.LegalDialog>();
```

[MainWindow](../../optimizerDuck/UI/Windows/MainWindow.xaml.cs) は表示のたびに新しい `LegalDialog` を取得します。`ChangeSet` など操作ごとの状態は DI に登録しないでください。

<h3 id="system-services">システムサービスリファレンス</h3>

| サービス | 目的 |
|---|---|
| `SystemInfoService` | `OptimizationContext` と条件システムが使う `SystemInfo`（CPU、RAM、GPU、OS、ディスク）を提供。 |
| `StreamService` | `OptimizationContext.StreamService` から `TryDownloadAsync()` を呼べます。組み込みの電源プランは埋め込みリソースから取得します。 |
| `UpdaterService` | GitHub リリースの更新確認。Dashboard に更新プロンプトを表示。 |
| `RegistryWatcher` | 外部変更を監視して UI にリフレッシュ通知。`IRegistryWatcher` を実装。 |
| `BloatwareService` | AppX パッケージを一覧表示し、`Safe`、`Caution`、`Unknown` に分類します。 |
| `DiskCleanupService` | クリーンアップ対象（一時ファイル、キャッシュ、ログ）をスキャン。 |
| `StartupManagerService` | スタートアップアプリとスケジュールタスクを一覧・管理。 |
| `ConditionEvaluator` | 互換性条件を評価する静的エントリポイント（[条件システム](#the-condition-system) を参照）。 |

---

<h1 id="revert-system">リバートシステム</h1>

`OperationRunner` は最適化のリバート手順を `%LocalAppData%\optimizerDuck\Revert\{optimizationId}.json` に保存します。スキップしたステップや元に戻せない操作は保存されません。カスタマイズやツールの操作ではこの保存機能は無効です。

1. `OptimizationService.ApplyAsync` が `RevertPersistence.Enabled` を指定した `OperationRequest` を渡します。`OperationRunner` は対象 ID のロックを取得し、バックアップと一時ファイルへのアクセスを確認してからプロバイダーを呼び出します。
2. プロバイダーは結果を `context.Changes` に記録します。途中で失敗しても、それまでに成功した書き込みのリバート手順は残してください。
3. 結果を報告する前に、`OperationRunner` は `RevertManager.SaveRevertDataAsync` で手順の保存を試みます。例外やキャンセルの前に行った変更も対象です。保存に失敗すると、その旨が結果に表示され、その実行のリトライは無効になります。

<h3 id="explicit-context-jp">明示的コンテキスト（OpCall / ChangeSet / OpResult）</h3>

| 要素 | 役割 |
|---|---|
| `OpCall` | 操作ごとに `Changes`、`Logger`、`CancellationToken` を渡します。`ApplyAsync` が受け取る `OptimizationContext` には `Snapshot`、`StreamService`、`Shell`、`PowerPlans`、`Options` もあります。 |
| `ChangeSet` | スレッドセーフな変更コレクターです。元に戻せるステップは `call.Changes.Add(name, description, ok, revert, error)` で記録します。 |
| `Change` | 1 件の処理の記録です。実行中の `Index` とリバートファイルの `Index` は別々に採番されます。 |
| `OpResult` | 1 回の操作の結果です。`Ok` を確認し、失敗した場合は `Error` をログに記録します。 |
| `context.Changes.ToApplyResult()` | 記録が空、または成功が 1 件以上あれば成功を返します。すべて失敗した場合は、最初に見つかったエラーか代替メッセージを返します。 |

失敗したステップは `call.Changes` に記録し、失敗を示す `OpResult` を返してください。同じ失敗を例外として再度報告する必要はありません。安全に繰り返せる場合だけ `Retry` を設定し、リトライ時に渡された新しい `OpCall` を使います。リトライは `OptimizationService` が処理します。最適化から `RevertManager` を直接呼び出さないでください。

変更前に目的の状態なら `Skip`、対象がなければ `NotApplicable`、Windows が書き込み要求を拒否し、変更がなかった場合は `Refused` を記録します。これらだけの実行結果は `NothingToDo` です。変更がなく失敗した場合は `Failed` です。元に戻せない変更は `Irreversible` として記録します。**詳細と履歴** 用に `%LocalAppData%\optimizerDuck\History\{id}.json` へのレポート保存を試みます。このレポートから設定を復元したり、現在の状態を確認したりすることはできません。

<h3 id="step-types-jp">ステップタイプ</h3>

| ステップタイプ | 記録内容 | 記録元 |
|---|---|---|
| **`RegistryRevertStep`** | 変更前のレジストリ値またはキーの状態 | `RegistryService.Write()`、`DeleteValue()`、`CreateSubKey()`、`DeleteSubKeyTree()` |
| **`ServiceRevertStep`** | 元のサービス起動タイプ | `ServiceProcessService.ChangeServiceStartupTypeAsync()` |
| **`ScheduledTaskRevertStep`** | 元のタスク状態（有効/無効） | `ScheduledTaskService.DisableTask()`、`EnableTask()` |
| **`ShellRevertStep`** | 元に戻すシェルコマンド | `context.Shell.CMDAsync()`、`context.Shell.PowerShellAsync()` — `revertCommand` パラメータを渡す |
| **`UsbPowerRevertStep`** | デバイスごとの USB 電源設定 | `DisableUSBPowerSaving` |
| **`HibernationRevertStep`** | 休止状態ファイルが存在していたかどうか | `DisableHibernateAndFastStartup` |
| **`PowerPlanRevertStep`** | 変更前またはインストールした電源プランの ID | `PowerPlanChanges.Activate()`、`InstallAsync()` |
| **`PowerSettingRevertStep`** | 変更前の AC 電源時とバッテリー駆動時の値 | `PowerPlanChanges.WriteSetting()` |

<h3 id="revert-command">シェル呼び出しへのリバートコマンド追加</h3>

`CMDAsync` や `PowerShellAsync` に `revertCommand` を渡すのは、変更前の状態に戻せる場合だけです。`ShellRevertStep` はコマンドの終了コードを確認します。設定を読み直して確認する必要があれば、対象に応じた専用のステップを使ってください。

<h3 id="revert-data-format-jp">リバートデータ形式</h3>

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

最適化の再適用やリトライ時に、`RevertManager` は新しいリバート手順を追記し、各エントリに `Index` と `EntryId` を割り当てます。リバートに成功した箇所は、ほかの手順が残っている間は `null` になります。最後の手順を取り除くとファイルを削除します。

<h3 id="key-details-jp">重要な詳細</h3>

- **バックアップ**はアプリ外で設定を変更した後も残ることがあります。バックアップがあり、実際の設定が目標と異なる場合は `Drifted`、判定できない場合は `Unverified` です。オプション情報のない旧形式のバックアップでもリバートは可能です。
- **アトミック書き込み**で保存済みのファイルを保護します。一時ファイルをディスクにフラッシュしてから、所定の場所に移動するか既存のファイルと置き換えます。Windows の設定変更から保存までの間にクラッシュやストレージ障害が発生すると、その変更のリバートデータが残らないことがあります。
- 適用、リトライ、リバートはプロセス間で **ID ごとのファイルロック**を共有します。共有違反が発生した場合はロックの取得かキャンセルまで待ちます。
- リバートは **インデックスの降順**に実行します。失敗したステップと対象が重なる古いステップは保留し、独立したステップは続行できます。進捗の保存に失敗した場合は処理を中断します。
- 後から**リバートを再試行**する際は、元のエントリが今も一致し、より新しいエントリが処理を妨げていないことを確認します。
- レジストリ、サービス、スケジュールタスクは再読み取りで結果を**検証**します。読み取れないステップや未知の型は復旧のためファイルに残します。

---

<h1 id="testing">テスト</h1>

テストは **xUnit v3** を使い、実 I/O による統合スタイルのアプローチを取ります。

<h3 id="test-patterns-jp">テストパターン</h3>

| パターン | 詳細 |
|---|---|
| **モックライブラリなし** | すべてのテストダブルはインターフェイスを実装する手書きクラス |
| **実際の I/O** | 実際のファイルシステム（リバート JSON ファイル）、実際のレジストリ（`HKCU\Software\TestOptimizerDuck*`）、実際のプロセス実行（CMD、PowerShell） |
| **クリーンアップ** | `try/finally` または `IDisposable` でテスト成果物を削除 |
| **命名** | `{Method}_{Scenario}_{ExpectedResult}` — 例: `ApplyAsync_Success_PersistsRevertDataFile` |
| **ログ記録** | DI ログパラメータには `NullLogger<T>.Instance` / `NullLoggerFactory.Instance` を使用 |
| **STA スレッド** | WPF コンポーネントを含むテストは `RunInStaThreadAsync` ヘルパー（STA スレッド + `TaskCompletionSource`）を使用 |

<h3 id="test-structure-jp">テスト構成</h3>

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

`Services/System/Primitives/` のプロバイダーのテストは [optimizerDuck.Test/Services/OptimizationServices](../../optimizerDuck.Test/Services/OptimizationServices) に、ドメインモデルのテストは `optimizerDuck.Test/Domain/` の対応するフォルダーに配置します。アプリのテストはプロセス全体の状態を共有するため、直列に実行します。

<h3 id="running-tests-jp">テストの実行</h3>

リポジトリのルートで Microsoft.Testing.Platform を使って `dotnet test` を実行します。クラスとメソッドを指定する例では、ビルド済みの Release 版を使います。

```powershell
# アプリのテストをビルドして実行
dotnet test --project optimizerDuck.Test/optimizerDuck.Test.csproj -c Release

# クラスを 1 つ指定して実行
dotnet test --project optimizerDuck.Test/optimizerDuck.Test.csproj -c Release --no-build --filter-class "*UpdaterServiceTests*"

# メソッドを 1 つ指定して実行
dotnet test --project optimizerDuck.Test/optimizerDuck.Test.csproj -c Release --no-build --filter-method "*BuildUserAgentHeader_NamesTheRunningBuild"
```

<h3 id="ci-integration-jp">CI 統合</h3>

[CI](../../.github/workflows/ci.yml) はアプリのテストに xUnit のコンソールランナーを使い、コントロールのテストを別のステップで実行します。

```powershell
dotnet restore optimizerDuck.slnx
dotnet build optimizerDuck.slnx --configuration Release --no-restore
dotnet run --project optimizerDuck.Test/optimizerDuck.Test.csproj --configuration Release --no-build -- -longRunning 30
dotnet test --project upstream/wpfui/tests/Wpf.Ui.UnitTests/Wpf.Ui.UnitTests.csproj --configuration Release
```

`-longRunning 30` は 30 秒を超えるテストを報告します。テストを停止することはありません。

<h3 id="writing-tests-jp">プロバイダーサービスのテスト作成</h3>

[OptimizationServiceTests](../../optimizerDuck.Test/Services/OptimizationServiceTests.cs) の `ApplyAsync_Success_PersistsRevertDataFile` は、元に戻せるステップを記録し、結果と保存ファイルの両方を確認します。クリーンアップ前に最適化 ID とリバート手順を検証してください。

[OperationRunnerTests](../../optimizerDuck.Test/Services/OperationRunnerTests.cs) では、一部だけ実行された場合、保存が無効な場合、書き込みの前後でストレージ障害が起きた場合を確認できます。

---

<h1 id="coding-standards">コーディング規約</h1>

<h3 id="language-features-jp">言語機能</h3>

| 機能 | 使用 | 備考 |
|---|---|---|
| ファイルスコープ名前空間 | はい | `namespace X.Y;` |
| コレクション式 | はい | 空は `[]`、リストは `[item1, item2]` |
| プライマリコンストラクタ | はい | サービスやシンプルな型で使用 |
| 暗黙的 using | はい | `.csproj` で有効 |
| Null 許容参照型 | はい | `<Nullable>enable</Nullable>` — null を適切に処理 |
| 拡張メソッド（`extension(T type)`） | はい | C# 13 機能、`OptimizationTagsToDisplay` で使用 |

<h3 id="naming-conventions-jp">命名規則</h3>

| 要素 | 規則 | 例 |
|---|---|---|
| クラス、列挙型、インターフェイス、メソッド、プロパティ | `PascalCase` | `RegistryService`、`ApplyAsync` |
| プライベートフィールド | `_camelCase` | `_lastError` |
| ローカル変数、パラメータ | `camelCase` | `progress`、`serviceName` |
| 非同期メソッド | `*Async` サフィックス | `ChangeServiceStartupTypeAsync`、`CMDAsync` |
| 定数 | `PascalCase` / `_PascalCase` | `MaxRetries` / `_defaultTimeout` |

<h3 id="formatting-jp">フォーマット</h3>

| 設定 | 値 |
|---|---|
| インデント | 4 スペース（タブなし） |
| 行末 | LF |
| エンコーディング | UTF-8 |
| 最大行長 | 100 文字 |
| 末尾の空白 | 削除 |
| 末尾の改行 | 必須 |
| フォーマッター | **CSharpier** — コミット前に `csharpier format .`（`csharpier check .` で検証） |
| CA1416 | `.editorconfig` で抑制 — すべて Windows 専用 |

<h3 id="code-style-jp">コードスタイル</h3>

- **ハードコードされた文字列は禁止** — 常に `Translations.KeyName` または `Loc.Instance["Key"]`
- **コメントは最小限に** — 既存コードにはほとんどありません。不要なコメントを追加しないこと。
- **既存のライブラリを優先**（新しい依存関係より）
- **小さく焦点を絞った変更を優先**（大きなリファクタより）
- **マシン固有のパスやシークレットをコミットしない**

<h3 id="dependency-injection-jp">依存性注入</h3>

- サービス、ViewModel、ページは `ApplicationServiceCollectionExtensions.cs` で登録します。多くはシングルトンです。`LegalDialog` とその ViewModel はトランジェントです。
- コンストラクタ注入を使用：`public class Foo(Bar bar, Baz baz)` または `public class Foo(ILogger<Foo> logger)`。
- `ShellService` と `ProcessRunner` は DI シングルトンです。`RegistryService`、`ScheduledTaskService`、`ServiceProcessService` は静的サービスです。シェルと電源プランのサービスは `IRevertStep.ExecuteAsync(RevertContext, ILogger)` の実行コンテキストで渡されます。
- テストダブルは手書き（モックライブラリなし）。

<h3 id="error-handling-jp">エラー処理</h3>

| レイヤー | プラクティス |
|---|---|
| **最適化** | スローせず `ApplyResult.False("reason")` を返す（早期終了の失敗時のみ）。ステップ単位の失敗追跡は `call.Changes` への記録に任せる。 |
| **プロバイダーサービス** | エラーをログに出力し、失敗したステップを記録します。安全に繰り返せるステップだけにリトライ処理を指定します。 |
| **ViewModel** | コマンドハンドラーで例外をキャッチし、ユーザーフレンドリーなスナックバーを表示。 |
| **条件** | `ConditionResult.Error()` を返すか throw — `ConditionEvaluator` がキャッチして `Error`（ブロックしない）に変換。 |
| **してはいけない** | 処理できない例外のキャッチ。すべての例外を黙って握りつぶさない。 |

<h3 id="global-error-handling-jp">グローバルエラー処理</h3>

`App.xaml.cs` は 3 つのグローバル例外ハンドラを登録します：

- `AppDomain.CurrentDomain.UnhandledException` — 致命的例外を捕捉
- `TaskScheduler.UnobservedTaskException` — 未監視のタスク例外を捕捉
- `DispatcherUnhandledException` — 未処理の UI スレッド例外を捕捉

例外の詳細は `%LocalAppData%\optimizerDuck\Crashes\crash_*.log` に記録されます。書き込みに失敗した場合はログが残らないことがあります。

---

<h1 id="localization">ローカライズ</h1>

<h3 id="resx-files-jp">RESX ファイル</h3>

UI に表示する文字列は `Resources/Languages/Translations.resx` と全翻訳ファイルに追加し、キーとプレースホルダーを揃えます。C# では `Loc.Instance["Key"]` を使います。

- `Translations.Designer.cs` は**直接編集しないでください** — 自動生成です。
- [ResXManager](https://marketplace.visualstudio.com/items?itemName=TomEnglert.ResXManager)（VS）または Rider 組み込みのリソースエディタを使用します。
- `{0}`、`{1}` などのフォーマットパラメータは正確に保持してください。
- 文字列は簡潔に — 一部の UI カードには幅制限があります。

<h3 id="available-locales-jp">利用可能なロケール</h3>

アプリには英語と 19 言語の翻訳が含まれます。言語選択には [SupportedLanguages.All](../../optimizerDuck/Domain/UI/SupportedLanguages.cs) を使います。[Resources/Languages](../../optimizerDuck/Resources/Languages) に英語の `Translations.resx` と各言語の `Translations.{locale}.resx` があります。

<h3 id="adding-a-new-language-jp">新しい言語の追加</h3>

1. `Translations.resx` と同じキーとプレースホルダーで `Translations.{locale}.resx` を作成します。
2. `de-DE` などの既存の項目を参考に、`SupportedLanguages.All` に表示名とカルチャを追加します。
3. [optimizerDuck.csproj](../../optimizerDuck/optimizerDuck.csproj) の `SatelliteResourceLanguages` にカルチャを追加します。
4. [LanguageManagerTests](../../optimizerDuck.Test/Services/Configuration/LanguageManagerTests.cs) を実行し、リポジトリのルートでリソースを検証します。

```powershell
python .agents/skills/resx-translation/helpers/resx_audit.py optimizerDuck/Resources/Languages --check-designer --no-untranslated
```

<h3 id="runtime-language-switching-jp">ランタイム言語切り替え</h3>

アプリは再起動なしで言語を切り替えできます（`Loc.Instance.ChangeCulture`）。ベストプラクティス：

- ランタイムで更新すべき C# 文字列には `Loc.Instance["Key"]` または `Loc.Instance["Key", arg0, arg1]`（内部で `string.Format`）を使用します。
- 言語のプレビューと保存は [LegalDialogViewModel](../../optimizerDuck/UI/ViewModels/Dialogs/LegalDialogViewModel.cs) を参照してください。`SettingEdit` は最新の保存が失敗した場合にだけ保存済みの言語に戻します。
- 開いたまま言語が変わるダイアログでは、`ContentDialog` のプロパティを `Loc.Instance` にバインドしてタイトル/ボタンがライブ更新されるようにします：

```csharp
dialog.SetBinding(ContentDialog.TitleProperty,
    new Binding("[LegalDialog.Title]") { Source = Loc.Instance, Mode = BindingMode.OneWay });
dialog.SetBinding(ContentDialog.PrimaryButtonTextProperty,
    new Binding("[Button.Accept]") { Source = Loc.Instance, Mode = BindingMode.OneWay });
```

- 言語ピッカーには `SupportedLanguages.All` を再利用します（`ComboBox` で `DisplayMemberPath="DisplayName"`、`SelectedValuePath="Culture.Name"`、`SelectedValue="{Binding SelectedCultureName}"`）。

<h3 id="dialog-localization-jp">ダイアログのローカライズ</h3>

[LegalDialog](../../optimizerDuck/UI/Dialogs/LegalDialog.xaml) とその ViewModel は表示のたびに新しく生成されます。`InitializeOnceAsync` が `App.Language` と `App.Theme` を読み込みます。選択項目は `SelectedCultureName` と `SelectedTheme` にバインドしてください。

<h3 id="hardcoded-string-rule-jp">文字列ハードコードの禁止</h3>

**文字列をハードコードしないでください**。常に次を使用します：

```csharp
string title = Loc.Instance["Dashboard.Header.Title"];
string message = Loc.Instance["Dashboard.SystemInfo.Storage.DiskInfo", used, total, free];
string name = Loc.Instance[$"Optimizer.{category}.{key}.Name"];
```

XAML：

```xml
<!-- 引数なし -->
<ui:TextBlock Text="{ext:Loc Dashboard.Header.Title}" />

<!-- バインドされた引数付き -->
<ui:TextBlock Text="{ext:Loc Dashboard.UpdateInfoBar.Message, {Binding ViewModel.LatestVersion}}" />

<!-- ライブダイアログバインディング（Loc 変更時に更新） -->
<ui:TextBlock Text="{ext:Loc LegalDialog.Intro.Title}" />
```

---

<h1 id="pull-request-process">プルリクエストの手順</h1>

1. **`master` からブランチを作成** — master で直接作業しないこと：

   ```bash
   git checkout -b feature/your-feature-name
   # または
   git checkout -b fix/issue-number
   ```

2. **Conventional Commits でコミット**：

   | プレフィックス | 使用場面 |
   |---|---|
   | `feat:` | 新しい最適化や機能 |
   | `fix:` | バグ修正 |
   | `refactor:` | 動作を変えないコード再構成 |
   | `docs:` | ドキュメント更新 |
   | `test:` | テストの追加・修正 |
   | `i18n:` | 翻訳の更新 |
   | `chore:` | メンテナンス、ビルド設定、依存関係 |

3. アプリとコントロールの [CI コマンド](#ci-integration-jp) を実行します。プッシュ前に書式とステージ済みの変更を確認してください。

   ```powershell
   csharpier check .
   git status
   git diff --cached
   ```

4. **PR を開く**：
   - **何を**変え、**なぜ**変えたかを説明します。
   - UI 変更がある PR は**スクリーンショットを含めてください**。
   - 関連 Issue をリンク：`Closes #42`。
   - 作業中ならドラフトとしてマークします。

5. **レビュー**：メンテナがレビューします。フィードバックにオープンに、迅速に対応してください。

<h3 id="pr-checklist-jp">PR チェックリスト</h3>

- [ ] 既存のパターンに従っている（検出、属性、非同期命名）
- [ ] `Translations.resx` と全翻訳ファイルでキーとプレースホルダーが一致する
- [ ] 関連する場合は条件が宣言されている（[条件システム](#the-condition-system) を参照）
- [ ] `dotnet build` が成功（エラー 0 件）
- [ ] アプリとコントロールのテストが両方とも成功する
- [ ] `csharpier format .` を実行済み（`csharpier check .` で検証）
- [ ] ハードコード文字列なし
- [ ] リバートステップが適切に記録されている（該当する場合）
- [ ] UI 変更のスクリーンショットあり

---

<h1 id="issue-guidelines">Issue ガイドライン</h1>

- バグ報告にはテンプレートを使い、再現手順、期待した結果と実際の結果、Windows ビルド、関連するハードウェアを記入します。`%LocalAppData%\optimizerDuck\optimizerDuck.log` は関係する箇所だけを抜粋し、ユーザー名、パス、デバイス ID を削除してから共有してください。
- **機能リクエスト**：ユースケース、解決する問題、動作の仕方を説明します。
- **最適化の提案**：レジストリパス、サービス名、CLI コマンドを含めます。ドキュメントや信頼できる情報源へのリンクを付けます。
- **質問**：GitHub Discussions または [Discord](https://discord.gg/tDUBDCYw9Q) を利用してください。

---

<h1 id="faq--troubleshooting">FAQ とトラブルシューティング</h1>

<h3>ビルドが CA1416 エラーで失敗する</h3>

`.editorconfig` が CA1416 を抑制しています。それでも表示される場合は、master の最新 `.editorconfig` を使用しているか確認してください。このプロジェクトは Windows 専用です — `SupportedOSPlatform` ガードを追加しないでください。

<h3>最適化が UI に表示されない</h3>

チェックリスト：

- カテゴリクラス内の**ネストされた public クラス**ですか？
- カテゴリクラスは `IOptimizationCategory` を実装していますか？
- 最適化クラスは `BaseOptimization` を継承していますか？
- `[Optimization(Id = "...", ...)]` 属性がありますか？
- ローカライズキーは `Translations.resx` に追加されていますか？
- 最適化カテゴリはプリロード済みですか？（`OptimizationRegistry.IsPreloaded` を確認）
- `Condition` がブロックしていませんか？（次の質問を参照）

<h3>最適化/設定が「非対応」（ブロック）と表示される</h3>

- 属性に宣言された `Condition = typeof(...)` を確認してください。
- 条件型が `ICondition` を実装し、具象型で、public のパラメータなしコンストラクタを持つことを確認してください（`ConditionValidation` が起動時に強制します）。
- 最適化では、適用済みの項目やバックアップのある項目はリバート用に表示されます。カスタマイズでは非対応の項目を編集できません。

<h3>カスタマイズ設定が表示されない</h3>

- `[CustomizeSetting(Section = ..., Icon = ...)]` がありますか？（`Icon` は必須です。）
- `Section` の値のスペルは正しいですか？
- カテゴリクラスは正しい `[CustomizeCategory(PageType = ...)]` 属性を使っていますか？
- `Condition` がブロックしていませんか？

<h3>テスト後にリバートデータファイルがない</h3>

`TestAppDataFixture` が `Shared.RootDirectory` を一時フォルダーに設定します。クリーンアップ前に `Shared.RevertDirectory` を確認し、保存を有効にした状態で元に戻せるステップを記録したか確かめてください。

<h3>最適化の適用中に UI がフリーズする</h3>

UI スレッドで時間のかかる Windows API、`.Result`、`.Wait()` を呼んでいないか確認してください。プロバイダーのタスクには `await` を使います。`Task.FromResult` に渡す結果を求める同期処理は、呼び出し元のスレッドで実行されます。

<h3>GUID の生成方法</h3>

```powershell
# PowerShell
[guid]::NewGuid()
```

```bash
# コマンドライン（uuidgen が利用可能な場合）
uuidgen
```

<h3>翻訳がキー名として表示される</h3>

`Translations.resx` へのローカライズキーの追加を忘れています。期待されるキーパターンは [ローカライズ](#localization) セクションを確認してください。

<h3>リバート時に「No revert data」エラー</h3>

最適化の `Id` を確認します。新しい GUID で元のバックアップを参照することはできません。読み取れるバックアップは **最適化 > 旧バックアップ** を確認してください。`*.json.unreadable-*` が残っていても復元できる保証はありません。

<h3>新しいリバートステップタイプの追加方法</h3>

1. `Domain/Revert/Steps/` に `IRevertStep` を実装する新しいクラスを作成します。
2. `RevertManager` が検出できるように、一意の `Type`、引数のない公開コンストラクター、公開静的メソッド `FromData(JsonObject data)` を定義します。
3. `ToData()` と `ExecuteAsync(RevertContext context, ILogger logger)` を実装します。成功を返す前に、変更前の状態に戻ったことを確認します。
4. `call.Changes.Add(name, description, ok, revertStep)` でステップを記録します。

<h3>クラッシュセーフティの仕組み</h3>

- リバートファイルはアトミックに書き込まれます。保存前にクラッシュすると、変更のリバートデータが残らない場合があります。[リバートシステム](#revert-system) を参照してください。
- クラッシュログは `%localappdata%\optimizerDuck\Crashes\crash_*.log` に書き込み。
- `WmiHelper.Initialize()` が `ProcessExit` 時に WMI スコープを解放する処理を登録します。
- `App.xaml.cs` が 3 つのグローバル例外ハンドラを登録。

---

<div align="center">

<h2 id="credits">クレジット</h2>

マージされた PR の貢献者はリリースノートに記載されます。モジュールに大きく貢献した場合、ファイルヘッダー上部に作者タグを追加できます。

---

<h2 id="license">ライセンス</h2>

optimizerDuck に貢献することにより、あなたの貢献はプロジェクトの [GPL v3 ライセンス](../../LICENSE) の下でライセンスされることに同意したものとみなされます。

---

<p><i>optimizerDuck をより良くしてくれてありがとう。</i></p>

[![Contributors](https://contrib.rocks/image?repo=itsfatduck/optimizerDuck)](https://github.com/itsfatduck/optimizerDuck/graphs/contributors)

</div>
