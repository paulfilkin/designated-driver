# Designated Driver - project instructions

Designated Driver is a Windows desktop tool (WPF, .NET 10) that sets up GitHub repositories for a personal account to one convention, checks them against it, and walks the day-to-day Git workflow: Triage, Start work, Save and share, Submit, Review and Tidy up.  It works through `git` and the GitHub CLI `gh`, keeps its own settings in `%AppData%\DesignatedDriver\settings.json`, and writes the convention's files, including the manifest `.github\designated-driver.json`, into the repositories it sets up.

Read `Docs/Designated Driver TDD.md` before changing anything structural.  Section 12 records where the build differs from the design (12.2) and every release (12.3).  `CONTRIBUTING.md` holds the rules for everyone on this repository.  A `CLAUDE.local.md` beside this file, where there is one, adds instructions for this computer.

## Constraints

- No NuGet packages.  Ask before adding one.
- Every Git and GitHub call goes through `git` or `gh`, run by `Services\CommandRunner`.  The app keeps no token: the board token goes to `gh secret set` on standard input and nowhere else.
- Windows only.
- The repository is public.  No local paths, user names, keys or real data in code, samples, tests or pictures; samples use made-up repositories such as `example-org/example-app`.

## Repository layout

```
DesignatedDriver/
├─ DesignatedDriver/                  the application
│  ├─ App.xaml.cs                     start-up, the error mode, the command-line switches
│  ├─ App.Setup.cs  App.Check.cs      --setup and --check
│  ├─ MainWindow.xaml                 navigation and badges, the busy strip, the activity panel; IShell
│  ├─ Settings.cs                     the tool's settings and each repository's profile
│  ├─ Screens/                        one screen per navigation item, each a ScreenBase
│  ├─ Windows/                        Settings, About, token, confirm and text windows
│  ├─ Core/                           the rules and texts, mostly pure, which the self-test covers
│  ├─ Services/                       CommandRunner, GitService, GitHubService, ScanService, SetupService, CheckService, Workspace
│  ├─ Models/                         what git and gh return
│  ├─ Helpers/                        UI helpers, accessibility, IShell
│  ├─ Convention/v1/                  the convention's files, embedded; a leading dot is written as _ (_gitignore)
│  ├─ Resources/Strings.resx          every string the user sees; Strings.Designer.cs is generated from it
│  ├─ SelfTest/                       the --self-test checks, one SelfTestRunner.<Topic>.cs each, and their samples
│  └─ Tools/                          Update-Strings.ps1, New-Icon.ps1
├─ Docs/                              the TDD, Getting started, Working with Git, the board guide, README pictures
├─ .github/  .githooks/               the convention, applied to this repository
└─ Releases/                          untracked; published builds
```

## Build

- Build, as CI does: `dotnet build DesignatedDriver\DesignatedDriver.csproj -c Release -warnaserror`.  The project file treats warnings as errors too.
- Self-test: `dotnet run --project DesignatedDriver\DesignatedDriver.csproj -- --self-test`.  It prints one PASS or FAIL line per check and exits with the number of failures.  There is no separate test project.
- A running copy of the app locks the exe; build to another folder with `-o` and run the self-test from there.
- Switches: `--scan <folder or owner/name>`, `--setup <answers.json>` and `--check <folder> [--apply [--all]]`.  Their exit codes are in `App.xaml.cs`; 4 means GitHub's rate limit refused a call.  `--check` on a branch's folder says whether this repository is still in step with the convention.
- The version is `<Version>` in the project file.  `release.yml` builds the release exe with the tag's number.
- A release: a `docs` issue and pull request that set `<Version>` and add the row to TDD 12.3; after the merge, an annotated tag `vX.Y.Z` on the merge commit, pushed, starts `release.yml`, which attaches the zip to a GitHub release.

## Working rules for this project

- A string the user sees goes in `Resources\Strings.resx`.  Then run `DesignatedDriver\Tools\Update-Strings.ps1` to regenerate `Strings.Designer.cs`; the dotnet CLI doesn't.
- Accessible names and help texts come from the strings and never hold a `{0}` placeholder; the self-test checks every screen.
- A change from the design gets a paragraph at the end of TDD 12.2, naming the sections it touches.  A change the user sees also goes in `Docs\Getting started.md`.
- A change to a template in `Convention\v1\` makes Check report that file as changed in every repository already set up.  This repository's own copy is brought into line in the same pull request.
- Comments and self-test checks name the issue a rule came from, as "(issue 221)".
- New self-test checks go in a `SelfTestRunner.<Topic>.cs` partial and are added to the list in `SelfTestRunner.Run`.

## Things that will catch you out

- The self-test runs on the dispatcher thread: an await that doesn't complete at once deadlocks unless it is wrapped in `Task.Run`.  The stand-in runner, `RecordingRunner`, completes at once.
- A self-test check that reads a scan verdict needs a `git@github.com:` origin.  An SSH alias counts as GitHub only where `~\.ssh\config` defines it, and CI's runner has none.
- `ci.yml` must hold no `${{` expression; a self-test check fails on one.  The build-skip step reads the event from `GITHUB_EVENT_NAME` and `GITHUB_EVENT_PATH` for that reason.
- The `commit-msg` hook refuses a subject longer than 70 characters.
- `gh project item-list` costs about 100 GraphQL points; don't read the board again after a move.  GitHub's secondary limit can refuse project reads after a few heavy ones even with points left: wait a few minutes.
- Branches open side by side collide on the end of TDD 12.2, on `Strings.resx` and on the list in `SelfTestRunner.Run`.  Keep both TDD paragraphs, in merge order, and run `Update-Strings.ps1` again to settle `Strings.Designer.cs`.
