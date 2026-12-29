# Verify what a user can see and do

Pick checks that can expose the failure. Use a representative window, real resource dictionaries and safe sample data. Compare the same size, scale, language, data and state before and after. Keep test commands separate from real apply, revert, file deletion and settings persistence.

Run GUI checks on an isolated Windows desktop by default. Verify the worker's desktop before creating a window and stop if isolation fails. Never switch the user's desktop, send system input or place a test window above their work. `ShowActivated="False"` alone still permits a window to cover other apps. If a check requires visible presentation, report the gap and wait for a dedicated session before running it.

## Inspect the result

- Start at the usual width, then shrink through the actual reflow threshold. Widen again without losing focus, text or selection. Check the smallest supported window and the width remaining after navigation. Compare full-page screenshots and the changed region.
- Try English, Vietnamese, a long translation and an RTL layout when alignment or copy changes. Include a long path, an unbroken token, an empty value and a large formatted number. Keep paths and number groups legible. Try fractional DPI and text enlargement if available.
- Compare light, dark and contrast themes, including a live switch. Inspect keyboard focus, hover, pressed, disabled, selected and partially selected states as applicable. A user must be able to identify the action and read warnings without relying on hue or hover.
- For a cleanup list, return one result while the other rows are still scanning. Vary the formatted total with nothing selected. Even hidden text can change the width of a toolbar. Compare empty, partly selected, all selected and busy states. For optimization tiles, place blocked, unsupported, applied and configurable items next to ordinary items. Vary the column count.

Check [text contrast](https://learn.microsoft.com/en-us/windows/apps/design/accessibility/accessible-text-requirements) against the actual surface in each state. For ordinary active text, aim for at least 4.5:1. Resolve theme brushes and composite transparency over the background before measuring. Sampling a softened glyph edge can give a misleading value.

Check [target size and separation](https://learn.microsoft.com/en-us/windows/apps/develop/input/guidelines-for-targeting) at the boundary between adjacent actions. Try both sides of a split button, then repeat while the button is busy. A click in the old command area must not fall through to a checkbox or another command.

## Check geometry and commands separately

| Question | Observable check |
|---|---|
| Do footers really align? | Transform each persistent button or switch to the common row's coordinates. Compare bottom edges of like controls within a device pixel, and centers for differently sized controls. Check the gap to the card edge too. A row can be evenly misplaced. |
| Can someone compare sizes? | Check the trailing edge and unit of every size. Wrap the description, keep the size and command clear of each other, and inspect the compact arrangement. |
| Does the toolbar fit? | Check the bottom of each action against the first row as totals change. Try a group that fits exactly at fractional DPI, then remove one device pixel. A wrapped row needs space of its own. |
| Where does a tooltip end? | Move from the field to its description, nearby whitespace and other targets inside the same card. The tooltip should close once the pointer leaves the field, the tooltip and the space connecting them. Repeat with clipped text and a disabled selection control. |
| Can a person operate just one thing? | Hit-test the label, checkbox, icon, link, menu and command. With fakes, verify the intended item and count. Clicking a link must not select or execute. Opening a split menu must not run its primary action. |
| Can the keyboard complete the task? | Check tab order, visible focus, Space, Enter, Esc, arrow navigation and return focus as appropriate. Inspect names, roles and values in automation peers. A name check alone does not validate a screen reader. |
| Is the last row usable? | Scroll to the end, hit-test the last enabled button before any focus or bring-into-view call, filter there, reverse and resize. Confirm the thumb, content, status and command still correspond to the right items. |
| Can work be interrupted? | Open, close, reopen, change pages and replace a model while a save or animation is pending. Ensure stale work cannot restore the wrong focus, persist a recycled value or replay a command. |

## Match the evidence to the claim

Use the existing STA test utilities and window resources for repeatable behavior checks. Follow the repository instructions for build and targeted tests. Avoid assertions about source formatting. When a template needs application-level resources, use an isolated sample process outside the test runner and keep its reproduction steps.

A passing build checks markup compilation. A layout probe checks bounds and hit targets. Inspect a rendered image before accepting a visual change. Use a visible test window and a sequence of frames for claims about smoothness or flicker. Capture only the authorized window with synthetic data. A popup can have a separate HWND. Report missing capture, device or assistive technology coverage.

For a performance claim, separate waiting for data, UI-thread input latency, first useful content and later work. Compare paired runs at matching settings with and without instrumentation. A rendering callback or an offset change is not a displayed frame. Report uncertainty when the effect is comparable to run-to-run variation.
