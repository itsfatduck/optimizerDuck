# Translate the design into this WPF app

Paths below start at the repository root. Use the versions in the checkout. Run the repository's structural exploration workflow for call chains. Inspect XAML separately because styles, generated code and templates can hide consumers.

## Find the owner

1. Find the actual page, template and dialog host under `optimizerDuck/UI`. Read the command and its can-execute conditions in the corresponding view model. Check for shared and recycled instances.
2. Follow the merge order in `optimizerDuck/App.xaml`. Read `optimizerDuck/UI/Styles/FluentDesign.xaml`, the page resources and any relevant override. Follow `BasedOn`, implicit type keys, resource lookup and local values. A style for `ScrollViewer` will not automatically apply to a derived viewer.
3. Check the pin and the template in `upstream/wpfui/src/Wpf.Ui/Controls`. Verify the dependency property owner, default, template part and triggers. Use the checked-out source even if a NuGet cache or an online demo has the same version string.

For example, to locate the scroll owner of a control and the app overrides in PowerShell, run these read-only searches from the root. Substitute the control being inspected.

```powershell
rtk proxy git submodule status -- upstream/wpfui
rtk proxy git -C upstream/wpfui grep -n -E 'ScrollViewer|ItemsPresenter|Popup' -- 'src/Wpf.Ui/Controls/ComboBox/ComboBox.xaml'
rtk proxy git grep -n -E 'DefaultComboBoxStyle|ToolbarComboBoxStyle|TargetType="ComboBox"' -- 'optimizerDuck/UI/*.xaml'
```

Use `git` directly when `rtk` is unavailable. If the source is missing, check the submodule state before attempting initialization. Preserve any existing edits.

## Local starting points

| Surface | Check in the app | Watch for |
|---|---|---|
| Page and section | `PageRootStyle`, `PageTitleStyle`, `PageDescriptionStyle`, `SectionHeaderStyle` | The shell can already supply a title or margin. Use the actual style target type. |
| Repeated item | `ListRowStyle` or `CardSurfaceStyle`, `SecondaryTextStyle`, `CaptionTextStyle` | Additional borders, nested scroll owners or extra focus stops can obscure the intended action. |
| Toolbar | `ToolbarPanel`, `SearchBoxStyle`, `ToolbarComboBoxStyle` | The combo style expects a choice with a label and icon. Check the actual item type and text search. The search style is for `ui:TextBox`. |
| Settings | `UI/Pages/SettingsPage.xaml`, `SettingsSectionStyle`, `SettingsRowHeaderStyle` | A `CardExpander` may already manage the header button. Keep editing and disclosure independent. |
| Dialog | `UI/Dialogs`, `DialogRootStyle`, fork `ContentDialog.xaml` and its host | The app can supply a user control inside an existing dialog. Keep the original title, buttons, cancellation and focus owner. |
| Choice and value | WPF `CheckBox` and `ComboBox`, WPF UI `ui:ToggleSwitch`, `ui:NumberBox` | Preserve null, unknown, validation, update trigger, keyboard and async command behavior. |

Paths starting with `UI/` in the table are relative to `optimizerDuck/`. Toolkit `SettingsCard` and WinUI `ScrollView` describe reference behavior. Reuse WPF primitives and the fork. Verify a property exists here before using sample XAML.

## Layout fixes at the correct level

**Settings row.** A finite Grid column can wrap a label. A horizontal StackPanel measures along its stacking direction without that limit. Use a flexible text column with an auto-sized editor. Move the editor below the label as space runs out. For a search box or number field, check effective minimum and maximum widths in the style before adding more constraints. Let a narrow toolbar wrap related commands together.

For example, give the row two Auto rows and columns `*,Auto`. Put the editor in the trailing column. In a template trigger for a narrow container, span the label across both columns and move the same editor to row 1, column 0. Span it across both columns and align it to the start. Check the threshold against the widest useful translation. Use `WidthToColumnConverter` only if its breakpoints fit. For an independent command strip, inspect `ToolbarPanel` first. It already wraps children by their desired width and limits how far a leading search field grows.

Check available height too. A tall settings section in an Auto row can leave a star-sized list with no space. Move related options into the same scrolling region for short forms, or constrain the header so a long virtualized list keeps a finite, usable viewport.

**Equal-height tiles.** Inspect the panel, generated container, content presenter and data template in order. A bottom-aligned child inside a content-sized parent has nowhere to move. Give the template the whole cell. In a stretched Grid, let a star row absorb slack. Put persistent controls in an Auto row or bottom-align them in that finite space. Reserve a separate place above them for optional status text. A collapsed or wrapped badge must not lift a sibling action. Compare the actual child bounds, including margins, across a mixed row.

**A scrolling list.** Trace the wheel to the viewer that owns the finite viewport. Check the actual `IScrollInfo`, `ScrollOwner`, scroll unit and source of `CanContentScroll`. A control name alone cannot prove virtualization. For long lists keep the items presenter connected to its panel and the viewer. Check how many containers exist, how state follows each item when recycled, and whether the last action is reachable. See [WPF control performance](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-controls).

**A popup or dialog.** Inspect the popup child on its own presentation source. Name the viewer handling input now and the next eligible viewer at an edge. Respect a child's refusal to hand off. Preserve the existing [routed event](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/events/routed-events-overview) and avoid applying a wheel delta twice. Verify template changes, close during an animation and reopening.

## State, theme and motion

Use a stable binding for each action and its accessible name. A checkbox can own the label and description as content while a link and a split button remain separate siblings. Avoid a second click handler that toggles the same selection. Keep item state on the item or the owning view model if the container may be reused. A displayed or recycled control must never issue an unintended write.

Read the light, dark and contrast resources in the fork. Prefer existing semantic dynamic brushes such as `TextFillColorSecondaryBrush` and `CardBackgroundFillColorDefaultBrush` when the value changes with the theme. Static layout resources are appropriate for fixed spacing. Avoid encoding a value solely by color or painting a status color behind a button whose own state already carries meaning.

Read `ui:Motion` and the effective app preference. Respect Follow Windows, On and Off independently from Smooth Scrolling. Ensure an interrupted animation ends in the correct state and a disabled command cannot erase the current label. Keep focus indicators, template parts and automation behavior intact. Measure the work of hidden branches before replacing a template. Use localized strings and keep the [WPF automatic layout guidance](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/use-automatic-layout-overview) in mind when testing long translations.
