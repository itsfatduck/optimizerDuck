# Layout, Color, and Control Composition Blueprint

Architectural rules adapted from Taste Skill principles to native Windows 11 Fluent 2 and WPF-UI 4.3.0 in `optimizerDuck`. Treat every view as one cohesive system: consistent spacing rails, disciplined surface hierarchy, intentional control selection, plain copy, and quiet motion.

## 1. Single-System Layout and Alignment Discipline

### Fixed spacing scale

Use only `FluentDesign.xaml` tokens and this fixed ladder. Never invent ad-hoc margins (`5`, `7`, `10`, `14`, `18`).

| Step | Token / Value | Where it applies |
| :--- | :--- | :--- |
| `4px` | `0,0,0,4` / `0,0,4,0` | Inline icon-to-text gaps, sibling `ui:CardControl` rows, adjacent `32x32` icon actions. |
| `8px` | `ControlGap` (`0,0,8,0`), `RowGap` (`0,0,0,8`) | Toolbar controls, action cluster before primary row button, standard `ListRowStyle` or `CardSurfaceStyle` vertical gap. |
| `12px` | `SectionTopMargin` (`0,12,0,0`) | Toolbar-to-list margin, icon-to-center column gap in list rows, header action cluster margin. |
| `16px–20px` | `CardPadding` (`16,14`), `ListRowPadding` (`16,12`) | Card and list row padding, section gaps inside compact settings pages. |
| `24px` | `SectionMargin` (`0,0,0,24`) | Bottom margin on `PageHeaderStyle` separating page header from body content. |
| `42,32,42,0` | `PageMargin` | Root `PageRootStyle` padding establishing the page's left and right alignment edges. |

### Two-line vertical alignment axis

- **Shared left edge.** Page title (`PageTitleStyle`), section headers (`SectionHeaderStyle`), toolbars (`ToolbarSurfaceStyle`), and row titles must start on the same vertical axis (`PageMargin` left edge plus any consistent `16px` card padding).
- **Consistent column splits.** Key-value property grids use one label column width per view (`ColumnDefinitions="120,*"` or `"140,*"`). Actionable rows use `ColumnDefinitions="*,Auto"` (or `"Auto,*,Auto"` when rows carry distinct app icons) so right-side controls align into one clean vertical rail.
- **Left-aligned copy.** Keep page titles, section headers, descriptions, and list copy left-aligned. Reserve horizontal centering strictly for `EmptyStateView` and single-focus progress `ContentDialog` bodies.

### Equal row heights and balanced grids

- Sibling cards inside a `UniformGrid` or multi-column `Grid` must use `VerticalAlignment="Stretch"`, identical padding (`CardPadding` `16,14`), and matched copy budgets (`1` line `BodyStrong` title + max `2` lines `Caption`).
- Never leave half-empty trailing rows on wide screens or force asymmetric system telemetry and action links into identical `3x1` icon-card grids. Match layout geometry to content (`Grid` key-value rows for specs, `CardAction` for launchers, `VirtualizingItemsControl` rows for lists).

### One focal hierarchy per region

- At most **one** `Appearance="Primary"` filled accent button per focal region (page header, dialog footer, or empty state).
- Keep header action bars to at most `2` buttons (`Appearance="Secondary"` + `Appearance="Primary"`).
- Never repeat the same primary action twice inside the same visible viewport.

## 2. Neutral Color Budget and Surface Ladder

### 90–95% neutral color rule

- Keep `90–95%` of every screen neutral (`ApplicationBackgroundBrush` / Mica canvas + neutral card fills).
- Reserve `< 5%` for the theme-aware yellow accent (`AccentFillColorDefaultBrush`, `AccentTextFillColorPrimaryBrush`, `AccentYellowBrush`).
- Use semantic brushes (`SystemFillColorSuccessBrush`, `SystemFillColorCautionBrush`, `SystemFillColorCriticalBrush` and their `*BackgroundBrush` pairs) strictly for explicit risk badges, live status indicators, warnings, and destructive confirmations.

### Three-step luminance separation

Never stack near-identical fills (`dark-on-dark` or `white-on-white`), and never nest a Level 1 bordered card inside another Level 1 bordered card.

