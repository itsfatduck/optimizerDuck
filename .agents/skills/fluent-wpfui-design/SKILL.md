---
name: fluent-wpfui-design
description: >-
  Guides designing, building, reviewing, and refactoring Windows 11 Fluent 2 UI
  in WPF and WPF-UI 4.3.0 for optimizerDuck. Use when creating or improving XAML
  pages, ContentDialogs, custom controls, cards, spacing, typography, Dark/Light
  theming, or animations, and when eliminating AI-slop UI clutter.
---

# Fluent 2 and WPF-UI 4.3 design system for optimizerDuck

Design native Windows 11 interfaces for power users with an open Windows 11 Settings structure and compact spacing. Audit every new or existing view against the budgets below instead of copying existing XAML patterns uncritically.

## Hybrid design targets

| Dimension | Target | Avoid |
| :--- | :--- | :--- |
| Layout | Clear focal hierarchy with Mica navigation and aligned rows or grids. | Symmetrical 3-column icon-card grids and ungrouped text walls. |
| Spacing | Inline gaps `4px` to `6px`, sibling controls or rows `4px` to `8px`, sections `16px` to `20px`. | Web-hero voids of `24px` to `32px` and `0px` to `2px` cramped edges. |
| Cards | Moderate padding (`16,12` for list rows, `16,14` for cards). Group with dividers before adding borders. | `20,16` padding on one-line rows and boxes nested inside boxes. |
| Typography | `FontTypography` values `Title` (28), `Subtitle` (20), `BodyStrong` (14 SemiBold), `Body` (14), `Caption` (12). | Nonexistent `BodyLarge` values and low-contrast gray text everywhere. |
| Density | Aligned key-value columns and ` · `-joined metadata lines. | Wrapping counts, dates, builds, or cache sizes in rounded pills. |
| Motion | `167ms` hover and chevron transitions, `250ms` `CircleEase` indicators on `Opacity` and `RenderTransform`. | Animating `Width` or `Height` of large trees and placing `DropShadowEffect` in virtualized lists. |

### Elevation and corner geometry

- **Spacing and dividers first.** Group related items with whitespace, aligned two-column grids, and `1px` `DividerStrokeColorDefaultBrush` lines before adding bordered containers.
- **Concentric corner radii.** Use `CornerRadiusMedium` (`8`) for outer cards, `CornerRadiusSmall` (`4`) for inner buttons and pills, and radius `16` with `8px` to `10px` padding for hero icon tiles.
- **Restrained accent use.** Use `optimizerDuck`'s yellow or honey accent only for primary actions, active navigation indicators, active toggles, hyperlinks, and focal hero icons.

## Anti-AI-slop budgets

Check these five rules before writing XAML:

1. **At most one card layer.** A `ContentDialog` sits at depth `0`. Place at most one grouped card container with `DividerStrokeColorDefaultBrush` lines inside it, or use zero cards for key-value property views. Never nest bordered cards inside another card.
2. **At most two pills per row or card.** Use `SubtlePillStyle` and badges only for risk and live status (`RiskBadge`, `StateBadge`, `TaskStateBadge`). Place counts, timestamps, step counts, publisher names, versions, and build numbers in `Caption` text separated by ` · ` or aligned columns.
3. **No ghost cards or web effects.** Never combine a `1px` card border with a `DropShadowEffect` on resting cards. Never use purple-to-blue gradients, `#0F172A` dark backgrounds, decorative frosted-glass blur, or decorative colored left stripes.
4. **No decorative icons.** Place icons on navigation items, `CardControl` or `CardAction` anchors, primary action buttons, and status or warning messages. Omit icons from routine metadata strings and non-status pills.
5. **Humanized strings and bounded widths.** Never display raw X.509 `CN=` strings or internal packaging tokens such as `Neutral`. Set `TextTrimming="CharacterEllipsis"` and `ToolTip` on paths and full package names, and bound dialog widths (`MinWidth="440" MaxWidth="520"` for standard dialogs, `640` to `760` for multi-section detail dialogs).

