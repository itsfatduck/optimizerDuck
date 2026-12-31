# Privacy Policy

**Last updated December 31, 2026**

> [!NOTE]
> optimizerDuck applies changes on your PC. The Dashboard checks GitHub for updates automatically. Viewing source code can also contact GitHub.

## What the App Sends

| Action | Request |
| --- | --- |
| Open the Dashboard for the first time in a session | The app asks `api.github.com` for the latest optimizerDuck release. |
| View the source for an optimization or Customize setting | The app can fetch the relevant code file from `raw.githubusercontent.com` to find the lines to open in your browser. The URL includes the repository, version tag or branch, and file path. |

Both requests identify optimizerDuck and its version. GitHub can see the IP address the connection comes from. The app doesn't send usage statistics, settings, hardware IDs, change history, or crash reports with these requests.

---

## What Happens on Your Machine

optimizerDuck reads system information, including graphics adapter IDs, to identify your hardware. You can apply local settings offline.

The app stores its records under `%LocalAppData%\optimizerDuck\` by default.

- `appsettings.json` holds your preferences.
- `Revert\` holds undo data. USB power backups can include device instance names so the app can identify the right device.
- `History\` holds reports of changes.
- `optimizerDuck.log` can include the actions you take, your language, URLs, full file paths, and device identifiers.
- `Crashes\` can contain exception messages and stack traces.

If you report a problem, share only the relevant excerpts. Remove usernames, file paths, and device identifiers first.

---

## Open Source Transparency

You can inspect the [update check](optimizerDuck/Services/System/UpdaterService.cs), [source lookup](optimizerDuck/Common/Helpers/GitHubSourceHelper.cs), and [local logging setup](optimizerDuck/App.xaml.cs) in the project repository.

---

## Third-Party Services

[GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) applies to update checks, source requests, and downloads. External links open in your browser, where the site you visit handles your data under its own privacy practices.

---

## Changes to This Policy

We update the date at the top of this page when we revise the policy.

---

## Contact

For privacy questions, open a [GitHub issue](https://github.com/itsfatduck/optimizerDuck/issues), join the [Discord community](https://discord.gg/tDUBDCYw9Q), or visit the [project website](https://optimizerduck.app/).