| Level | Role | Brushes & CornerRadius |
| :--- | :--- | :--- |
| **Level 0 — Canvas** | Window backdrop & page root (`PageRootStyle`) | Mica / `ApplicationBackgroundBrush` (`#FF202020` Dark / `#FFFAFAFA` Light) |
| **Level 1 — Container** | Primary cards, list rows, grouped settings (`CardSurfaceStyle`, `ListRowStyle`, `ui:CardControl`) | `CardBackgroundFillColorDefaultBrush` + `1px` `CardStrokeColorDefaultBrush`, `CornerRadiusMedium` (`8`) |
| **Level 2 — Quiet inset** | Filter toolbars, status pills, icon tiles, interactive inputs (`ToolbarSurfaceStyle`, `SubtlePillStyle`, `RoundIconSurfaceStyle`) | `CardBackgroundFillColorSecondaryBrush` or `ControlFillColorDefaultBrush`, `CornerRadiusSmall` (`4`, concentric inside `8`) |

### Accent allowlist vs. banlist

| Allowed accent targets | Banned accent targets |
| :--- | :--- |
| Single `Primary` button per focal region (`AccentButtonBackground` / `AccentButtonForeground`) | Counts, build numbers, timestamps, or category tags |
| Active navigation bar indicator (`FilledNavigationViewItem`) | Decorative vertical left stripes on cards or callouts |
| Checked `ui:ToggleSwitch` and active focus states | Highlight bars behind heading words |
| `HyperlinkButton` (`AccentTextFillColorPrimaryBrush`) | Hardcoded `#FFD114`, `#000000`, `#FFFFFF`, or purple/violet gradients |
| Single focal hero `DialogIconStyle` (`AccentYellowBrush`) | Routine metadata pills or multiple competing `Primary` buttons |

### Luminance hierarchy over opacity hacks

- Build reading hierarchy strictly with typography and semantic foreground brushes: `BodyStrong` / `Body` (`TextFillColorPrimaryBrush`) -> `Caption` (`TextFillColorSecondaryBrush`) -> low-priority full paths or identifiers (`TextFillColorTertiaryBrush`).
- **Never** lower `Opacity` below `1.0` on `TextFillColorSecondaryBrush` (`#9E000000` in Light theme); doing so drops normal text below the `4.5:1` contrast requirement.

### Authentic brand icons vs. monochrome UI glyphs

- **Third-party & app marks (`ImageIcon`, `ui:Image`).** Keep recognizable product/app logos (`DiscordLogo`, `GitHub`, packaged app icons) in their authentic colors. Place them inside `RoundIconSurfaceStyle` or a neutral `CardBackgroundFillColorSecondaryBrush` tile when Light/Dark edge contrast needs separation.
- **Interface glyphs (`ui:SymbolIcon`).** Keep standard Fluent UI glyphs monochrome (`TextFillColorPrimaryBrush` or `TextFillColorSecondaryBrush`), switching to a semantic brush only on explicit status indicators, risk icons, or critical/warning alerts. Never mix colorized custom look-alikes with monochrome `SymbolIcon` glyphs in the same action bar.

## 3. Control Anatomy and Setup Blueprints

Choose controls by data shape and interaction cost, then follow the exact internal anatomy below.

### Page Shell (`Grid RowDefinitions="Auto,Auto,*"`)

