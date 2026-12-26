# optimizerDuck Controls

[optimizerDuck Controls](https://github.com/itsfatduck/wpfui/tree/optimizerduck) is an independent fork of [WPF UI](https://github.com/lepoco/wpfui) by Leszek Pomianowski and the WPF UI contributors. The `optimizerduck` branch starts at [4.3.0](https://github.com/lepoco/wpfui/commit/153baadeaf475875a81a4605881ca5c2dbe53972). The gitlink at `upstream/wpfui` pins the exact revision used by this checkout. The first fork commits carry `Original-Commit` trailers linking them to the earlier changes in this repository.

## Clone and build

```powershell
git clone --recurse-submodules https://github.com/itsfatduck/optimizerDuck.git
cd optimizerDuck
dotnet build optimizerDuck.slnx
```

For an existing clone, first check `git status` and, if initialized, `git -C upstream/wpfui status`. Save local edits and give any detached commits a branch before pulling the app. After pulling, or after an ordinary clone, run `git submodule update --init --recursive` from the app root. When crossing the initial migration, keep a separate copy of any private files in the former source directory or use a fresh clone.

Open `optimizerDuck.slnx` and edit C# or XAML in `upstream/wpfui/src`. The app references Wpf.Ui and Wpf.Ui.DependencyInjection. Both reference Wpf.Ui.Abstractions. The tests follow the same graph. Rebuild the solution to pick up changes directly.

In this checkout the three projects target .NET 10, use assembly names as project IDs and skip NuGet packaging, signing and the upstream SourceLink package. The file properties identify the fork as optimizerDuck Controls. Existing `Wpf.Ui` assembly names and XAML namespaces stay compatible.

The app embeds the fork's `LICENSE.md` (MIT) and `ThirdPartyNotices.txt` from [the pinned source](wpfui). The source tree also contains `SourceNotices.txt` for documentation and examples. The release workflow packages both repositories in `optimizerDuck-Source-<version>.zip`. With that archive, extract the files and run `dotnet build optimizerDuck.slnx` from the extracted app directory. No Git checkout is required.

## Change the library

A submodule update normally leaves a detached HEAD. Before editing, compare the recorded pin and the child HEAD. Use an existing development branch at that revision or create a new branch from the clean pin.

```powershell
git ls-tree HEAD -- upstream/wpfui
git -C upstream/wpfui status --short --branch
git -C upstream/wpfui rev-parse HEAD
git -C upstream/wpfui switch -c my-wpfui-change
```

Commit library edits inside the submodule. After review and testing, integrate them into the fork's `optimizerduck` branch and push that branch when authorized. Verify the exact revision is available on GitHub. With the child checked out at that revision, run `git add upstream/wpfui` and commit the pin in the app. App-only changes need no fork commit.

## Review upstream and roll back

Check `git -C upstream/wpfui remote -v`. Maintainers can add the upstream remote once if absent.

```powershell
git -C upstream/wpfui remote add upstream https://github.com/lepoco/wpfui.git
git -C upstream/wpfui fetch upstream --tags
git -C upstream/wpfui log --oneline 4.3.0..upstream/main
```

Review the chosen tag or commit, including build inputs and licenses. Try selected changes on a separate branch from the pin. Preserve the fork's window chrome and DPI handling when resolving conflicts. Check restore, tests, themes, navigation and both publish profiles before advancing the pin. Builds never follow a branch tip.

For a pin-only rollback, protect all child work first, then revert the parent pin commit in a clean checkout and run `git submodule update --init --recursive`. To undo the initial conversion, use a **fresh app clone without submodules** and revert the migration commit there. Keep the original child checkout and its local branches safe until the restored source tree is verified.
