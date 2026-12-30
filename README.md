# ASM-Lite - Avatar Settings Manager Lite

[![CI](https://img.shields.io/github/actions/workflow/status/VRC-Staples/AvatarSettingsManager-Lite/ci.yml?branch=main&label=ci)](https://github.com/VRC-Staples/AvatarSettingsManager-Lite/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/VRC-Staples/AvatarSettingsManager-Lite?label=release)](https://github.com/VRC-Staples/AvatarSettingsManager-Lite/releases/latest)
[![VPM Listing](https://img.shields.io/github/actions/workflow/status/VRC-Staples/AvatarSettingsManager-Lite/release.yml?branch=main&label=vpm%20listing)](https://github.com/VRC-Staples/AvatarSettingsManager-Lite/actions/workflows/release.yml)
[![License](https://img.shields.io/github/license/VRC-Staples/AvatarSettingsManager-Lite)](LICENSE)
[![Discord](https://img.shields.io/badge/Discord-join-5865F2?logo=discord&logoColor=white)](https://discord.gg/WyDmWdThXM)

A lightweight prefab that adds Save, Load, and Clear Preset for expression parameter presets on VRChat avatars.

This guide covers `1.2.0`. For the latest published build, use the [stable VCC installation](#stable-release-via-vcc-recommended).
If you already use ASM-Lite, read the [upgrade steps](#upgrading-from-earlier-versions) before you rebuild.

See the [changelog](CHANGELOG.md) and [AI usage policy](AIPOLICY.md).

---

## Overview

ASM-Lite lets you save your current expression parameter values into preset slots, reload them at any time, or clear a slot back to defaults, all from the in-game expression menu.

An expression parameter is a named avatar setting, such as a clothing toggle or a color value.
Each preset slot stores the settings you choose to include in backups.
You do not need OSC or a separate application to use presets in VRChat.

Configure ASM-Lite in **Tools → .Staples. → ASM-Lite**. Select an avatar, choose your settings, and click **Add ASM-Lite Prefab**.
ASM-Lite generates an animation controller, expression parameters, and menus for that avatar.
VRCFury's **FullController** feature connects these assets to the avatar during its build.

---

## Prerequisites

- Unity `2022.3.22f1` and a VRChat avatar project managed through VRChat Creator Companion (VCC).
- VRChat SDK - Avatars `3.7.0` or later, installed through VCC.
- VRCFury `1.999.0` or later, installed through VCC.

These [dependency minimums](COMPATIBILITY.md) do not guarantee that every build processor runs in a supported order.
The [CI project](Tools/ci/unity-project/Packages/manifest.json) uses VRCFury `1.1334.0`.
ASM-Lite also recognizes the reviewed cleanup callbacks in VRCFury `1.1493.0`, NDMF `1.15.1`, and Modular Avatar `1.19.0`.
This does not grant other processors permission to change parameters after the final count.
If ASM-Lite cannot verify the final parameter count, it stops the build. Record the processor name and installed versions from Unity before you report the error.

---

## Installation

### Stable Release via VCC (Recommended)

1. Open the **VRChat Creator Companion**.
2. Go to **Settings → Packages → Add Repository**.
3. Paste `https://vrc-staples.github.io/AvatarSettingsManager-Lite/index.json`.
4. Open your avatar project in VCC.
5. Search for **Avatar Settings Manager - Lite** and add the stable version of `com.staples.asm-lite`.
6. In Unity, open **Tools → .Staples. → ASM-Lite**.

If you use a `.unitypackage` from [GitHub Releases](https://github.com/VRC-Staples/AvatarSettingsManager-Lite/releases), import it through **Assets → Import Package → Custom Package** instead.
Do not install a second copy under `Assets`. GitHub's **Source code** downloads are not Unity installers.

### Development Checkout

1. Clone or download this repository.
2. In VCC, go to **Settings → User Packages → Add** and select the `Packages/com.staples.asm-lite` folder.
3. In a separate test project, add **.Staples. - Avatar Settings Manager - Lite** from the VCC package list.
4. In Unity, make sure that **Tools → .Staples. → ASM-Lite** opens without compilation errors.

---

## Usage

### In the Editor

1. Open **Tools → .Staples. → ASM-Lite**.
2. Select your avatar from the **Avatar Root** field.
3. Configure your settings (all options are available before adding the prefab):
   - **Slot Count** - number of preset slots (1-8).
   - **Menu Labels** - optional custom root, preset, action, and confirmation labels.
   - **Icon Mode** - what icons appear in the expression menu root and preset slots (see below).
   - **Action Icon Mode** - default bundled action icons or custom Save/Load/Clear icons.
   - **Install Path** - optional expression-menu path where ASM-Lite should appear.
   - **Customize parameter backup** - uncheck settings to exclude them from your presets.
4. Click **Add ASM-Lite Prefab**.

After installation, the available actions depend on the avatar's current state.

| Goal | Action |
| --- | --- |
| Apply new settings | **Rebuild ASM-Lite** regenerates the assets and updates the VRCFury connections. |
| Keep an editable copy with the avatar | **Vendorize (Keep Attached)** connects the avatar to its own `GeneratedAssets` folder. |
| Stop using that copy but keep the prefab | **Return This Avatar to Package Managed** switches the attached avatar back to the normal workflow. |
| Keep presets without the editable prefab | **Detach ASM-Lite** writes the runtime data into the avatar assets before it removes the prefab. |
| Edit a detached avatar again | **Return to Package Managed** restores the editable prefab. |
| Remove ASM-Lite | **Remove Prefab** removes the prefab and cleans up ASM-Lite runtime data, including supported legacy entries. |

### In-Game

1. Open the **Expression Menu**.
2. Navigate to **Settings Manager**, or use the menu path and label you chose in Unity.
3. Pick a slot and choose an action:
   - **Save** - copies the selected avatar settings into the slot. Requires confirmation to prevent accidental overwrites.
   - **Load** - restores the selected avatar settings from the slot.
   - **Clear Preset** - resets the selected slot and its included live avatar settings to their configured defaults. Requires confirmation. Other saved slots remain unchanged.

---

## Settings

### Slot Count

The number of independent preset slots ASM-Lite manages, from 1 to 8.
Each slot stores the expression parameters selected for backup. Changes take effect after a rebuild.

### Menu Labels

You can rename the root menu, preset slots, actions, and confirmation buttons before or after you add the prefab.
Leave a field blank to use its default label.

### Install Path

By default, **Settings Manager** appears at the root of the expression menu.
You can choose an existing submenu or a VRCFury MoveMenu destination. Select the root to clear the custom path.

### Parameter Backups

By default, ASM-Lite saves the eligible settings it finds on the avatar, including supported VRCFury toggles.
To leave a setting alone, enable **Customize parameter backup** and uncheck it under **Parameter Backup**.
Save, Load, and Clear Preset then leave that setting unchanged.

ASM-Lite matches the exact parameter name. For example, `Eyes/Tint` and `Eyes//Tint` are separate settings.
Leading and trailing spaces also matter. After you change the selection on an installed avatar, click **Rebuild ASM-Lite**.

### GoGo Loco Emotes

By default, ASM-Lite leaves `Go/Float` and `Go/VRCEmote` under GoGo Loco's control.
This prevents **Load** and **Clear Preset** from interrupting an emote by changing those values.
The separate `VRCEmote` parameter and other GoGo Loco settings still follow the normal backup rules.

If you need the previous behavior, enable **Back up GoGo Loco emote controls** before you rebuild.
Your parameter exclusions still apply.

### Parameter Capacity

ASM-Lite uses local parameters, so it adds no network sync bits. Local parameters still count toward the SDK's separate parameter-count limit.
More preset slots need more backup parameters.
The editor shows a count or an estimate. Build-time tools can change that count, so a final check also measures the processed avatar.
For guarded ASM-Lite builds, an over-limit or unverifiable final count stops the build rather than reporting a false success.

If ASM-Lite's backup storage exceeds the limit, enable **Customize parameter backup** and exclude settings you do not need to save.
If the original avatar already exceeds the limit, reduce its parameters outside ASM-Lite too.

### Icon Mode

Controls the icons displayed for the ASM-Lite root menu and each preset slot.

| Mode | Behavior |
|---|---|
| **Multi Color** | Each slot automatically gets a distinct gear color cycling through Blue, Red, Green, Purple, Cyan, Orange, Pink, Yellow. |
| **Same Color** | All slots use one gear icon. Choose from Blue, Red, Green, Purple, Cyan, Orange, Pink, or Yellow. |
| **Custom** | Assign your own Texture2D per slot. |

### Action Icon Mode

Controls the icons shown for **Save**, **Load**, and **Clear Preset** actions inside each slot menu.

| Mode | Behavior |
|---|---|
| **Default** | Uses bundled action icons for Save, Load, and Clear Preset. |
| **Custom** | Lets you assign custom Texture2D icons per action. If a custom icon is left unassigned, ASM-Lite falls back to the bundled default for that action. |

---

## How It Works

During a rebuild or avatar build, ASM-Lite follows this flow:

1. **Find the settings to save.** Read the avatar's expression parameters and supported VRCFury parameters.
   Skip ASM-Lite's own parameters and apply the user's exclusions.
2. **Generate an avatar-owned copy.** Build the animation controller, expression parameters, and menus in a temporary folder.
   Check the generated assets before selecting them for use.
3. **Connect the generated assets.** Update the avatar's asset references and its live VRCFury FullController references.
   Keep the previous assets available until the operation completes, so a failed change can restore the previous state.
4. **Merge with the avatar build.** VRCFury merges the generated controller, parameters, and menus into its build output.
   ASM-Lite then reconciles its controller content with that processed output.
5. **Check the final parameter count.** Measure the processed expression parameters after build-time tools have run.
   Do not treat an editor estimate as proof that an avatar can upload.

### Where Generated Assets Live

- `Packages/com.staples.asm-lite/GeneratedAssets` contains the shipped templates, not the default location for an avatar's rebuilt output.
- The normal attached workflow uses `Assets/ASM-Lite/<owner>/WorkingAssets`.
- Vendorize and Detach use an avatar-owned `Assets/ASM-Lite/<owner>/GeneratedAssets` folder.

`<owner>` identifies the avatar object, not just its display name. Two avatars with the same name must not share generated assets.
ASM-Lite checks ownership before replacing or removing files. Do not rename these folders to match an avatar's display name.

If a saved scene or prefab still uses the previous assets, ASM-Lite can keep a backup folder and report its path in the Console.
It does not save your scene for you. Do not delete the backup while anything still references it.

The backup parameters (`ASMLite_Bak_*`) are local-only and do not consume the expression parameter sync budget.
New output uses configured default values directly instead of generating separate `ASMLite_Def_*` storage parameters.

The control trigger parameter (`ASMLite_Ctrl`) is also local-only and never networked. ASM-Lite takes **zero synced bits** from your parameter budget regardless of slot count.

> Special thanks to **[Nanochip](https://jinxxy.com/Nanochip)** for pointing out that synced parameters were never necessary here in the first place.

---

## Upgrading from Earlier Versions

Back up the complete Unity project first. Installing an older package cannot restore changed scenes or generated assets.

1. Open a separate copy of the project and update the existing package.
2. Select the avatar in **Tools → .Staples. → ASM-Lite**.
3. Review your exclusions, especially similarly named VRCFury toggles and names with spaces or repeated slashes.
4. If you use GoGo Loco, review the [emote setting](#gogo-loco-emotes). The default changed in `1.2.0`.
5. For an attached avatar, click **Rebuild ASM-Lite**. For a detached avatar, return to package management only if you want to edit it.
6. Inspect the Console and the generated menu before you save. Reopen the scene and test two slots independently.

Rebuild repairs supported missing or empty FullController entries. You do not need to remove the prefab first.
Some `1.1.0` menus still point into the package. If the avatar, controller references, and old menu layout match,
**Rebuild ASM-Lite** reconnects the menus within the avatar's own folder and keeps the original files in a `GeneratedAssets__legacy__…` folder.
Keep that folder until you have saved, reopened, and verified the upgraded project. Do not delete it if anything still uses it.
If ASM-Lite reports unknown ownership, a conflicting menu helper, or an unsupported VRCFury layout, stop and keep the existing assets.
Record the full Console message. To undo the upgrade, restore the complete project backup.

---

## Building from Source

The distributable package lives in `Packages/com.staples.asm-lite/`.
Use VCC to resolve the VRChat SDK and VRCFury dependencies in your development project.

### Code Map for New Contributors

Start with [ASMLiteComponent.cs](Packages/com.staples.asm-lite/ASMLiteComponent.cs) for the settings and build entry point.
Then follow [ASMLiteBuilder.cs](Packages/com.staples.asm-lite/Editor/ASMLiteBuilder.cs) to see how it generates the controller, parameters, and menus.

| Area | Entry point | Responsibility |
|---|---|---|
| Editor operations | [ASMLiteLifecycleTransactionService.cs](Packages/com.staples.asm-lite/Editor/ASMLiteLifecycleTransactionService.cs) | Coordinates Rebuild, Vendorize, and Detach. Keeps backups until the complete operation can commit. |
| Generated files | [ASMLiteGeneratedAssetMirrorService.cs](Packages/com.staples.asm-lite/Editor/ASMLiteGeneratedAssetMirrorService.cs) | Selects avatar-owned folders, stages copies, and restores previous files after a failure. |
| VRCFury integration | [ASMLiteFullControllerWiring.cs](Packages/com.staples.asm-lite/Editor/ASMLiteFullControllerWiring.cs) | Reads and updates the live controller, menu, and parameter references on the prefab instance. |
| Parameter limits | [ASMLiteBuilder.ParameterBudget.cs](Packages/com.staples.asm-lite/Editor/ASMLiteBuilder.ParameterBudget.cs) and [ASMLiteParameterBudgetBuildGuard.cs](Packages/com.staples.asm-lite/Editor/ASMLiteParameterBudgetBuildGuard.cs) | Estimate capacity in the editor and validate the final processed count. |
| Tests | [Tests](Packages/com.staples.asm-lite/Tests/) and [suites.json](Tools/ci/test-suites/suites.json) | Hold the regression tests and define which groups the runners select. |

Edit the canonical package above, not an installed copy in another avatar project.

### Automated Validation

CI (continuous integration) runs automated checks on GitHub for a particular source commit.
EditMode tests check editor behavior. PlayMode tests run Save/Load behavior in Unity with an avatar emulator.

Run contributor EditMode validation through the canonical command:

```bash
bash Tools/ci/bin/run-editmode-local.sh
```

With no arguments, the runner uses the Unity project at `Tools/ci/unity-project`.
It selects the default test groups from `Tools/ci/test-suites/suites.json`.
The runner defaults to Docker and needs a configured Unity license. It launches Unity and writes test artifacts.
It is not a documentation-only check.

The default run writes `artifacts/editmode-results.xml` and a separate report for each group in the [suite map](Tools/ci/test-suites/suites.json).
The [method ledger](Tools/ci/test-suites/test-suite-ledger.json) and [readable inventory](Tools/ci/docs/asmlite-tests-audit.md) describe test methods, not run results.
One method can produce multiple cases. Use the XML from the run to count executed cases.

CI adds these release checks:

- **Commit identity** checks author and committer metadata and co-author trailers on configured pushes and pull requests.
- **CI Asset Hygiene** rejects local project files and generated Unity build output in source control.
- **Unity results** must come from the current run and include at least one passing case. CI rejects failed, skipped, inconclusive, and inconsistent reports.
- **Generated asset checks** compare the protected package outputs with Git after CI restores the templates and prefab.
- **PlayMode Save/Load Tests** run `ASMLite.Tests.PlayMode.ASMLiteAv3SaveLoadRuntimeTests` in the CI Unity project with VRCFury and Lyuma Av3 Emulator available.

Both CI test launches use `-overrideTextureCompression forceFastCompressor` to disable Crunch during test-project texture imports.
This avoids the reported Linux Crunch import crash by using faster, lower-quality test compression. It does not edit the SDK's texture metadata.

The [formal checks](Tools/formal/application/check.py) cover selected decisions and state transitions.
They do not prove that Unity serializes a scene correctly or that presets work in the VRChat client.

For interactive editor checks, use the [visible smoke runner](Tools/ci/bin/run-visible-smoke-local.sh).
It launches Unity and requires a separate project setup.

### Before Shipping

Use a disposable project and a private test avatar. Record the Unity, SDK, VRCFury, and ASM-Lite versions.

1. Test a clean install and an upgrade from the previous stable version. Reopen both projects and inspect the Console.
2. Run `ASMLiteParameterBudgetPipelineTests` in EditMode and `ASMLiteFirstBuildPlayModeTests` in PlayMode with graphics enabled.
3. Test the first build with custom icons, a nested menu, and an excluded toggle. Do not rebuild to hide a failure.
4. Vendorize, detach, and return one of two same-named avatars. Reopen the scene and inspect both avatars for missing or crossed references.
5. In VRChat, save different values in two slots. Change the live values, load each slot, then clear one.
6. Make sure that only the cleared slot and its included live settings return to defaults. Test the other slot and the excluded toggle again.
7. With the default GoGo Loco setting, start an emote. Make sure that **Load** and **Clear Preset** leave it running.

---

## Releases

- **Stable releases** publish from `main` when the package version is newer than the latest stable release.
  The workflow checks compile, lint, and EditMode results for the exact commit, creates the version tag, and updates the VPM listing.
- **Maintenance betas** are separate prereleases. The [changelog](CHANGELOG.md) distinguishes their tag names and package versions.
- **Nightly builds** use `dev`, not `maintenance`. The workflow is scheduled for 05:00 UTC daily and also runs on `dev` pushes or manual dispatch.
  It checks compile, lint, and EditMode results for the selected source commit before publishing. Scheduled start times can be delayed by GitHub.

---

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for a full version history.

---

## Thanks

- **[Blue Angel](https://payhip.com/BlueAngel)** - for the challenge that started this: proving a Settings Manager could work without OSC and be fully Quest compatible.
- **[Nanochip](https://jinxxy.com/Nanochip)** - for the insight that no synced parameters were needed at all, leading to a zero-bit footprint.

---

## License

GPL-3.0 - see [LICENSE](LICENSE) for details.
