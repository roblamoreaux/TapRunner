# TapRunner

A small Windows desktop front-end for running OpenTAP TapPlans, plus an OpenTAP `ResultListener`
plugin that reports live run status back to it. Created By Claude cause I am an electronic design
engineer not a software engineer.

Built and verified against the OpenTAP install on this machine: **`C:\OpenTAP`, OpenTAP 9.33.0**.

## Solution layout

```
TapRunner.sln
Directory.Build.props          # pins the plugin's OpenTAP package version to 9.33.0
src/
  TapRunner.App/                # WPF app (net9.0-windows) - the operator-facing dialog
  TapRunner.StatusListener/     # OpenTAP ResultListener plugin (net9.0) - builds a .TapPackage
  TapRunner.Protocol/           # tiny shared library: the named-pipe wire protocol used by both
  TapRunner.Installer/          # WiX v5 project - builds TapRunnerSetup.msi
```

`TapRunner.App` targets net9.0-windows (not net8) specifically so it needs no .NET runtime beyond
what OpenTAP 9.33's own WPF-based tools (Editor, WPF Controls, Results Viewer) already require on
this machine - installing TapRunner shouldn't mean installing a second, different .NET Desktop
Runtime alongside the one OpenTAP already needs.

## How it fits together

1. `TapRunner.App` reads a TapPlan's external (test plan) parameters and their default values by
   parsing the `.TapPlan` XML directly (every external parameter is stored right on the file as
   `Parameter="<name>"` on the property it belongs to - the same thing `tap.exe run
   --list-external-parameters` itself reads) and displays them, sorted alphabetically by name, in
   a dialog for the operator to review/edit. This is near-instant and - unlike running the plan
   through `tap.exe` just to open it - never touches any instruments/DUTs the plan's steps
   reference.
2. When **Run** is pressed, it launches `tap.exe run <plan> -e Name=Value ... --non-interactive`
   (or, if **Edit test plan** is checked, `tap.exe tui <plan>` or `tap.exe gui <plan>` - whichever
   editor is chosen under **Settings → Test plan editor**), passing a unique named pipe name to the
   child process via the `TAPRUNNER_PIPE` environment variable.
