# WPF UI in optimizerDuck

This directory contains a source snapshot of [lepoco/wpfui 4.3.0](https://github.com/lepoco/wpfui/releases/tag/4.3.0) at [`153baadeaf475875a81a4605881ca5c2dbe53972`](https://github.com/lepoco/wpfui/commit/153baadeaf475875a81a4605881ca5c2dbe53972), the revision recorded in the three NuGet packages previously used by optimizerDuck.

Edit C# or XAML under [src/Wpf.Ui](src/Wpf.Ui) and rebuild `optimizerDuck.slnx`. The app references `Wpf.Ui` and `Wpf.Ui.DependencyInjection` directly. Both reference `Wpf.Ui.Abstractions`. Tests use the same projects through the app.

## Local build

- The three complete project directories retain the upstream source, dictionaries, icons and fonts. The local project files target only `net10.0-windows` for Wpf.Ui and `net10.0` for the other two libraries.
- The local build disables package creation, standalone publishing and the upstream SourceLink package. The NuGet package IDs apply only when packing, so each local assembly appears once in the app's dependency manifest.
- The assemblies retain their upstream names and versions. They are unsigned because the release signing key belongs to upstream.
- The app embeds the [MIT license](LICENSE.md) and [third-party notices](ThirdPartyNotices.txt) in both portable and single-file builds.

## Updating the snapshot

1. Verify the next release tag and commit in a separate checkout. Compare the pinned and new revisions for the three directories under `src/` and the root files `.editorconfig`, `BannedSymbols.txt`, `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`, `LICENSE`, `LICENSE.md` and `ThirdPartyNotices.txt`. Check for new build inputs and license changes.
2. Export that diff with `git diff --binary --full-index --output=<patch> <old> <new> -- <paths>`. From a clean optimizerDuck checkout, apply it with `git apply --3way --directory=upstream/wpfui <patch>`. Resolve conflicts against the local build settings and keep any additional local fixes in separate commits.
3. Update the pin and attribution. Restore, build, run the full test suite, check the resolved project references and exercise both publish profiles. Verify navigation, themes, localization and icon rendering.
