# WPF-UI 4.3.0 API guide and WinUI 3 translation reference

All types, properties, enum values, and brushes in this guide are verified against `Wpf.Ui.dll` (`4.3.0`) and `Wpf.Ui.xml`. Run `..\scripts\inspect_wpfui.ps1` before using any unfamiliar symbol, brush key, or control property.

## WinUI 3 to WPF-UI 4.3.0 trap table

| WinUI 3 or toolkit pattern | Reality in WPF-UI 4.3.0 | Correct pattern |
| :--- | :--- | :--- |
| `<StackPanel Spacing="8">` | WPF `StackPanel` has no `Spacing` property. | Set `Margin` on child elements or use `Grid` row and column definitions. |
| `{x:Bind Property}` | WPF has no `{x:Bind}` markup extension. | Use `{Binding Property}`, and add `Mode=OneWay` for read-only displays. |
| `{ui:ThemeResource CardBackgroundFillColorDefaultBrush}` | `Wpf.Ui.Markup.ThemeResource` only contains `ControlElevationBorderBrush`, `CircleElevationBorderBrush`, and `AccentControlElevationBorderBrush`. | Use `{DynamicResource <BrushKey>}` so live Dark and Light switching updates brushes. |
| `{StaticResource CardBackgroundFillColorDefaultBrush}` | Freezes the startup theme brush and breaks runtime theme switches. | Use `{DynamicResource ...}` for theme colors and brushes. Use `{StaticResource ...}` only for `CornerRadius`, `Thickness`, `Style`, and converters. |
| `FontTypography="BodyLarge"` or `"BodyLargeStrong"` | Neither value exists in `Wpf.Ui.Controls.FontTypography`. | Choose from the seven valid values: `Caption`, `Body`, `BodyStrong`, `Subtitle`, `Title`, `TitleLarge`, or `Display`. |
| `SettingsCard` or `SettingsExpander` | These belong to CommunityToolkit.WinUI, not WPF-UI. | Use `ui:CardControl`, `ui:CardExpander`, or `ui:CardAction`. |
| `{DynamicResource SystemFillColorAttentionBrush}` | This key is absent in `Dark.xaml` and `Light.xaml`. Only `SystemFillColorAttention` (Color) and `SystemFillColorAttentionBackgroundBrush` exist. | Use `{DynamicResource AccentTextFillColorPrimaryBrush}` or `{DynamicResource AccentFillColorDefaultBrush}`, or wrap `<SolidColorBrush Color="{DynamicResource SystemFillColorAttention}" />`. |
| `Image.CornerRadius` on WPF `Image` | `System.Windows.Controls.Image` has no `CornerRadius` property. | Use `ui:Image` (`Wpf.Ui.Controls.Image`) when rounding image corners, or place `Image` inside a padded `Border`. |

## Typography ramp (`FontTypography`)

Verified styles in `Wpf.Ui` `ControlsDictionary`:

| `FontTypography` | Size and weight | Role in hybrid density |
| :--- | :--- | :--- |
| `Caption` | `12px`, `Normal` | Secondary descriptions, ` · `-joined metadata lines, timestamps, badge labels, and warnings. |
| `Body` | `14px`, `Normal` | Standard prose, settings values, key-value field values, and row descriptions. |
| `BodyStrong` | `14px`, `SemiBold` | Section headers inside compact dialogs, row titles, card titles, and option group titles. |
| `Subtitle` | `20px`, `SemiBold` | Dialog hero titles and major card or category headers. |
| `Title` | `28px`, `SemiBold` | Page header titles (`PageTitleStyle`). |
| `TitleLarge` | `40px`, `SemiBold` | Oversized display headers; avoid in routine utility pages. |
| `Display` | `68px`, `SemiBold` | Large standalone numeric hero displays; avoid in normal app views. |

`ui:TextBlock` also accepts `Appearance` (`Primary`, `Secondary`, `Tertiary`, `Disabled` via `TextColor`) or an explicit `Foreground="{DynamicResource TextFillColorSecondaryBrush}"`.

## Control catalog and recommendations

Add `xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"` to XAML files.

### Window and navigation

| Control | Verified properties | Usage recommendation |
| :--- | :--- | :--- |
| `FluentWindow` | `ExtendsContentIntoTitleBar`, `WindowBackdropType` (`None`, `Auto`, `Mica`, `Acrylic`, `Tabbed`), `WindowCornerPreference` | Root window shell; pairs with `ui:TitleBar` and `WindowBackdropType="Mica"` on Windows 11. |
| `TitleBar` | `Header`, `TrailingContent` | Custom title chrome; keep header items minimal (icon, title, version, and one or two icon buttons). |
| `NavigationView` | `PaneDisplayMode` (`Left`, `LeftMinimal`, `LeftFluent`, `Top`, `Bottom`), `IsPaneToggleVisible`, `MenuItems`, `FooterMenuItems`, `ContentOverlay` | Primary navigation shell. Use `Top` (`ScrollableTopCompactNavigationViewItemTemplate`) for horizontal category tabs. |
| `NavigationViewItem` | `Content`, `Icon`, `TargetPageType`, `InfoBadge` | Navigation entry. In `optimizerDuck`, use `controls:FilledNavigationViewItem` so active icons switch to filled glyphs. |
| `BreadcrumbBar` | `Command` | Path breadcrumbs when navigation exceeds two levels. |
| `TabView` | `TabViewItem` | User-opened or closable tab sets; prefer `NavigationView` (`Top`) for fixed category pages. |

