# Designated Driver: Getting started

Designated Driver is a Windows desktop tool that sets up GitHub repositories for a personal account to one convention, keeps them to it, and walks the day-to-day workflow: issue, branch, commit, pull request, merge, tidy up.  It runs `git` and `gh` and nothing else, and shows every command it runs.

`Docs\Designated Driver TDD.md` is the design.  This guide is the first hour.

## 1. What you need

- Windows 10 or 11 and the .NET 10 desktop runtime.  The release zip holds a single `DesignatedDriver.exe` that needs no installing.
- Git and the GitHub CLI:

```powershell
winget install Git.Git GitHub.cli
```

- A GitHub account.  Everything the tool does works on the Free plan; public repositories get a few features more (rulesets, code owner review, CodeQL), and the tool uses them where they exist.

## 2. Sign in once

Sign in to GitHub through the CLI, choosing GitHub.com and "Login with a web browser":

```powershell
gh auth login
```

The tool needs the `repo`, `workflow` and `project` scopes.  The Status screen lists them and shows the command for any that is missing.  Two more are optional:

- `user`, so Status can read the account's plan name.  Without it Status works out what the plan allows from the repository itself.  Actions minutes don't need it: Status links to GitHub's billing page for them, or, on a public repository, where Actions minutes are free, says so.
- `delete_repo`, only if you want to delete throwaway repositories from the command line.

```powershell
gh auth refresh -h github.com -s user
```

### Clones and pushes: HTTPS or SSH

The tool clones and pushes with git itself, over HTTPS or SSH, and never lets gh pick.  The default follows gh's own setting for github.com.  With SSH, the host can be an alias from `~\.ssh\config` such as `github-paulfilkin`, which is how a machine with more than one GitHub account keeps a key per account; the wizard suggests the alias whose name or key file names your login.  The choice is remembered for the next repository.

## 3. Your first repository

Start the tool.  The first screen is **Repositories**.  You can add a clone you already have, scan any folder or repository to see what setting it up would involve, or press **Set up a repository**.  The set-up works on a new repository or one that already exists.

To work on a repository that is already on GitHub without changing it, press **Clone a repository**, give its owner/name and a parent folder, and press **Clone**.  Only `git clone` and reads from GitHub run.  The clone is added to the list as the current repository, with the default branch from GitHub and, if it was set up to the convention, the self-test command and required check from its manifest.  Settings then opens for it.  After a scan by name, Scan's **Keep it as it is** or **Clone it** opens the same card.  When a clone of it already sits beside the clones in the list, Scan says where instead and offers **Scan the clone**.

A repository without a manifest keeps its own settings in its entry in the tool's settings, its profile.  When you clone one, add one with **Add a clone**, or add a scanned clone from Scan, Settings reads what it already uses from GitHub and fills the boxes: the default branch, the required check from its ruleset or branch protection, its linked board and that board's columns for ready to pick up, in progress and in review, and the self-test command from its CI workflow.  Check them and press Save; nothing is kept until you do, and nothing is written to the repository or to GitHub.  **Read from GitHub** reads again later: an empty box is filled, and a value of yours that differs from GitHub's is replaced only if you say so.  **Priority labels, highest first**, one per line, sets the order Start work lists issues in; GitHub can't say which label ranks higher, so you type them.  **Label for open questions**, such as `needs decision`, adds the issues with that label to Triage's list.  **Decision wording**, such as `Decided`, turns on Triage's Record decision, and **Ready needs a priority** makes Make ready refuse an issue without one of the priority labels.

A repository with rules of its own, such as an organisation's repository with its own ruleset, labels and board automations, can be left as it is: tick **Keeps its own conventions** in its Settings, or press **Keep it as it is** after scanning it, which ticks it for you.  Scan recommends Keep it as it is for such a repository.  Once it is ticked, Repositories tags it **Own conventions**, Scan says so instead of offering to apply the convention and heads its list of changes "What the convention would change", Set up a repository and `--setup` refuse it, and Check and `--check` say so instead of listing drift.  The workflow screens use its own settings, its board included, and Review doesn't offer merge with bypass there.  Clear the box to convert it later, on purpose.

