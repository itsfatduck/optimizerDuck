---
name: fluent-wpfui-design
description: >-
  Guides designing, building, reviewing, and refactoring Windows 11 Fluent 2 UI
  in WPF and WPF-UI 4.3.0 for optimizerDuck. Use when creating or improving XAML
  pages, ContentDialogs, custom controls, cards, spacing, typography, Dark/Light
  theming, or animations, and when eliminating AI-slop UI clutter.
---

# Fluent 2 and WPF-UI 4.3 design system for optimizerDuck

Design native Windows 11 power-user interfaces using one coherent system: aligned layout rails, `90–95%` neutral surfaces, disciplined control anatomy, plain copy, and verified WPF-UI 4.3.0 APIs. Audit every view against the targets and Pre-Ship Design Gate below instead of copying legacy XAML patterns uncritically.

## Hybrid design targets

| Dimension | Target | Avoid |
| :--- | :--- | :--- |
| Layout & Alignment | One `PageMargin` left rail, consistent column splits (`120,*` or `*,Auto`), equal-height rows, and `<= 1` `Primary` button per focal region. | Symmetrical 3-column icon-card grids, half-empty trailing rows, and repeated primary actions in one viewport. |
| Spacing | Fixed ladder only: `4` (tight rows/inline), `8` (`ControlGap`/`RowGap`), `12` (toolbar/rail), `16–20` (padding/sections), `24` (`SectionMargin`). | Ad-hoc gaps (`5`, `7`, `10`, `14`, `18`), web-hero voids of `24–32px`, and cramped `0–2px` edges. |
| Color & Surface | `90–95%` neutral 3-step ladder (`ApplicationBackgroundBrush` -> `CardBackgroundFillColorDefaultBrush` -> `CardBackgroundFillColorSecondaryBrush`), `< 5%` accent. Brand icons stay full-color; `SymbolIcon` glyphs stay monochrome. | Hardcoded `#FFD114`/`#FFFFFF`/`#000000`, purple/cyan web palettes, dark-on-dark layering, and mixed recolored icon sets. |
| Cards | Moderate padding (`16,12` list rows, `16,14` cards) and `DividerStrokeColorDefaultBrush` grouping before adding borders. | `20,16` padding on one-line rows, box-in-box nesting, and resting `DropShadowEffect` on bordered cards. |
| Typography | `FontTypography` values `Title` (`28`), `Subtitle` (`20`), `BodyStrong` (`14` SemiBold), `Body` (`14`), `Caption` (`12`). | Nonexistent `BodyLarge` values and lowering `Opacity` below `1.0` on `TextFillColorSecondaryBrush`. |
| Density | Aligned key-value columns and ` · `-joined `Caption` metadata lines. | Wrapping counts, dates, builds, or cache sizes in rounded pills. |
| Copy & Access | Concrete noun headings, verb+object buttons, sentence case, visible field labels, and `ToolTip` + `AutomationProperties.Name` on every icon button. | `"OK"`/`"More"` buttons, ALL CAPS labels, raw `CN=`/`HKLM\` tokens, and positive `TabIndex` overrides. |
| Motion | `90–120ms` press/close, `150–167ms` hover/chevron, `200–250ms` `CircleEase`/`CubicEase` on `Opacity` and `RenderTransform` only. | Animating `Width`/`Height`/`Margin`, card tilt/bounce, scroll-reveals, and shadows inside virtualized lists. |

## Elevation, color, and geometry

- **Spacing and dividers first.** Group items with whitespace, two-column aligned grids, and `1px` `DividerStrokeColorDefaultBrush` lines before adding bordered containers.
- **Concentric corner radii.** Use `CornerRadiusMedium` (`8`) for outer cards, `CornerRadiusSmall` (`4`) for inner pills/buttons/toolbars, and radius `16` with `8–10px` padding for hero icon tiles.
- **Restrained accent use.** Reserve `optimizerDuck`'s yellow accent (`AccentFillColorDefaultBrush`, `AccentTextFillColorPrimaryBrush`, `AccentYellowBrush`) for the single primary action per region, active nav indicators, active toggles, hyperlinks, and one focal hero icon.

## Anti-AI-slop budgets

1. **At most one card layer.** A `ContentDialog` sits at depth `0`. Place at most one grouped card container with `1px` dividers inside it, or zero cards for key-value property views. Never nest a Level 1 bordered card inside another card.
2. **At most two pills per row or card.** Use `SubtlePillStyle` and badges only for risk and live status (`RiskBadge`, `StateBadge`, `TaskStateBadge`). Put counts, timestamps, versions, and sizes in ` · `-joined `Caption` text.
3. **No ghost cards, accent inflation, or web effects.** Never combine `1px` `CardStrokeColorDefaultBrush` with `DropShadowEffect`, purple/navy gradients, decorative left stripes, repeated primary actions in one viewport, or `3+` mixed button styles in one toolbar.
4. **No decorative icons.** Omit icons from routine metadata strings and non-status pills; omit repeated generic left icons in dense lists when rows lack distinct entity icons.
5. **Contrast, humanized strings, and bounded widths.** Never reduce `Opacity` below `1.0` on `TextFillColorSecondaryBrush`. Strip raw `CN=`/`Neutral` tokens, set `TextTrimming="CharacterEllipsis"` + `ToolTip` on paths, and bound dialogs (`440–520` standard; `640–760` multi-section).

## Control and layout decision matrix

Read full XAML blueprints in [layout-and-composition.md](./references/layout-and-composition.md) and Before/After examples in [anti-slop-and-patterns.md](./references/anti-slop-and-patterns.md).

| UI Need | Control & Style | Anatomy & Setup | Avoid |
| :--- | :--- | :--- | :--- |
| Page Header | `PageHeaderStyle`, `PageTitleStyle`, `PageDescriptionStyle` | Optional single `ui:InfoBar` + `Grid ColumnDefinitions="*,Auto"` with left title stack and max 2 right buttons (`Secondary` + `Primary`). | `3+` header buttons or multiple `Primary` buttons. |
| Filter / Search Toolbar | `ToolbarSurfaceStyle`, `SearchBoxStyle`, `ComboBox` | Single `Border` with `WrapPanel` (`ControlGap` = `0,0,8,0`); keeps 1 row at `>= 1024px`, wraps cleanly at `900px`. | Nesting toolbars inside extra cards or mixing `3+` button styles. |
| Binary / Single Setting | `ui:CardControl`, `ui:ToggleSwitch`, `ComboBox`, `ui:NumberBox` | `Margin="0,0,0,4"`, `24px` monochrome `SymbolIcon`, flat `SettingsRowHeaderStyle` (`BodyStrong` + `Caption`), input on right. | `20,16` row padding or bordered boxes inside `Header`. |
| Advanced Setting Group | `ui:CardExpander` | Summary in `Header`, `Margin="0,0,0,4"`, flat interior rows separated by `1px` `DividerStrokeColorDefaultBrush`. | Deeply nested trees or cards inside expander content. |
| Navigation / External Link | `ui:CardAction` | `Padding="16,14"`, `VerticalAlignment="Stretch"`, `Cursor="Hand"`; set `IsChevronVisible="False"` + `Open24` for URLs. | Putting unequal telemetry inside identical `3x1` card grids. |
| Actionable List (`> 20` items) | `ui:VirtualizingItemsControl` + `VirtualizingStackPanel` (`Recycling`, `Pixel`), `ListRowStyle` | 3-zone `Grid`: optional distinct app icon (`32–40px`) \| `BodyStrong` title + `<= 2` pills + ` · ` `Caption` \| `32x32` `TransparentButtonStyle` actions (`4px` gap) + `8px` + primary action. | Non-virtualized `ItemsControl`, `DropShadowEffect`, or pill soup. |
| Key-Value Specs | `Grid ColumnDefinitions="120,*"` | Aligned label/value pairs with `1px` `DividerStrokeColorDefaultBrush` rows (`6–8px` spacing); `0` outer cards in dialogs. | Wrapping specs in rounded chips or `UniformGrid` tiles. |
| Modal `ContentDialog` | `IContentDialogService`, `DialogRootStyle`, `DialogIconStyle` | One focal pattern (`IsFooterVisible="False"` for progress; critical icon override for destructive delete); bounded width. | Win32 `MessageBox` or inner full-body `ScrollViewer` (`PART_ContentScroll` scrolls). |
| Feedback / Empty / Loading | `ui:InfoBar`, `ISnackbarService`, `EmptyStateView`, `LoadingStateOverlay` | Max 1 inline `InfoBar`; bind `EmptyStateView` via `ZeroToVisibilityConverter`; `LoadingStateOverlay` spans root `Grid` (`Panel.ZIndex="1000"`). | Stacking banners or leaving stale spinners on idle views. |

### WinUI 3 to WPF-UI 4.3.0 corrections

- `StackPanel` has no `Spacing` property and WPF has no `{x:Bind}`. Use `Margin` / `Grid` gaps and `{Binding}`.
- Never write `{ui:ThemeResource ...}` for brushes; always use `{DynamicResource ...}` for theme colors/brushes and `{StaticResource ...}` only for styles, thicknesses, corner radii, and converters.
- `SystemFillColorAttentionBrush` does not exist in `Dark.xaml` or `Light.xaml`. Use `AccentTextFillColorPrimaryBrush` or `AccentFillColorDefaultBrush`.
- Read verified control tables and brush hex values in [wpfui-4.3-api-guide.md](./references/wpfui-4.3-api-guide.md).

## Pre-ship design gate

1. **Structure & Control Fit.** Pick the row pattern from the decision matrix; verify alignment to the `PageMargin` left rail, card depth `<= 1`, pill count `<= 2`, and `<= 1` `Primary` button per region.
2. **Color, Surface & Contrast.** Verify `90–95%` neutral 3-step luminance ladder, zero hardcoded `#FFD114` or web colors, `Opacity="1"` on `TextFillColorSecondaryBrush`, and `>= 4.5:1` contrast in both Dark and Light themes.
3. **Copy, A11y & Local API Check.** Verify concrete noun headings, verb+object `{ext:Loc Key}` copy, `ToolTip` + `AutomationProperties.Name` on every icon-only button, RTL `FlowDirection` safety, and verified WPF-UI symbols/brushes via:
   ```powershell
   .\.agents\skills\fluent-wpfui-design\scripts\inspect_wpfui.ps1 -Symbol "^App" -Control "^Card" -Brush "Divider|Card"
   ```
   Follow repo contracts in [optimizerduck-ui-conventions.md](./references/optimizerduck-ui-conventions.md) (`Freeze()` C# brushes; reuse `Converters.xaml` and `UI/Controls/`).
4. **Build & Responsive Verification.** Build `optimizerDuck.slnx` in Release with zero warnings (`dotnet build optimizerDuck.slnx --configuration Release --no-restore`), check Dark/Light contrast in an STA helper without calling `new Application()`, and verify clean wrapping at `900px` and `1350px` widths.

## References and tools

- [Layout, color, and control composition blueprint](./references/layout-and-composition.md)
- [WPF-UI 4.3.0 API guide and verified brushes](./references/wpfui-4.3-api-guide.md)
- [Anti-AI-slop rules and Before/After patterns](./references/anti-slop-and-patterns.md)
- [optimizerDuck UI conventions and contracts](./references/optimizerduck-ui-conventions.md)
- [WPF-UI assembly inspector script](./scripts/inspect_wpfui.ps1)