### Containers and cards

| Control | Verified properties | Usage recommendation |
| :--- | :--- | :--- |
| `CardControl` | `Header`, `Icon`, `CornerRadius`, `Content` (default) | Standard settings row with a left icon and description, paired with a right input control. Use `Margin="0,0,0,4"` between sibling rows. |
| `CardExpander` | `Header`, `Icon`, `ContentPadding`, `CornerRadius` | Collapsible advanced or unsupported option groups. Keep summary text in `Header` and avoid nesting heavy trees inside. |
| `CardAction` | `Icon`, `IsChevronVisible` | Clickable navigation or action card. Set `IsChevronVisible="False"` with a trailing `Open24` icon for external links. |
| `Card` | `Footer`, `HasFooter` | General card container when a card needs an explicit footer region. |
| `PassiveScrollViewer` and `DynamicScrollViewer` | Standard `ScrollViewer` properties | `PassiveScrollViewer` passes wheel events to parent scroll containers when inactive. Standard `ScrollViewer` in `optimizerDuck` attaches `SmoothScrollBehavior` globally. |

### Inputs and actions

| Control | Verified properties | Usage recommendation |
| :--- | :--- | :--- |
| `Button` | `Appearance` (`Primary`, `Secondary`, `Transparent`, `Danger`, `Success`, `Caution`, `Info`, `Light`, `Dark`), `Icon`, `CornerRadius` | Keep one `Primary` button per focal region. Use `TransparentButtonStyle` for secondary row icon actions. |
| `HyperlinkButton` | `NavigateUri`, `Content` | External documentation or reference links. |
| `DropDownButton` and `SplitButton` | `Flyout`, `IsDropDownOpen` | Secondary action menus without crowding toolbars with extra buttons. |
| `ToggleSwitch` | `IsChecked`, `LabelPosition`, `OnContent`, `OffContent`, `Command` | Immediate binary toggles in settings and optimization rows. |
| `TextBox` | `Icon`, `IconPlacement`, `PlaceholderText`, `ClearButtonEnabled` | Search bars (`SearchBoxStyle`) and text fields. |
| `AutoSuggestBox` | `OriginalItemsSource`, `PlaceholderText` | Search inputs with live suggestion dropdowns. |
| `NumberBox` | `Value`, `Minimum`, `Maximum`, `SmallChange`, `SpinButtonPlacementMode` | Numeric settings such as timeouts and thresholds. |

### Feedback, overlays, and status

| Control | Verified properties | Usage recommendation |
| :--- | :--- | :--- |
| `ContentDialog` and `ContentDialogHost` | `Title`, `PrimaryButtonText`, `SecondaryButtonText`, `CloseButtonText`, `DefaultButton`, `IsFooterVisible`, `DialogWidth`, `DialogMaxWidth`, `DialogMaxHeight` | Async modal dialogs via `IContentDialogService` instead of Win32 `MessageBox`. Set `IsFooterVisible="False"` on progress dialogs. Because `ContentDialog` wraps its body inside `PART_ContentScroll` (`PassiveScrollViewer`), avoid adding an inner `ScrollViewer` unless bounding a dedicated multi-item list. |
| `InfoBar` | `Severity` (`Informational`, `Success`, `Warning`, `Error`), `Title`, `Message`, `IsOpen`, `IsClosable` | Persistent inline warnings or status notices. Limit to one per dialog or page header. |
| `Snackbar` and `SnackbarPresenter` | `Title`, `Appearance`, `Icon`, `Timeout`, `IsCloseButtonEnabled` | Non-blocking feedback toasts dispatched via `ISnackbarService`. |
| `Flyout` | Standard `Flyout` placement and content | Lightweight confirmations or popovers anchored to a control. |
| `Badge` | `Appearance` | Compact status flag (`ControlAppearance`); avoid stacking multiple badges for routine metadata. |
| `ProgressRing` | `IsIndeterminate`, `Progress`, `CoverRingVisibility` | Indeterminate or circular progress indicator. |

### Collections and virtualization

| Control | Verified properties | Usage recommendation |
| :--- | :--- | :--- |
| `VirtualizingItemsControl` | `ItemsSource`, `ItemTemplate`, `VirtualizingPanel.*` | Default list container when rendering more than 20 scrollable items. |
| `VirtualizingWrapPanel` | `ChildSize`, `ItemSize`, `SpacingMode`, `StretchItems`, `Orientation` | Responsive wrapping grids without fixed column calculations. |
| `VirtualizingUniformGrid` | `UniformGrid` properties with virtualization | Equal-height card grids. |

