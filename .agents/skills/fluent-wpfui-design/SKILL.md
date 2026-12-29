---
name: fluent-wpfui-design
description: Design, implement or review native optimizerDuck WPF pages, dialogs and controls against Windows 11 and WinUI 3. Use for XAML layout, control choice, theming, accessibility, motion and visual regressions. Skip for work confined to services, packaging or the website.
---

# Design a Windows surface in optimizerDuck

Start with a user task. A person choosing files to delete needs to compare sizes and review the selection. A person changing the app theme expects the result as soon as they choose. These tasks call for different controls even if both screens contain rows of options.

## Establish the behavior

Read the page or dialog, view model, command and current template. Trace what a click, Space, Enter, Escape, focus loss and Back actually do. Identify who owns selection, what is pending, when the system changes, and where failure appears. Keep scope and publication permissions from the request and repository instructions.

For a visual change, inspect the current surface with representative data. Find the matching [Windows pattern and Gallery example](references/windows-patterns.md). Read the sample in its container and look at its rendered image. Record which details help this task. A gallery demonstration can deliberately constrain a control to leave room for the code editor.

Check the [local WPF implementation](references/wpf-implementation.md) before choosing a property or replacing a template. Windows design guidance describes behavior. The checked-out fork and app resources determine which APIs, measurements and defaults are available.

## Compose the screen

- Give the page one clear reading order. Lead with its purpose, put frequent actions near their scope, and align the information people compare. Keep the same landmarks through loading, empty, ready, busy and error states.
- Group related settings under a short heading. Use an expander for options that depend on a visible choice. Keep the main choice and its current value readable when collapsed.
- Keep a list or group wide enough for comparison. Give a short editor room for its expected value, affordances and translation. Let the label wrap first. Move the editor to a new line before controls collide. A multiline editor may need the whole content width.
- For repeated tiles, agree on a common bottom edge for actions. Fit long descriptions and status messages above it. Verify the tallest supported and unsupported items in the same row.
- Show the exact target, unit, risk and scope before a destructive action. Keep selection, navigation, disclosure and execution separate. Preserve confirmation and cancellation, including during transitions.

## Implement and review

Reuse the closest app styles, native control semantics and existing bindings. Prefer a change in the affected template. Edit a shared style or the fork when the behavior belongs to every affected consumer and a second consumer confirms it.

Inspect the result with the [visual and behavior checks](references/verification.md). For a review, report the visible failure, reproduction and smallest fix with the affected file. For implementation, show the changed states, checks run and any missing coverage. Distinguish a layout measurement from a visible frame and a mock command from a system change.