**Offer merge with bypass on Review**, in a repository's Settings, decides whether Review offers to merge past the repository's rules with your admin rights.  Until you change it, it is off for a repository that keeps its own conventions and on for the rest.  Once you tick or clear it, that choice stays, whatever happens to **Keeps its own conventions** later.  It is greyed out, with the reason, when GitHub reports your role on the repository as anything below admin.

What you can do follows your role on the repository, as GitHub reports it.  Review, with approve, request changes and merge, needs write access; merge with bypass and **Set board token** on Status need admin.  Anything your role can't do is hidden or greyed out, with a line saying why.  When your role can't be read, nothing is greyed out, the screen says so, and GitHub refuses what your role doesn't allow.  Your role is read again for each repository when you load it, and the header names it once it is known.  A fork you own is your own repository, so you have everything there.

The wizard has three pages:

1. **Where.**  A new repository, an existing folder on this machine, or an existing repository on GitHub.  Owner, name, description, visibility, the folder, the language (detected from an existing folder), the project to build, and the self-test command if the project has one.  An existing folder or repository is scanned here when you press Next; a blocker stops you, warnings are shown.  A repository that is already on GitHub keeps its visibility: the wizard shows it and you can't change it, since set-up never changes an existing repository's visibility.  Opened from Scan's **Apply the convention**, the page arrives filled in from the scan: owner, name, description, visibility, language and project.  For .NET, the test command in the guides and `ci.yml` suits the test runner your `global.json` selects, the Microsoft Testing Platform included.  **PHP / WordPress** is chosen for a folder with a WordPress plugin header, a theme's `style.css`, a WordPress `composer.json` or a `.wp-env.json`, at the root or up to two folders down.  It fills a build command that lints every PHP file, a test command when `composer.json` has a `test` script, and **Plugin or theme folder**: the folder that holds the plugin, relative to the repository root, or `.` when the plugin is at the root.  CI sets up the PHP version the plugin asks for, in `composer.json` or its `Requires PHP:` header, and installs Composer's packages.
2. **Options.**  Review required, Discussions, the release workflow for .NET projects, CodeQL on public repositories, the pull request checklist, the files CI's check for committed keys and data should allow, the changes that don't need a build, and the board token (section 5).  The check fails on any tracked key, certificate, `.env` or data file; a file the repository tracks on purpose, such as a strong-name key that must stay the same, is named by its exact path, one per line, and every other match still fails.  To add one to a repository already set up, run Set up a repository on it again: the box starts with what it allows now, and the change arrives through the set-up pull request.  **Changes that don't need a build** lists patterns, one per line, starting with `Docs/**`, `*.md`, `LICENSE`, `.github/ISSUE_TEMPLATE/**` and `.github/pull_request_template.md`: a pull request or push that changes only files inside them passes the required check without building or testing, and on a public repository such a pull request doesn't start CodeQL.  `*` matches within a folder and `**` across folders, so `*.md` is the Markdown at the root.  Empty the box to build every change; the workflows can't be listed.  When one of the repository's .NET project files uses a file inside the list, the wizard asks before going on, since a change to that file would skip a build that needs it.  It is changed the same way as the files the check allows.  The release workflow starts unticked, with the reason under it, when the repository already publishes releases another way.  A workflow of the repository's own that builds pull requests beside the convention's `ci.yml` is listed with a box to remove it in the set-up pull request, unticked.  For PHP / WordPress, CodeQL isn't offered, since it has no analyser for PHP, and two boxes are added.  **Plugin Check on release** makes CI build the copy of the plugin that would ship, in `Releases/<slug>`, fail if anything from development would ship in it, and run Plugin Check's general, security and performance checks on it.  The copy leaves out what the plugin folder's `.distignore` lists; set-up writes one when the folder has none, and you can add to it.  The slug is the plugin folder's name, or the repository's when the plugin is at the root.  **WordPress.org directory**, under it, adds the plugin directory's rules, a check that the plugin header and `readme.txt` agree (version and stable tag, requirements, licence, text domain), and four items to the pull request checklist for what only a person can judge.  Both are greyed for a theme, and Plugin Check needs the plugin folder named on the first page.  Plugin Check starts WordPress in Docker, which adds a few minutes to each build.
3. **Plan.**  The plan as a checklist.  Nothing has changed until you press Start.  Press Start and watch it tick: the repository, its settings, labels, board, the convention files, hooks, Dependabot, and on public repositories push protection and the ruleset.  Every command appears in the activity panel.  If a step fails, fix the cause and press Retry; steps already done are not repeated.  Once set-up has finished, Back is off: press **Start over** to set up another repository.  Start over empties the boxes that belong to one repository (description, language, project, commands, plugin folder, self-test, the files the check allows, the changes that don't need a build) and keeps the owner, the parent folder and the protocol.  Only the chosen language's answers are kept: the project to build for .NET, the build and test commands for the others, and the plugin folder and Plugin Check boxes for PHP / WordPress.

A repository with history gets its convention files through an issue and a pull request, the convention's own rule applied to itself.  Merge that pull request from **Review**, then **Tidy up**.

What the repository already has is kept.  Its own issue forms stay, and the convention's are not added beside them.  GitHub's `enhancement` and `documentation` labels are renamed `feature` and `docs`, so the issues they label keep them.  A CONTRIBUTING.md of its own stays, with the convention's section on how a change gets in added at the end if it hasn't one.  A name that now leads to a renamed or transferred repository stops the set-up before anything changes.

Dependabot looks for weekly updates in the folders `dependabot.yml` names.  For .NET, that is the root when a solution file is there, and Dependabot follows the solution to its projects: a project the solution leaves out gets no updates, so add it to the solution if it uses packages.  With no solution at the root, each project's folder is named.

## 4. The screens

| Screen | What it does |
|---|---|
| Repositories | The repositories the tool knows; filter by text or by your GitHub stars; add, clone as it is, switch, scan, check, remove |
| Scan | A read-only look at any folder or repository against the convention, ending with the next step and a line beside each button saying what it does.  A convertible repository offers a choice: **Apply the convention**, or **Keep it as it is**, which adds the clone, clones it, or marks its entry, as keeping its own conventions.  For a repository an organisation owns, or one whose own rules already cover the convention's ruleset, **Keep it as it is** comes first and is recommended, with the reason; Apply the convention is still offered.  Otherwise **Add to Repositories** or **Clone it** takes it on, **Open Check** follows a set-up repository, or the blockers are fixed first |
| Set up a repository | The wizard, for a new repository or an existing one |
| Status | Prerequisites, the repository, what the plan allows, the branch, open pull requests (yours first, each noting the files another open pull request, or your branch before it has one, also changes) and issues, Dependabot alerts, a link to Actions usage on GitHub, and two board actions.  **Open on GitHub** and **Open the board** open the repository and its board on GitHub |
| Check | What has drifted from the convention, in up to three sections; tick and Apply.  **To put right** starts ticked.  **Your choice** starts unticked, since what is in it may be different on purpose: the files a project often changes for itself (`CONTRIBUTING.md`, `Docs\Working with Git.md`, the pull request template, the issue forms, `ci.yml` and `release.yml`), a missing issue form, and the columns a board in use lacks.  Ticking a file there replaces it with the convention's text, so open **Show difference** first.  **For information** lists what Check can't change, some of which you can do by hand.  **Tick all to put right** leaves Your choice as it is |
| Triage | The issues waiting on a decision: those in the board's backlog column, those with the repository's label for open questions when its Settings name one, and those that mention you, each with why it is listed and its latest comment, most recent first.  **Only those waiting on me** narrows it to the issues whose last comment is by someone else.  Typing in **Filter** narrows it, as you type, to the issues whose number, title or labels contain every word typed; it works with the tick, and a line says how many of how many are shown.  Pick one to read it and its comments, and reply to it.  With triage access or above, **Record decision** posts the decisions, numbered, under the repository's decision wording with the names and date, and removes the open-questions label; **Make ready** sets a priority label and moves the card to the ready column.  Make ready refuses while the open-questions label is on, or without a priority where the repository's Settings need one.  **Open the board** opens the repository's board on GitHub |
| Start work | Write a new issue with the fields of the repository's own issue forms on GitHub (the built-in Bug, Feature, Chore and Docs when it has none), or pick one from the board's Todo column (or the profile's ready column), listed by the repository's priority labels when its Settings name them, and read it and its comments in the card under the list, assign it to yourself, move its card to In Progress, make the branch.  **Open the board** opens the repository's board on GitHub |
| Save and share | Commit with the message checks, push |
| Submit | Update the branch from main if it is behind, open the pull request from the template with its `Closes #n` line filled in, move the issue's card to the profile's In review column, or to the board's In review when the profile names none, watch the check, with a banner naming the checks still running |
| Review | Approve, request changes, merge; needs write access, and merge with bypass needs admin.  Each asks first in a window that names the repository in large type; a merge also needs the repository's name typed, unless its Settings turn that off.  Merge with bypass is offered only where the repository's Settings allow it.  A merge re-reads the pull request first and stops if main has moved under it.  On someone else's pull request that is behind main or in conflict with it, **Ask the author to update** posts a comment asking them to merge main in; on your own in conflict, the why line says how to resolve it and links to Fix a problem, or to Tidy up to switch to its branch.  Update the branch from main asks first and says what pushing to their branch costs under its rules, such as not being able to approve it afterwards.  Picking another pull request while one loads shows the newest.  While its checks run, a banner names them with a moving progress bar, merge and merge with bypass wait, and Review looks again every 20 seconds until they finish.  Where the branch's rules require checks that GitHub hasn't started yet, the banner says so and merge with bypass waits for up to 10 minutes.  Each pull request names the other open ones that change the same files.  On a pull request with changes requested, **Since changes were requested** lists the commits pushed after the review, merges of main marked as such, and the comments posted after it, each with its author and time, or says the author hasn't pushed or replied; each commit opens on GitHub, and a link opens the changes since the review.  After a merge, a line names your other open pull requests, those changing the same files first, and **Bring main into these branches** updates them as Tidy up does |
| Tidy up | Back to main, pull, bring main into your other open pull requests' branches that have fallen behind (merged in and pushed, never rebased; where both sides only added lines at the same place both are kept, main's first, and one with any other conflict is left as it was, with each file and what each side did there, and how to resolve it; the update stops, switching nothing, when the checkout has changes or a merge under way), switch to another local branch or fetch and check out the branch of one of your open pull requests that isn't in the clone, delete merged branches (one checked out in another worktree has that worktree removed first when nothing in it is changed or untracked) |
| Fix a problem | The common situations, each with its commands, and the board's workflows to set by hand.  On a conflict, a file where both sides only added lines at the same place offers **Keep both**, which puts main's lines first, then yours; while main is being merged in, each file says what main and your branch did there |

Nothing runs for a repository until you load it.  When the tool starts, or when you choose a repository in the header, a screen that needs a repository shows **Load owner/name** instead; press it and that screen loads, and from then on every screen of that repository loads as you open it, until you choose another.  Choosing another repository while a screen is loading stops the load, so you never wait for a repository you are leaving.  Repositories, Scan and Set up a repository need no repository and load as soon as you open them.

Once a repository is loaded, a red badge on **Triage**, **Save and share**, **Review** and **Tidy up** counts what needs attention there: issues waiting on triage, uncommitted files and unpushed commits, pull requests waiting for review (other people's, and your own when you're an admin), and branches to delete or bring up to date.  The counts are read in the background after Load, after any screen's **Refresh**, and when you come back to the window after five minutes or more away, without holding up anything you do; each screen also brings its own up to date when you open it.  An action that changes another screen's count reads that one count again when it ends: a merge on Review brings Tidy up's up to date, a new pull request on Submit brings Review's, and a move, a throw-away or an undo on Fix a problem brings Save and share's.  When a count goes up, a screen reader says so once, for example "Triage, 3 need attention".

Each workflow screen links to the step that follows, once its own is done.  **Save and share** links to Submit when everything on the branch is on GitHub.  **Submit** links to Review when the checks have passed, if your role sees Review.  **Review** links to Tidy up after a merge.  **Tidy up** links to Start work when you are on main, it is up to date, and there is nothing to delete or update.  **Fix a problem** links to Save and share after it moves work off main, and after **Finish the merge** to Submit when Submit's update from main started that merge, otherwise to Save and share.

Once loaded, every screen loads what GitHub says now each time you open it.  You can move to another screen while one is loading: the loading screen stops, the new one loads at once, and the activity panel says which screen was stopped.  The one you left loads again when you come back.  Something you started yourself, such as a merge or a push, is never stopped this way, by moving to another screen or by choosing another repository; the new screen loads, or the header lets you choose, when it finishes.

GitHub limits how much an account can ask of it.  When it refuses a request for its hourly limit, the tool says so and when the limit resets; reading the board is what uses most of it.  When it refuses one for too many in a short time, wait a few minutes and try again.  The activity panel still shows the command and GitHub's own words.

## 5. The board

Each repository gets its own project board, linked to it, with five columns: Backlog, Todo, In Progress, In review and Done.  Todo, In Progress and Done are GitHub's own.  Set-up adds Backlog and In review beside them and leaves GitHub's as they are, so its built-in automations go on doing the moving: a linked pull request moves an issue to In Progress, a merge or a close moves it to Done.  Only issues go on the board; a pull request shows on its issue's card.

Set the board's workflows by hand, once per board, since GitHub's API can't.  **Set up the board's workflows** on Fix a problem gives the steps in order, with a link to the board's Workflows page:

1. Set **Item added to project** to Issues only and Status: Backlog, and turn it on.
2. Turn on **Auto-add to project** with the filter `is:issue is:open`.

A board the repository already used before set-up keeps the columns it has.  Where it lacks Backlog or In review, Scan and Check offer to add them, as do the wizard's options, unticked: tick **Add Backlog and In review to board N** and they are added, with the columns it has keeping their names and order.  A board with both Ready and Todo gets no Backlog, since Todo is its backlog.  To add the two columns yourself on GitHub instead, `Docs\Adding Backlog and In review by hand.md` gives every step.

A new issue then waits in Backlog until someone has read it and moves it to Todo.  New issue on Start work puts the issues it creates in Backlog itself, and Submit moves an issue's card to In review when its pull request opens.  Both use the columns by name when the repository's Settings leave the column boxes empty, so columns added by hand need no typing; on a board without one, nothing moves and nothing is said.

A repository that keeps its own board, with columns such as Ready, In progress and In review, works through its profile (section 3): New issue puts a new issue in its backlog column, Start work lists the issues in its ready column and moves a card to its in-progress column, and Submit moves the card to its in-review column when the pull request opens.  Column names are matched without regard to case.  Status says when a column the profile names isn't on the board.

Something has to put new issues on the board, or the board only shows what the tool creates.  Status's Automation card says what does, under **Adding to the board**, and shows it as a problem when nothing does.  There are two ways:

- **Auto-add** (recommended).  The board's own Auto-add to project workflow needs no token.  Choose **Turn on Auto-add** on Status, or open the board's Workflows page on GitHub, select Auto-add to project, set the filter to `is:issue is:open`, and turn it on.  GitHub doesn't let the tool turn it on for you.
- **A board token**.  The `board.yml` workflow adds new issues with a classic personal access token with the `repo` and `project` scopes, because the workflow's own token cannot reach a user-owned project.  The wizard and Status's **Set board token** store it as the `PROJECT_TOKEN` secret; it is never written anywhere else.  Without it the workflow adds nothing and warns on the run.

Scan and Check say when neither is in place.  Either way, the tool adds the issues it creates itself, and **Add missing issues** on Status adds any that were missed.

## 6. From a terminal

Three switches print what the screens show, with every command echoed:

```powershell
DesignatedDriver.exe --scan <folder or owner/name>
```

```powershell
DesignatedDriver.exe --setup <answers.json>
```

```powershell
DesignatedDriver.exe --check <folder> [--apply [--all]]
```

The answers file for `--setup` is a `SetupAnswers` object in camelCase; the board token, if wanted, comes from the `DESIGNATED_DRIVER_BOARD_TOKEN` environment variable (`REPO_STARTER_BOARD_TOKEN`, its name before the rename, is read when it is not set).  `--self-test` runs the built-in checks and prints PASS or FAIL per check.

## 7. Where things live

- Settings: `%AppData%\DesignatedDriver\settings.json`, the repositories the tool knows and the clone protocol.  No token is ever stored there.  On first start, settings from `%AppData%\RepoStarter`, where the tool kept them before it was renamed, are copied across; the old folder is left as it is.
- The convention manifest: `.github\designated-driver.json` in each repository, so a second machine needs no settings beyond the folder.  A repository set up before the rename has `.github\repo-starter.json`; it is read until Check renames it.
- The hooks: `.githooks\` in each repository, pointed to by `core.hooksPath` on every clone the tool sets up.  To push to `main` once on purpose, set `DESIGNATED_DRIVER_ALLOW_MAIN=1` for that one command (`REPO_STARTER_ALLOW_MAIN` still works).