### Icons and media

| Control | Verified properties | Usage recommendation |
| :--- | :--- | :--- |
| `SymbolIcon` | `Symbol` (`SymbolRegular`), `Filled` (`bool`), `FontSize` | Standard Fluent icons (for example `Settings24`, `Delete24`, `ShieldCheckmark24`, `Warning24`, `Info24`, `Options24`, `AppGeneric24`). Verify icon names with `inspect_wpfui.ps1`. |
| `ImageIcon` | `Source` | Raster icons inside `TitleBar` or `CardAction.Icon`. |
| `ui:Image` | `Source`, `CornerRadius`, `InnerCornerRadius`, `Stretch` | App logos requiring rounded clipping. |

## Verified semantic brushes (`{DynamicResource ...}`)

All keys below are verified in `Wpf.Ui.dll` (`Dark.xaml` and `Light.xaml`):

| Role | Key | Dark | Light | Use |
| :--- | :--- | :--- | :--- | :--- |
| Window backdrop | `ApplicationBackgroundBrush` | `#FF202020` | `#FFFAFAFA` | Window and full-page overlay backgrounds. |
| Solid canvas | `SolidBackgroundFillColorBaseBrush` | `#FF202020` | `#FFF3F3F3` | Solid fallback background when Mica is off. |
| Card fill | `CardBackgroundFillColorDefaultBrush` | `#0DFFFFFF` | `#B3FFFFFF` | Primary card, list row, or grouped container fill. |
| Secondary card fill | `CardBackgroundFillColorSecondaryBrush` | `#08FFFFFF` | `#80F6F6F6` | Toolbar containers, status pills, icon tiles, and quiet callout fills. |
| Card border | `CardStrokeColorDefaultBrush` | `#19000000` | `#0F000000` | `1px` structural stroke on cards. |
| Row divider | `DividerStrokeColorDefaultBrush` | `#15FFFFFF` | `#0F000000` | `1px` horizontal or vertical separator inside grouped containers. |
| Control fill | `ControlFillColorDefaultBrush`, `ControlFillColorSecondaryBrush` | `#0FFFFFFF`, `#15FFFFFF` | `#B3FFFFFF`, `#80F9F9F9` | Interactive button and input rest or hover fills. |
| Text primary | `TextFillColorPrimaryBrush` | `#FFFFFFFF` | `#E4000000` | Headings, primary values, and interactive labels. |
| Text secondary | `TextFillColorSecondaryBrush` | `#C5FFFFFF` | `#9E000000` | Descriptions, metadata lines, key labels, and secondary icons. |
| Text tertiary | `TextFillColorTertiaryBrush` | `#87FFFFFF` | `#72000000` | Low-priority technical paths and full package names. |
| Text disabled | `TextFillColorDisabledBrush` | `#5DFFFFFF` | `#5C000000` | Disabled controls only; avoid on readable metadata. |
| Text inverse | `TextFillColorInverseBrush` | `#E4000000` | `#FFFFFFFF` | Foreground inside solid semantic badges. |
| Success | `SystemFillColorSuccessBrush`, `SystemFillColorSuccessBackgroundBrush` | `#FF6CCB5F`, `#FF393D1B` | `#FF0F7B0F`, `#FFDFF6DD` | Safe risk, applied states, and completion indicators. |
| Caution | `SystemFillColorCautionBrush`, `SystemFillColorCautionBackgroundBrush` | `#FFFCE100`, `#FF433519` | `#FF9D5D00`, `#FFFFF4CE` | Moderate risk, external drift, and caution notices. |
| Critical | `SystemFillColorCriticalBrush`, `SystemFillColorCriticalBackgroundBrush` | `#FFFF99A4`, `#FF442726` | `#FFC42B1C`, `#FFFDE7E9` | High-risk actions, failure banners, and close warnings. |
| Neutral | `SystemFillColorNeutralBrush`, `SystemFillColorNeutralBackgroundBrush` | `#8BFFFFFF`, `#08FFFFFF` | `#72000000`, `#06000000` | Neutral status indicators. |

## Fluent 2 motion and smoothness rules

- **Timings.** Use `0:0:0.167` (167ms) for hover opacity, chevron rotation, and subtle reveal animations. Use `0:0:0.20` to `0:0:0.25` (200ms to 250ms) for active indicator transitions.
- **Easing.** Pair entrance and activation animations with `CircleEase` or `CubicEase` (`EasingMode="EaseOut"`).
- **GPU-cheap properties.** Animate `Opacity` and `RenderTransform` (`TranslateTransform`, `RotateTransform`, `ScaleTransform`). Never animate `Width`, `Height`, or `Margin` on large visual trees, and never place `DropShadowEffect` inside `ItemsControl` row templates.