```xml
<Page Style="{StaticResource PageRootStyle}">
    <Grid RowDefinitions="Auto,Auto,*">
        <controls:LoadingStateOverlay
            Grid.RowSpan="3"
            Panel.ZIndex="1000"
            DimBackground="True"
            IsLoading="{Binding ViewModel.IsLoading}"
            Title="{ext:Loc Common.Loading}" />

        <!-- Row 0: Page Header (max 1 InfoBar + Title/Action row) -->
        <StackPanel Grid.Row="0" Style="{StaticResource PageHeaderStyle}">
            <ui:InfoBar
                Margin="0,0,0,12"
                IsClosable="False"
                IsOpen="{Binding ViewModel.HasNotice}"
                Message="{ext:Loc Page.Notice.Message}"
                Severity="Warning" />
            <Grid ColumnDefinitions="*,Auto">
                <StackPanel Grid.Column="0" VerticalAlignment="Center">
                    <ui:TextBlock Style="{StaticResource PageTitleStyle}" Text="{ext:Loc Page.Header.Title}" />
                    <ui:TextBlock Style="{StaticResource PageDescriptionStyle}" Text="{ext:Loc Page.Header.Description}" />
                </StackPanel>
                <StackPanel Grid.Column="1" Margin="12,0,0,0" VerticalAlignment="Center" Orientation="Horizontal">
                    <ui:Button
                        Margin="0,0,8,0"
                        Appearance="Secondary"
                        Command="{Binding ViewModel.SecondaryCommand}"
                        Content="{ext:Loc Page.Action.Secondary}"
                        Cursor="Hand"
                        Icon="{ui:SymbolIcon Options24}" />
                    <ui:Button
                        Appearance="Primary"
                        Command="{Binding ViewModel.PrimaryCommand}"
                        Content="{ext:Loc Page.Action.Primary}"
                        Cursor="Hand"
                        Foreground="{DynamicResource AccentButtonForeground}"
                        Icon="{ui:SymbolIcon ArrowClockwise24}" />
                </StackPanel>
            </Grid>
        </StackPanel>

        <!-- Row 1: Single Filter/Search Toolbar -->
        <Border Grid.Row="1" Style="{StaticResource ToolbarSurfaceStyle}">
            <WrapPanel VerticalAlignment="Center" Orientation="Horizontal">
                <ui:TextBox
                    Icon="{ui:SymbolIcon Search24}"
                    PlaceholderText="{ext:Loc Common.Search.Placeholder}"
                    Style="{StaticResource SearchBoxStyle}"
                    Text="{Binding ViewModel.SearchText, UpdateSourceTrigger=PropertyChanged}" />
                <ComboBox SelectedIndex="{Binding ViewModel.SelectedFilterIndex}" ToolTip="{ext:Loc Common.Filter}" />
                <ComboBox SelectedIndex="{Binding ViewModel.SelectedSortIndex}" ToolTip="{ext:Loc Common.SortBy}" />
            </WrapPanel>
        </Border>

        <!-- Row 2: Content or EmptyStateView -->
        <controls:EmptyStateView
            Grid.Row="2"
            Description="{ext:Loc Common.Search.NoResults}"
            Symbol="SearchInfo24"
            Visibility="{Binding ViewModel.Items.Count, Converter={StaticResource ZeroToVisibilityConverter}}" />
    </Grid>
</Page>
```

### Settings and Option Groups (`ui:CardControl` + `ui:CardExpander`)

- Use `ui:CardControl` with `Margin="0,0,0,4"` and a `24px` monochrome `ui:SymbolIcon`.
- Inside `CardControl.Header`, place a flat `StackPanel` (`SettingsRowHeaderStyle`) with `BodyStrong` title and at most one `Caption` description in `TextFillColorSecondaryBrush` (never nest an inner `Border`).
- Place the single right-aligned control (`ui:ToggleSwitch`, `ComboBox`, `ui:NumberBox`, or `ui:Button`) as `CardControl`'s direct content.
- Group secondary, conditional, or advanced toggles inside `ui:CardExpander` (`Margin="0,0,0,4"`, summary text in `Header`, flat interior rows separated by `1px` `DividerStrokeColorDefaultBrush` lines rather than inner cards).

### Action Launchers (`ui:CardAction`)

- Use `ui:CardAction` (`Padding="16,14"`, `VerticalAlignment="Stretch"`, `Cursor="Hand"`) for navigation tiles and external links.
- For external URLs, set `IsChevronVisible="False"` and pair with a trailing `Open24` glyph so users recognize outbound navigation immediately.

### Dense Scannable List Rows (`ListRowStyle` + `VirtualizingStackPanel`)

For lists exceeding `20` items, wrap `ItemsControl` or `ui:VirtualizingItemsControl` around a `VirtualizingStackPanel` (`VirtualizationMode="Recycling"`, `ScrollUnit="Pixel"`, `ScrollViewer.CanContentScroll="True"`) and enforce this 3-zone horizontal row structure:

1. **Optional left anchor (`Auto`, `Margin="0,0,12,0"`).** Show a `32–40px` icon (`ui:Image` or `ImageIcon`) **only** when each row represents a distinct app or entity. Omit the left icon column when every row would repeat the same generic icon.
2. **Center info stack (`*`, `VerticalAlignment="Center"`).**
   - Line 1: `BodyStrong` title (`TextTrimming="CharacterEllipsis"`) + at most `2` inline status pills (`RiskBadge`, `StateBadge`, `TaskStateBadge`).
   - Line 2: Single `Caption` metadata line (`Margin="0,3,0,0"`, `Foreground="{DynamicResource TextFillColorSecondaryBrush}"`, `TextTrimming="CharacterEllipsis"`) joining summary fields with ` · `. Put full paths or raw identifiers in `ToolTip`.
