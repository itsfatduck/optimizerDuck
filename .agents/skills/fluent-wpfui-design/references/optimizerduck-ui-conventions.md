# optimizerDuck UI conventions and contracts

Follow these repository tokens, custom controls, accent rules, and test contracts when building or updating views in `optimizerDuck`.

## Design tokens in `FluentDesign.xaml`

`App.xaml` merges `UI/Styles/FluentDesign.xaml`, `Converters.xaml`, `NavigationViewOverride.xaml`, and `ToolTipOverride.xaml` globally.

### Resource keys

| Key | Value | Purpose |
| :--- | :--- | :--- |
| `CornerRadiusSmall` | `4` | Buttons, inputs, status pills, and inner controls. |
| `CornerRadiusMedium` | `8` | Cards, list rows, dialogs, and overlays. |
| `CornerRadiusLarge` | `12` | Hero containers. |
| `PageMargin` | `42,32,42,0` | Root page padding applied by `PageRootStyle`. |
| `SectionMargin` | `0,0,0,24` | Bottom margin on `PageHeaderStyle`. Keep inner section gaps between `16px` and `20px` in hybrid layouts. |
| `CardPadding` | `16,14` | Standard card inner padding. |
| `ListRowPadding` | `16,12` | Compact list row inner padding. |
| `ToolbarPadding` | `8,6` | Search, filter, and sort toolbar padding. |
| `ControlGap` | `0,0,8,0` | Horizontal gap between sibling controls (`SearchBoxStyle`, `ToggleSwitch`, `ComboBox`). |
| `RowGap` | `0,0,0,8` | Vertical gap between sibling rows or cards. |

### Shared styles

- **Pages.** `PageRootStyle`, `PageHeaderStyle`, `PageTitleStyle`, `PageDescriptionStyle`, and `SectionHeaderStyle`.
- **Containers.** `ToolbarSurfaceStyle`, `CardSurfaceStyle`, `ListRowStyle`, `SubtlePillStyle` (limit to risk or live status pills), `IndexBadgeStyle`, and `RoundIconSurfaceStyle`.
- **Controls.** `SearchBoxStyle`, `TransparentButtonStyle`, `EmptyStatePanelStyle`, and `EmptyStateIconStyle`.
- **Dialogs.** `DialogRootStyle` (`MinWidth=420`), `DialogContentStackStyle`, and `DialogIconStyle` (defaults to `AccentYellowBrush`; override `Foreground` for warning or critical dialogs).
- **Global behaviors.** `ScrollViewer` attaches `SmoothScrollBehavior` (`Smoothing="0.20"`, `Multiplier="1.3"`). `Image` sets `RenderOptions.BitmapScalingMode="HighQuality"`, `SnapsToDevicePixels="True"`, and `UseLayoutRounding="True"`.

## Yellow accent system (`App.xaml.cs` `RefreshAccentBrushes`)

`optimizerDuck` switches accent palettes per theme so Light theme maintains at least `4.5:1` contrast:

| Role | Dark | Light | Dynamic resource key |
| :--- | :--- | :--- | :--- |
| Primary accent fill | `#FFF7C8` | `#8A5E00` | `AccentFillColorDefaultBrush`, `AccentButtonBackground` |
| Text on accent fill | `#000000` | `#FFFFFF` | `TextOnAccentFillColorPrimaryBrush`, `AccentButtonForeground` |
| Accent text and links | `#FFF7C8` | `#7A5800` | `AccentTextFillColorPrimaryBrush`, `HyperlinkButtonForeground` |
| Highlight icon accent | `#FFD114` | `#8A5E00` | `AccentYellowBrush` |

Never hardcode `#FFD114` in XAML because it fails contrast checks on Light backgrounds. Always bind `{DynamicResource AccentYellowBrush}` or `{DynamicResource AccentButtonBackground}`, and reserve accent fills for primary actions, active navigation bars, active toggles, hyperlinks, and focal icons.

## Reusable custom controls (`optimizerDuck/UI/Controls/`)