Review generic Before and After XAML examples in [anti-slop-and-patterns.md](./references/anti-slop-and-patterns.md).

## Layout and control selection

1. **Settings, toggle, numeric, or dropdown row.** Use `ui:CardControl` with `Margin="0,0,0,4"`, a left `Icon` and `Header` stack, and the input control on the right. Place secondary or unsupported option groups inside `ui:CardExpander`.
2. **Whole-card navigation or external link.** Use `ui:CardAction`. Set `IsChevronVisible="False"` with a trailing `Open24` icon for external links.
3. **Scrollable list over 20 items.** Use `VirtualizingItemsControl` or `ItemsControl` with `VirtualizingStackPanel` (`VirtualizationMode="Recycling"`, `ScrollUnit="Pixel"`, `CanContentScroll="True"`) and `16,12` row padding.
4. **Structured properties view.** Use a `Grid` with `ColumnDefinitions="120,*"` and `1px` `DividerStrokeColorDefaultBrush` rectangles between rows (`6px` to `8px` row spacing).
5. **Modal `ContentDialog`.** Show dialogs through `IContentDialogService`. Pick one focal pattern, either a centered hero icon with progress bar (`IsFooterVisible="False"`), key-value details, or a single-container option picker.

### WinUI 3 to WPF-UI 4.3.0 corrections

- `StackPanel` has no `Spacing` property and WPF has no `{x:Bind}` markup extension. Use `Margin` or `Grid` gaps and `{Binding}`.
- Never write `{ui:ThemeResource CardBackgroundFillColorDefaultBrush}`. `Wpf.Ui.Markup.ThemeResource` only defines three elevation border keys, so always use `{DynamicResource ...}` for theme brushes and never `{StaticResource ...}`.
- `SystemFillColorAttentionBrush` does not exist in `Dark.xaml` or `Light.xaml`. Use `AccentTextFillColorPrimaryBrush` or `AccentFillColorDefaultBrush`.
- Read verified control tables and brush hex values in [wpfui-4.3-api-guide.md](./references/wpfui-4.3-api-guide.md).

## Workflow and verification

1. **Plan and apply budgets.** Select the layout pattern above and verify card depth is at most `1` and pill count is at most `2`.
2. **Verify every API locally.** Check [wpfui-4.3-api-guide.md](./references/wpfui-4.3-api-guide.md) or run the inspector script before using any `SymbolRegular`, brush key, or control property:
   ```powershell
   .\.agents\skills\fluent-wpfui-design\scripts\inspect_wpfui.ps1 -Symbol "^App" -Control "^Card" -Brush "Divider|Card"
   ```
3. **Follow `optimizerDuck` contracts.** Read [optimizerduck-ui-conventions.md](./references/optimizerduck-ui-conventions.md). Reuse `FluentDesign.xaml` tokens, `Converters.xaml`, and `UI/Controls/` components. Use `{ext:Loc Key}` or `Loc.Instance["Key"]` for every UI string, preserve `FlowDirection` RTL compatibility, and call `Freeze()` on C#-created brushes.
4. **Verify build, contrast, and layout.** Build in Release with zero warnings (`dotnet build optimizerDuck.slnx --configuration Release --no-restore`). Check Dark and Light contrast (`>= 4.5:1` for normal text) in an STA helper without calling `new Application()`. Check layout wrapping at `900px` and `1350px` widths and audit against the five budgets above.

## References and tools

- [WPF-UI 4.3.0 API guide and verified brushes](./references/wpfui-4.3-api-guide.md)
- [Anti-AI-slop rules and Before/After patterns](./references/anti-slop-and-patterns.md)
- [optimizerDuck UI conventions and contracts](./references/optimizerduck-ui-conventions.md)
- [WPF-UI assembly inspector script](./scripts/inspect_wpfui.ps1)