3. If the `TapRunner.StatusListener` plugin is installed **and enabled** in the OpenTAP bench's
   Results settings, it connects to that pipe from inside the `tap.exe` process and reports:
   `Running` → the live overall status while steps complete → the final verdict
   (`Passed`/`Failed`/`Error`/`Aborted`, circle goes fully lit; a run in which no step set a
   verdict ends as "Verdict not set", with no verdict circle lit). While running, **Passed** flashes
   as long as the run is passing; **Failed**/**Error** flash while a step's Fail/Error stands. If a
   parent step clears a child's failure (finishes `Pass` anyway, e.g. a retry), that circle goes
   dim instead and **Passed** flashes again; the dim circle stays after the run ends, to show the
   pass needed a cleared failure. The app uses these messages to
   drive the six status circles in real time. It also reports the instant each step *starts*
   (before its verdict/outputs are known), which the app shows as "Running: &lt;step name&gt;..."
   in the status line - so a step that never publishes a result (many simple/flow-control steps
   don't) is still visibly executing, not just silent until (or unless) it finishes.
4. A runtime clock under the logo (`hh:mm:ss`, counting actual hours past 24 rather than wrapping)
   starts the instant the `tap.exe` process is spawned and stops - freezing on the final value -
   the instant the run ends, however it ends (normal finish, Abort, or an unreported process exit),
   so the operator can see how long the current or most recent run has taken.
5. **Stop** sends a "please stop" message back down the same pipe; the plugin calls
   `TestPlanRun.MainThread.Abort()`, which is OpenTAP's normal cooperative abort (finishes the
   current step, runs cleanup/post-plan-run steps, then ends - verdict is normally `Aborted`).
   **Abort** bypasses the plugin entirely and kills the `tap.exe` process tree immediately.
6. Every status-line message and every completed step is also appended to a running session log
   (**Settings → Open TapRunner Log**), and any step that finishes Fail/Error additionally gets a fuller, multi-line
   entry in a second, uncapped log (**Failed**) - see "Logging" below.

## Building

Requires the .NET 8+ SDK (already installed: `dotnet 10.0.400`). The installer project needs the
WiX v5 build tooling, which restores from NuGet the first time you build it (same as the `OpenTAP`
NuGet package used by the plugin) - nothing to install by hand.

```
dotnet build TapRunner.sln -c Release
```

Or open `TapRunner.sln` in Visual Studio (with the [WiX Toolset Visual Studio
extension](https://marketplace.visualstudio.com/items?itemName=WixToolset.WixToolsetVisualStudioExtension2022)
installed, so it recognizes the `.wixproj`) and Build Solution. This produces:

- `src\TapRunner.App\bin\Release\net9.0-windows\TapRunner.exe` - the app, if you just want to run it as-is.
- `src\TapRunner.StatusListener\bin\Release\TapRunner.StatusListener.1.3.9.TapPackage` - the plugin package.
- `src\TapRunner.Installer\bin\x64\Release\TapRunnerSetup.msi` - the installer (see below).

## Installing with TapRunnerSetup.msi

Double-click `TapRunnerSetup.msi`. The first page shows the license (`LICENSE.txt`, the Mozilla
Public License 2.0); tick **I accept the terms in the License Agreement**, then either click
**Install**, or click **Advanced** to choose who TapRunner is installed for (from 1.3.9 on; earlier
versions were always just-me):

- **Install just for you** (the default - what **Install** does without opening Advanced): installs
  to `%LocalAppData%\Programs\TapRunner` with a Start Menu shortcut for the current Windows user
  only. **No admin rights or UAC prompt needed.** Another operator signed in on the same station
  would need to run the installer themselves too.
- **Install for all users of this machine**: installs to `C:\Program Files\TapRunner` (the next
  page lets you change it) with a Start Menu shortcut for every user. **Needs admin rights** -
  Windows shows a UAC prompt.

From a command prompt: `msiexec /i TapRunnerSetup.msi /quiet` installs just-me with no prompt;
`msiexec /i TapRunnerSetup.msi ALLUSERS=1 /quiet` from an elevated (admin) prompt installs for all
users.

Upgrades only replace an install of the same kind: installing all-users over an existing just-me
install (or the other way round) leaves both installed, each with its own Start Menu shortcut.
Uninstall the old one first (Windows Settings → Apps) when switching.

The installer:

1. Installs the app to the folder above and adds the Start Menu shortcut.
2. Drops the plugin's `.TapPackage` under `<install folder>\Plugin` for reference/manual reinstall.
3. Best-effort runs `tap.exe package install ...--overwrite` on that file, using whatever `tap.exe`
   is first on `PATH` (which is how the OpenTAP installer itself makes `tap` runnable from anywhere).
   If OpenTAP isn't installed, or `tap` isn't on `PATH`, this step silently does nothing - it never
   fails or blocks the TapRunner install itself, since machine setups vary.

   It runs that install from tap.exe's own folder (from 1.3.5 on). Run from anywhere else - the
   installer's default is `C:\Windows\System32` - tap.exe still loads the bench settings, instrument
   plugins that read config files relative to the current folder (the Riker switch matrix's
   `RSMDEFINE.CSV`) fail, and the install crashes without installing anything. Because plugin-install
   errors are ignored, the MSI still reports success; that is how stations kept the 1.3.3 plugin
   through the 1.3.4 installs. To check what OpenTAP has, look at the `Version` in
   `C:\OpenTAP\Packages\TapRunner.StatusListener\package.xml`. To install the plugin by hand, do the
   same - from the OpenTAP folder:
   `cd /d C:\OpenTAP` then `tap package install "<install folder>\Plugin\TapRunner.StatusListener.<version>.TapPackage" --overwrite`
   (`<install folder>` is `%LocalAppData%\Programs\TapRunner` for just-me, `C:\Program Files\TapRunner` for all users).
4. If Test Run Viewer is installed (its own installer records its folder under
   `Software\New Eagle\TestRunViewerSqlite` - in `HKCU` for a just-me install, in `HKLM` for an
   all-users one; the current user's copy wins if both exist - and `TestRunViewerSqlite.exe` is there), sets
   `ResultsViewerPath` in `config.json` to it, by running `TapRunner.exe --set-results-viewer "<path>"`
   (from 1.3.6 on). This saves only that setting and exits without opening a window. It runs on
   installs and upgrades, replacing whatever viewer was set; if Test Run Viewer isn't found the
   setting is left alone. Like the plugin step, it never fails the install.

Uninstalling TapRunner (Windows Settings → Apps, or the same .msi again) removes the app and Start
Menu shortcut, but does **not** uninstall the plugin package from OpenTAP - a live, working
OpenTAP install isn't something an app uninstaller should touch. Remove it yourself with
`tap package uninstall "TapRunner.StatusListener"` if you ever need to.

Windows Installer's classic validation rules (the "ICE" checks the linker runs) assume any file
installed under a per-user folder should be tracked via its own HKCU registry key rather than the
file itself, so it can be individually "repaired" if deleted - doing that for every one of the
app's ~10 harvested build output files would mean hand-writing a component per file instead of one
harvested file glob, just to satisfy an advisory best-practice check that has no bearing on the
package actually installing/uninstalling correctly. `TapRunner.Installer.wixproj` suppresses those
specific checks (`ICE38`, `ICE64`, `ICE91`) rather than doing that. It also suppresses `ICE57`, which
always misfires on a just-me-or-all-users package like this one (it can't know the Start Menu
folder follows the choice made at install time).

The installer's UI is WiX's `WixUI_Advanced`. Two of its defaults are overridden in `Package.wxs`:
just-me installs go to `%LocalAppData%\Programs` (WiX's default is `%LocalAppData%\Apps`), and
all-users installs go to the 64-bit Program Files taken from the `ProgramW6432` environment
variable. WiX's default, `ProgramFilesFolder`, is both the 32-bit folder and - because the
installer starts out as a just-me install - redirected by Windows Installer to
`%LocalAppData%\Programs`, so picking all users would otherwise still install into the current
user's profile.

The license page shows `src\TapRunner.Installer\License.rtf`, which is `LICENSE.txt` converted to
RTF (the installer's license box only takes RTF). If `LICENSE.txt` changes, regenerate it.

**Either way**, one manual step remains after installing (can't be automated - it's a one-time
choice in the OpenTAP bench settings, not a file the installer can just drop in place):

- **Enable "TapRunner Status" as a Result Listener**: open the OpenTAP Editor (`tap.exe editor`) or
  TUI, go to *Settings → Results*, add **"TapRunner Status"** to the configured result listeners
  (it was installed in the step above), and make sure it's enabled - alongside whatever other
  listeners you already use (SQLite/CSV etc.); they all run together, TapRunner doesn't disable them.
- In `TapRunner.exe`, click **Settings...** and confirm the `tap.exe` path (defaults to
  `C:\OpenTAP\tap.exe`) and the working directory you want the OpenTAP process run in.

If the Result Listener step is skipped, TapRunner still runs the plan - it just won't get any live
status messages, and the app tells you so and lights the Error circle rather than guessing a verdict.

### Why WiX v5, not the current v7

The installer project pins `WixToolset.Sdk/5.0.2` (and matching v5.0.2 extensions) rather than the
latest WiX Toolset (v7). Starting with v6, the `wix` CLI requires accepting a new "Open Source
Maintenance Fee" EULA before it will do anything - that's a licensing decision for New Eagle to
make deliberately, not one to accept on your behalf while building this. WiX v5 remains under the
original open license with no such prompt, and has everything this installer needs.

## Configuration file

`%ProgramData%\TapRunner\config.json` (machine-wide; created on first run). Fields are listed below.

The file is shared by every Windows user on the station, but by default Windows only lets the user
who created a file in `%ProgramData%` change it - so anyone else couldn't save settings (TapRunner
saves on loading a plan, on Run and on closing, so this broke more than Settings) or write the
default logs. From 1.3.9 on, TapRunner gives the Users group Modify rights on
`%ProgramData%\TapRunner`, inherited by everything in it, each time it starts if they aren't there
yet. Only the folder's owner (whoever ran TapRunner first on the station) or an admin may change
those rights, so on a station already in use, have that person start 1.3.9 once - or run this from
an admin command prompt:
`icacls "%ProgramData%\TapRunner" /grant *S-1-5-32-545:(OI)(CI)M /T`.
Note this means any user on the station can change what TapRunner runs (e.g. `TapExecutablePath`,
`ResultsViewerPath`), which is the point of a shared station config but worth knowing on a
machine shared with people you don't trust.

Fields:

- `LastTapPlanPath` - auto-updated; reopened and its parameters reloaded on startup if the file still exists.
- `WorkingDirectory`, `TapExecutablePath` - where/what to run.
- `OpenTapProfile` - which OpenTAP bench settings profile to run with, edited via **Settings →
  OpenTAP profile**. The dropdown lists every subdirectory of `<TapExecutablePath's folder>\Settings\Bench`
  (each one is a profile OpenTAP itself created) - it's also a plain editable text box, so a
  profile name can be typed in directly if it's not in the list (or doesn't exist yet). Blank (the
  default) means don't pass `--settings` at all, so OpenTAP uses its own default ("Default"). Shown
  in the main window next to Station as "Profile: &lt;name&gt;" when set. **Only applies to a
  headless run** - like external parameters, the `tui` and `gui` editor actions have no `--settings`
  option, so editing always uses whatever profile OpenTAP itself currently has selected.
- `EditPlan` - whether the main window's **Edit test plan** box was checked last time (remembered
  between runs, like the operator name). While it's checked the **Run** button reads **Edit** and
  opens the plan in the editor below instead of running it headless.
- `PlanEditor` - `"TUI"` (OpenTAP's text-based interface, `tap.exe tui`, the default) or `"GUI"`
  (the OpenTAP Editor, `tap.exe gui`), chosen under **Settings → Test plan editor**. The GUI editor
  opens without tap.exe's console window behind it. (Before 1.3.7 the box was "Edit with TUI",
  saved as `UseTui`; that old value isn't carried over, so the box starts unchecked once.)
- `StationName`, `OperatorName` - free text; OperatorName is also editable directly in the main window.
  StationName defaults to the Windows device name the first time TapRunner runs on a machine (i.e.
  there's no `config.json` yet - typically right after installing); after that, whatever's saved is
  what loads, so clearing it stays cleared rather than being silently re-filled.
- `LogFilePath` - where TapRunner's own session log is written, edited via **Settings → TapRunner log
  file**. Defaults to `%ProgramData%\TapRunner\TapRunner.log.txt`. Kept separate from OpenTAP's log.
  A config from an older version that pointed this at a file in OpenTAP's `SessionLogs` folder is
  moved back to the default on startup, and that old file becomes `OpenTapLogPath`. See "Logging" below.
- `OpenTapLogPath` - OpenTAP's live log, opened by the main window's **Open Log** button, edited via
  **Settings → OpenTAP log file**. Blank (the default) means `<tap.exe folder>\SessionLogs\Latest.txt`.
  TapRunner only reads this file.
- **Settings → SQLite results database** is not stored in `config.json`: it is read from and written
  to the SQLite result listener's `FilePath` in OpenTAP's own `<tap.exe folder>\Settings\Results.xml`,
  so the next run (from TapRunner or anywhere else) logs results there. Only that one value is
  changed, and only when it was edited; the previous file is kept as `Results.xml.bak`. The field
  is disabled with a note if `Results.xml` or a SQLite listener in it isn't found - add the listener
  in OpenTAP first. Close the OpenTAP Editor before changing it, or the Editor may save its own copy over it.
- `ResultsViewerPath` - the program the main window's **View Results** button runs, with the SQLite
  results database (from `Results.xml`, a bare name resolved to the tap.exe folder) as its first
  argument. Edited via **Settings → Test results viewer**; defaults to
  `C:\OpenTAP\TestRunViewer\TestRunViewerSqlite.exe`, and the installer sets it to Test Run Viewer
  when it finds it installed (see "Installing" above). The viewer must open a file given on its command
  line for this to land on the database rather than its own last-used one.
- `DefaultParameterValues` - name → value overrides, edited on the **Settings → Parameters** tab.
  A blank/missing entry falls back to the TapPlan's own default. These are only changed
  deliberately in Settings - a value typed into the dialog for one run is never silently saved
  as the new default. Use the same short name shown in the main window (e.g. `PowerOn`), not
  OpenTAP's full internal name (`Parameters \ PowerOn`) - see below. They're applied automatically
  right after a plan loads, and any time **Load Defaults** (top-right of the parameters list) is
  pressed - e.g. after changing them in Settings without reopening the plan. Only parameters that
  actually have a saved default are touched; anything typed into the parameter list afterward is
  never overwritten again on its own. Going the other direction, **Settings → Copy From Current
  Plan** takes a snapshot of every parameter (and its current value) shown in the main window right
  now and copies it into this list - a quick way to capture values you've dialed in for one plan
  as the new saved defaults, without retyping them. It only stages the change in the dialog; click
  **OK** to actually save it.
- `HiddenParameters`, `ShowHiddenParametersGreyedOut` - the **Hidden** column in the same Settings
  grid. A parameter ticked Hidden is kept out of the main window's parameter list (a blank default
  value is fine - it then just keeps the TapPlan's own). It's display-only: a hidden parameter is
  still passed to the test on Run with its saved default (or the plan's), and Load Defaults still
  fills it. Tick **"Show hidden parameters greyed out"** to keep them visible but dimmed - they stay
  editable, not read-only.
- `PowerOnPlanPath`, `PowerOffPlanPath` - the plans run by the small **Power On** / **Power Off**
  buttons beside Settings (defaults `PowerON.TapPlan` / `PowerOFF.TapPlan`). A bare name is looked
  for in the working directory, then next to tap.exe; a full path is used as-is. They always run
  headless regardless of the "Edit test plan" box, through the same status circles, runtime clock and
  logs as any run, with Settings' default parameter values overriding the plan's own. Parameters
  typed into the main window's list belong to the main plan and aren't used for them. The buttons
  are disabled while any run is in progress.
- `StatusColors` - per-status `{ Color, Flash }` (hex color + whether it flashes when fully lit),
  editable under **Settings → Status Colors**. Defaults: Ready = blue, Running = flashing green,
  Passed = green, Failed = orange, Error = red, Aborted = dark red.

## Logging

- **Open Log** (main window) opens OpenTAP's live log (`OpenTapLogPath`) in whatever your machine has
  associated with `.txt` files.
- **Settings → Open TapRunner Log** opens TapRunner's own log (`LogFilePath`). Every
  status-line message (Running/Stop requested/Aborted/Run finished/etc.) and every completed step
  gets one timestamped line, so it's a full running transcript of a session - it just keeps
  growing; nothing is trimmed or rotated.
- **Failed** opens a separate, scrollable TapRunner window (not an external editor) showing the
  failure log - a second file saved next to the main log as `<name>.Failures.txt`, containing only
  the steps that finished with a `Fail` or `Error` verdict. Each entry is a multi-line block
  (timestamp, verdict, step name, the step's limits, then every published result on its own line)
  rather than the single compact line shown in the app's own step history. The window opens scrolled
  to the most recent failure; **Refresh** re-reads the file for a run still in progress, and
  **Save As...** saves a copy of the whole failure log to a file you choose.
- The `Limits:` line comes from the step's settings in its **Limits** group, as OpenTAP records them
  with each step run (`TestStepRun.Parameters` - the same place the Failed-Only Result Logger reads
  them), so it doesn't matter what the properties are called in code (the LabJack steps' `MinLimit`
  and the ReadMeasurement steps' `MinimumValue` are both "Minimum Value" there). "Minimum Value" /
  "Maximum Value" become `Min=` / `Max=`, any other setting in that group is listed as `Name=Value`,
  and `(limit check off)` is added when its "Check Limits" setting is false. Steps without a Limits
  group - e.g. group steps like `Check VREFs` - just have no limits line. For example:

  ```
  [2026-10-28 11:21:32] FAIL  Read QCA Voltage ON
  ----------------------------------------------------------------------
  Limits: Min=3.2, Max=3.4
  Read Measurement: Measurement=AIN_V_3V3QCA
  Value=1.99707
  ```

  Needs the 1.3.5 plugin package (or later) installed in OpenTAP; an older plugin sends no limits.
  (The 1.3.4 plugin read them from the plan's XML instead; it never got installed on the station -
  see the installer notes above - and was replaced by this.)
- An `Error` step's entry also carries the error message the step threw (e.g. `Error: Simulated
  instrument error`), which is usually all an errored step has to report - it's shown in the step
  history line too. An Error that no step owns - typically a resource (instrument/DUT) failing to
  open before any step runs, a failed licence check, or tap.exe exiting without reporting a
  result - gets a `(test plan)` entry instead (also shown as a line in the history box), so every
  Error run leaves something in the failure log. That entry carries whatever OpenTAP itself logged
  at Error level during the run - e.g. `License KS8000A or KS8400A ... could not be checked out` -
  read from that tap.exe process's session log in `<tap.exe folder>\SessionLogs`, matched by the
  start time in the log's file name (so an Editor open at the same time isn't mistaken for it), and
  also put in the status line. If none is found the entry says so. (The step error message needs
  the 1.3.0 plugin package; reinstall it via the MSI or `tap package install ... --overwrite`.)
- A run in which no step set a verdict (OpenTAP's `NotSet` - e.g. a plan of only Delay, Log Output
  and Repeat steps, which exits with code 0) isn't an Error: it ends with "Run finished: Verdict not
  set.", no verdict circle lit and nothing in the failure log. This needs the 1.3.6 plugin package or
  later; older plugins report such a run as Error, which shows up as a `(test plan)` entry saying
  "The run ended with an Error verdict, but no step reported one."
- Each run's first failure (if any) is preceded by a header block with the TapPlan's file name and
  when the run started, so it's always clear which run a given block of failures belongs to - this
  matters most when the failure log is kept across runs (see below), but is written the same way
  either way.
- By default the failure log just keeps accumulating across runs, never capped or trimmed.
  **Settings → "Clear the failure log at the start of each run"** switches that: check it and the
  file is wiped at the start of every run, so it only ever holds the current run's failures. The
  main session log is unaffected either way - it always just keeps growing.
- Both logs are best-effort: a failure to write to either (locked file, missing permissions, full
  disk) is silently ignored rather than interrupting the actual test run.

## Assumptions / known limitations (please confirm these are what you want)

- **Serial number field**: any parameter whose (displayed, see below) name contains "serial"
  (case-insensitive) gets keyboard focus - with its current value fully selected - when a plan
  loads, so the operator can scan/type over it immediately. If a default is saved for it under
  Settings, it's prefilled like any other parameter (fully selected, so a scan still overwrites it
  in one motion); otherwise it comes from the TapPlan itself, same as everything else.
- **Redundant "Parameters \ " prefix stripped from display only.** Every external parameter in
  your plans lives under one "Parameters" group, so that prefix is shown nowhere in the UI or in
  Settings - just the meaningful part (e.g. `PowerOn`, or `Input \ Value` for a nested one). OpenTAP
  still needs the real, full name to run the plan (`-e Parameters \ PowerOn=0`), so that full name
  is kept internally and used automatically - you never have to type it. If the same external
  parameter name is ever attached to more than one step (a merged parameter), only the first one
  found in the file is used.
- **Parameter editors are plain text boxes.** Reading parameters straight from the plan XML (your
  original choice, vs. embedding OpenTap.dll) gives names and default values as text but not their
  real type, so there's no dropdown for enum/`AvailableValues` parameters or a checkbox for
  booleans - just a text box, same as you'd type after `-e Name=`.
- **Editing has no parameter or profile pass-through.** OpenTAP's `tap.exe tui` and `tap.exe gui`
  CLI actions don't accept `-e` overrides or `--settings`, so neither the parameter values entered in
  TapRunner's dialog nor the selected OpenTAP profile are carried into the editor - the operator sets/
  reviews parameters inside the TUI or Editor itself, and it runs with whatever profile OpenTAP
  already has selected there. Live status circles still work there.
- **Live vs. final Fail/Error**: mid-run, a step's Fail/Error flashes its circle until a parent
  step clears it (then dim) or takes it on as its own Fail/Error (still flashing). Only the circle
  matching the plan's *final* verdict goes fully lit. The plugin works this out from the step tree
  (`LIVE|…` messages); an older plugin that still sends `STATUS|STEP_FAIL_PENDING` just gets the
  old half-lit circle, so update the plugin in OpenTAP to get the new behavior.
- **Failure log detail comes from the same compact summary shown in the app**, just reformatted -
  one result per line instead of comma-joined - rather than a richer wire message from the plugin.
  It's not literally everything OpenTAP knows about the step, but it's already as complete as what
  TapRunner receives over the pipe.
- **No status received when a run ends** (plugin not enabled/connected, a licensing error, a
  crash): the app never guesses Pass/Fail, but it does light the **Error** circle (and always turns
  Running off) with a message explaining why, rather than quietly returning to Ready - a real
  failure should never look like nothing happened. Closing the TUI or GUI editor without running
  the plan in it is different: that's a normal end to an edit session, so it just shows "Editor
  closed." (plus the exit code if it wasn't 0) with no Error circle and no failure log entry.
- Config file lives under `%ProgramData%` (shared by all operators on this station), not next to
  the .exe or under a per-user profile - easy to change if you'd rather have it per-user. Every
  user on the station can change it (see "Configuration file").

## Not yet done

- The installer is unsigned - Windows SmartScreen/UAC will show an "Unknown publisher" warning.
  Code-signing would need a New Eagle code-signing certificate, which isn't something to set up
  without asking.
- No auto-update - each machine needs `TapRunnerSetup.msi` re-run to pick up a new version (the
  `MajorUpgrade` element in `Package.wxs` handles clean upgrades/downgrade-blocking when you do).
- Enabling "TapRunner Status" under Settings → Results in OpenTAP is still a manual, one-time step
  per machine (see above) - it's a bench-settings choice, not a file the installer can drop in place.