| Control | Key properties | Recommendation |
| :--- | :--- | :--- |
| `EmptyStateView` | `Symbol`, `Title`, `Description`, `ActionButtonText`, `ActionCommand` | Use for empty search results or empty pages, bound via `ZeroToVisibilityConverter` or `EmptyWhileNotLoadingConverter`. |
| `LoadingStateOverlay` | `IsLoading`, `DimBackground`, `Title`, `Subtitle` | Use for asynchronous page loading states. |
| `RiskBadge` | `Risk`, `RiskVisual` | Use for explicit risk levels (`Safe`, `Caution`, `Moderate`, `Risky`), hidden when `Unknown`. |
| `StateBadge` | `Background`, `Icon`, `IconBrush`, `Text`, `Command` | Use for clickable status pills (`AlreadyOptimal`, `Drifted`, `Applied`). |
| `TaskStateBadge` | `State`, `IsReady`, `IsRunning`, `IsEnabledState`, `IsDisabledState` | Use for task or startup state flags (`Ready`, `Running`, `Enabled`, `Disabled`). |
| `TriggerBadgeList` | `ItemsSource` | Use for scheduled task or startup trigger chips with tooltips. |
| `EmptyBadge` | No required properties | Use sparingly; hiding empty rows or showing a muted dash avoids pill clutter. |
| `FilledNavigationViewItem` | Same as `ui:NavigationViewItem` | Use for sidebar navigation entries so active icons switch to filled glyphs. |

## Converters (`optimizerDuck/UI/Styles/Converters.xaml`)

Reuse these registered converters instead of adding duplicates:

- **Visibility.** `BooleanToVisibilityConverter` (`BoolToVis`), `InverseBooleanToVisibilityConverter` (`InverseBoolToVis`), `GreaterThanZeroToVisibilityConverter`, `GreaterThanOneToVisibilityConverter`, `ZeroToVisibilityConverter`, `NotNullToVisibilityConverter`, `NotEmptyToVisibilityConverter`, `EmptyWhileNotLoadingConverter`, and `ProgressBarVisibilityConverter`.
- **Values and layout.** `InverseBooleanConverter`, `WidthToColumnConverter`, `ObjectToNullableDoubleConverter`, `SizeToBrushConverter`, `ProgressBarValueToBrushConverter`, `EnumDisplayConverter`, `NullToUnknownTextConverter`, `MBToGBConverter`, `BytesToGBConverter`, and `DeviceKindConverter`.

## Localization, RTL, and performance contracts

- **Localized copy.** Use `{ext:Loc Key}` (or `{ext:Loc Key, {Binding Arg}}`) in XAML and `Loc.Instance["Key"]` in C#. Never hardcode user-facing strings, sync all 20 locales with `.agents/skills/resx-translation/` scripts, and omit em dashes from translations.
- **RTL layout.** `MainWindow` binds `FlowDirection="{Binding Direction, Source={x:Static config:Loc.Instance}}"`. Use logical `Margin` values and avoid screen-space coordinate assumptions.
- **Virtualization.** For lists with more than 20 items, use `VirtualizingStackPanel` (`IsVirtualizing="True"`, `VirtualizationMode="Recycling"`, `ScrollUnit="Pixel"`, `CacheLength="1,1"`, `CacheLengthUnit="Page"`, and `ScrollViewer.CanContentScroll="True"`).
- **ViewModels and brushes.** Use `CommunityToolkit.Mvvm` (`[ObservableProperty]`, `[RelayCommand]`, `[NotifyPropertyChangedFor]`), inherit `LocalizedObject` for live language refresh, and call `Freeze()` on C#-constructed brushes.

## Verification and testing rules

- **Zero-warning build gate.** Both projects enable `<TreatWarningsAsErrors>` and `<EnforceCodeStyleInBuild>`. Unused imports or style violations fail `dotnet build optimizerDuck.slnx --configuration Release --no-restore`.
- **STA test helper.** Run UI tests through `RunInStaThreadAsync` (matching `optimizerDuck.Test/UI/ThemeAccentContrastTests.cs`). Never call `new Application()` in tests because it permanently binds `Application.Current` to one thread. Touch `_ = Application.Current; _ = PackUriHelper.UriSchemePack;` before creating `ThemesDictionary` or resolving `pack://` URIs inside a `Window` or `UserControl`.
- **Contrast checks.** Verify at least `4.5:1` text contrast on both Dark and Light themes. Do not lower `Opacity` below `1.0` on readable text using `TextFillColorSecondaryBrush` (`#9E000000` in Light theme) because that drops Light-theme contrast below `4.5:1`. Shift `Foreground` from `TextFillColorPrimaryBrush` to `TextFillColorSecondaryBrush` instead.
- **No nested `ScrollViewer` in option dialogs.** `ContentDialog` already wraps body content in `PART_ContentScroll`. Keep option dialogs free of inner `ScrollViewer` wrappers.