3. **Right action rail (`Auto`, `Margin="12,0,0,0"`, `VerticalAlignment="Center"`).** Secondary `32x32` icon-only `TransparentButtonStyle` buttons (`Margin="0,0,4,0"`, `Padding="0"`, `ToolTip`, `AutomationProperties.Name`) -> `8px` gap -> `1` primary row action (`ui:ToggleSwitch` or `Appearance="Secondary"` `ui:Button`).

### Structured Key-Value Properties (`Grid ColumnDefinitions="120,*"`)

- Show `3` to `8` aligned fields in a single two-column `Grid` separated by `1px` `DividerStrokeColorDefaultBrush` rectangles with `6px` to `8px` vertical spacing.
- Inside a `ContentDialog`, use **zero** outer card boxes around the key-value grid; on a page section, use at most **one** `CardSurfaceStyle` container.

### Modal Dialogs (`ContentDialog` via `IContentDialogService`)

- Always use `IContentDialogService`; never call Win32 `MessageBox`.
- Bound width cleanly (`MinWidth="440" MaxWidth="520"` for standard confirmations/options; `640` to `760` for multi-section detail dialogs).
- Keep one focal pattern per dialog:
  - Progress dialog: centered `DialogIconStyle` + title + `ProgressBar` (`IsFooterVisible="False"`).
  - Destructive confirmation: `DialogIconStyle` with `Foreground="{DynamicResource SystemFillColorCriticalBrush}"`, clear consequence summary, and verb+object primary button (`Remove app`, `Delete task`).
  - Option picker: single grouped `Border` (`CardBackgroundFillColorDefaultBrush`, `CornerRadiusMedium`) with `1px` inset `DividerStrokeColorDefaultBrush` lines — never wrap `ContentDialog` content in an extra `ScrollViewer` because `PART_ContentScroll` already handles scrolling.

## 4. Copy, Keyboard Accessibility, and Quiet Motion

### Plain, scannable copy

- **Concrete noun headings.** Name the actual object (`Startup apps`, `Disk cleanup`, `System tweaks`); avoid slogans or filler descriptions that repeat the title.
- **Verb + object buttons.** Use `1` to `4` words naming the exact outcome (`Apply tweak`, `Reset to default`, `Delete selected`, `Open folder`). Never use vague labels (`OK`, `Submit`, `Process`, `More`, `Click here`).
- **Sentence case & bounded lines.** Use sentence case across headings, labels, pills, and buttons (never `ALL CAPS`). Keep explanatory prose lines concise (`~60–70` characters max via dialog/column bounds) and humanize all system strings (no `CN=`, `Neutral`, `HKLM\`, `=0`, `=1`).

### Keyboard navigation and hit targets

- **Named icon-only controls.** Every `32x32` `TransparentButtonStyle` icon button **must** define both `ToolTip="{ext:Loc ...}"` and `AutomationProperties.Name="{ext:Loc ...}"`, with at least `4px` to `8px` clearance between adjacent click targets.
- **Natural Tab order.** Follow visual reading order in XAML. Never assign positive `TabIndex` values (`TabIndex="1"`, `TabIndex="2"`).
- **Visible labels & inline feedback.** Pair every input (`ComboBox`, `TextBox`, `NumberBox`) with a visible label (`CardControl.Header` or `TextBlock` above/beside); never use `PlaceholderText` as the sole label. Display validation or error states inline via `InfoBar` or text adjacent to the control.

### Quiet Fluent motion

- **Timings & curves.** `90ms–120ms` for button press and panel close; `150ms–167ms` (`0:0:0.167`) for hover opacity and chevron rotation; `200ms–250ms` (`CircleEase` or `CubicEase`, `EasingMode="EaseOut"`) for navigation indicators and subtle transitions.
- **GPU-cheap properties only.** Animate `Opacity` and `RenderTransform` (`TranslateTransform`, `ScaleTransform`, `RotateTransform`). Never animate `Width`, `Height`, `Margin`, or `Padding` on visual trees.
- **Zero visual noise.** No resting card `DropShadowEffect`, no card tilt/bounce/overshoot curves, no scroll-triggered fade-ins, and no idle spinning/pulsing indicators when no task is running.
