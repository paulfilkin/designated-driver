using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DesignatedDriver.Core;
using DesignatedDriver.Helpers;
using DesignatedDriver.Resources;
using DesignatedDriver.Screens;
using DesignatedDriver.Services;
using DesignatedDriver.Windows;

namespace DesignatedDriver;

public partial class MainWindow : Window, IShell
{
    private readonly Dictionary<Screen, ScreenBase> _screens = [];
    private readonly Dictionary<Screen, RadioButton> _navButtons = [];
    private readonly ActivityBuffer _activity = new();
    private readonly DispatcherTimer _busyTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly System.Diagnostics.Stopwatch _busySince = new();
    private int _flushQueued;
    private string _runningCommand = "";
    private CancellationTokenSource? _cts;
    private Screen _current = Screen.Repositories;
    private bool _firstShow = true;
    private bool _fillingPicker;

    public MainWindow(Workspace workspace)
    {
        Workspace = workspace;
        InitializeComponent();

        AccessibilityHelper.SetupLiveRegion(ActivityText);
        Workspace.Runner.Activity += OnActivity;
        _busyTimer.Tick += BusyTimer_Tick;
        Workspace.IdentityChanged += (_, _) => Dispatcher.BeginInvoke(RefreshIdentityDisplay);
        Workspace.SettingsChanged += (_, _) => Dispatcher.BeginInvoke(OnSettingsChanged);
        Workspace.StarredChanged += (_, _) => Dispatcher.BeginInvoke(FillRepositoryPicker);

        BuildNavigation();
        FillRepositoryPicker();
        SourceInitialized += MainWindow_SourceInitialized;
        Loaded += MainWindow_Loaded;
        Activated += MainWindow_Activated;
        Deactivated += MainWindow_Deactivated;
        Closing += (_, _) => { _heldReload.Drop(); _cts?.Cancel(); };
    }

    public Workspace Workspace { get; }
    public Window Window => this;
    public bool IsBusy => _cts is not null;
    public bool IsActionRunning => BusyRules.HoldsActions(_waitingKind ?? _runningKind);

    /// <summary>
    /// Places the window on the monitor under the mouse, wholly inside its work area. The startup location is
    /// Manual because WPF's CenterScreen does not check that the window fits, and on a small monitor it overhangs
    /// onto the next one. The handle exists here and the window is not yet shown, so there is no flicker.
    /// </summary>
    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var target = MonitorHelper.AreaUnderMouse();
        if (target is null) return;
        var placed = WindowPlacement.CentreAndFit(Width, Height, target.Value.WorkArea);
        // A monitor smaller than the minimum size still gets a window that fits.
        double minWidth = Math.Min(MinWidth, placed.Width);
        double minHeight = Math.Min(MinHeight, placed.Height);

        // The handle was created on whichever monitor Windows chose, and WPF converts Left, Top, Width and Height
        // with that monitor's DPI. The window is first given its final size and place in device pixels, expressed
        // in that monitor's units, so that after the move it lies wholly on the target and Windows switches its
        // DPI to the target's. The same values in the target's units then land exactly, whether or not the DPI
        // changed. The minimum size is lifted for the move, since the interim units can be smaller than it.
        double ratio = target.Value.Scale / MonitorHelper.ScaleOf(this);
        MinWidth = 0;
        MinHeight = 0;
        Width = placed.Width * ratio;
        Height = placed.Height * ratio;
        Left = placed.Left * ratio;
        Top = placed.Top * ratio;

        MinWidth = minWidth;
        MinHeight = minHeight;
        Width = placed.Width;
        Height = placed.Height;
        Left = placed.Left;
        Top = placed.Top;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_firstShow) return;
        _firstShow = false;

        if (Workspace.Settings.Repositories.Count == 0)
        {
            ShowInfo(Strings.Settings_FirstRun);
            Navigate(Screen.Repositories);
        }
        else
        {
            Navigate(Workspace.HasRepository ? Screen.Status : Screen.Repositories);
        }
        await Task.CompletedTask;
    }

    /// <summary>A repository was added, removed or switched: every screen reloads against the new one.</summary>
    private void OnSettingsChanged()
    {
        foreach (var s in _screens.Values) s.Invalidate();
        // Another repository, chosen but not loaded, shows no counts (issue 114).
        if (!Workspace.CurrentLoaded) ClearCounts();
        FillRepositoryPicker();
        if (ScreenCatalogue.NeedsRepository(_current) && !Workspace.HasRepository) Navigate(Screen.Repositories);
        else Navigate(_current);
    }

    // Repository switcher

    private void FillRepositoryPicker()
    {
        _fillingPicker = true;
        try
        {
            RepositoryPicker.Items.Clear();
            // By owner, then name, without regard to case (issue 104); the star doesn't change the order.
            foreach (var repo in RepositoryFilter.InOrder(Workspace.Settings.Repositories))
            {
                bool starred = Workspace.Starred is { } set && RepositoryFilter.IsStarred(repo, set);
                var item = new ComboBoxItem { Content = (starred ? "★ " : "") + repo.OwnerAndName, Tag = repo.OwnerAndName };
                AutomationProperties.SetName(item, repo.OwnerAndName);
                RepositoryPicker.Items.Add(item);
                if (repo.Matches(Workspace.Settings.Current)) RepositoryPicker.SelectedItem = item;
            }
            if (RepositoryPicker.Items.Count == 0)
            {
                var none = new ComboBoxItem { Content = Strings.Header_NoRepository, IsEnabled = false };
                RepositoryPicker.Items.Add(none);
                RepositoryPicker.SelectedItem = none;
            }
        }
        finally
        {
            _fillingPicker = false;
        }
    }

    private void RepositoryPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingPicker) return;
        if (RepositoryPicker.SelectedItem is not ComboBoxItem { Tag: string key }) return;
        // A running load or pick gives way to the switch, as leaving a screen stops it; an action the user started
        // is never stopped, so the switch waits for it (issue 103).
        if (!RepositoryLoad.SwitchGoesAhead(_runningKind)) { ShowInfo(Strings.Busy_TryAgain); FillRepositoryPicker(); return; }
        if (IsBusy && !_cts!.IsCancellationRequested)
        {
            if (_runningView is not null) Workspace.Runner.Note(string.Format(Strings.Activity_StoppedForSwitch, ScreenTitleOf(_runningView)));
            _heldReload.Drop();
            _stoppedForLeave = true;
            _cts.Cancel();
        }
        Workspace.SelectRepository(key);
    }

    // Navigation

    private void BuildNavigation()
    {
        NavPanel.Children.Clear();
        _navButtons.Clear();
        _badges.Clear();
        foreach (var screen in ScreenCatalogue.ScreensFor(Workspace.Role).Where(ScreenCatalogue.IsBuilt))
        {
            var button = new RadioButton
            {
                Content = NavContent(screen),
                Style = (Style)FindResource("NavButton"),
                GroupName = "Nav",
                Tag = screen,
                IsChecked = screen == _current,
            };
            AutomationProperties.SetName(button, ScreenCatalogue.Title(screen));
            button.Checked += (_, _) => Navigate(screen);
            NavPanel.Children.Add(button);
            _navButtons[screen] = button;
            ShowBadge(screen);
        }
    }

    // The counts on the navigation's badges (issue 114)

    private readonly Dictionary<Screen, int> _counts = [];
    private readonly Dictionary<Screen, (Border Badge, TextBlock Text)> _badges = [];
    /// <summary>A count pass is wanted: set by Load, cleared when a pass completes.</summary>
    private bool _countsDue;

    /// <summary>
    /// A navigation item's content: its title, which takes NavButton's colours and bold, and for a screen with a count a
    /// small round badge in the brand red, hidden until there is something to count.
    /// </summary>
    private object NavContent(Screen screen)
    {
        var title = ScreenCatalogue.Title(screen);
        if (!Attention.Screens.Contains(screen)) return title;
        var text = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var badge = new Border
        {
            Background = UiHelpers.Brush("DangerBrush"),
            CornerRadius = new CornerRadius(9),
            Height = 18,
            MinWidth = 18,
            Padding = new Thickness(5, 0, 5, 0),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Child = text,
        };
        _badges[screen] = (badge, text);
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(badge);
        return panel;
    }

    /// <summary>Puts a screen's count on its badge and in its accessible name; nought hides the badge.</summary>
    private void ShowBadge(Screen screen)
    {
        if (!_badges.TryGetValue(screen, out var badge) || !_navButtons.TryGetValue(screen, out var button)) return;
        var count = _counts.GetValueOrDefault(screen);
        badge.Text.Text = Attention.BadgeText(count);
        badge.Badge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(button, Attention.NavName(ScreenCatalogue.Title(screen), count));
    }

    /// <summary>A screen's count, from its own load or the count pass; ignored for a repository that isn't loaded.</summary>
    public void ShowCount(Screen screen, int count)
    {
        if (!Workspace.CurrentLoaded) return;
        _counts[screen] = count;
        ShowBadge(screen);
    }

    /// <summary>The screens whose one count an action asked to be read again; read when the action's work ends (issue 174).</summary>
    private readonly HashSet<Screen> _recountDue = [];

    /// <summary>
    /// An action changed another screen's count: that one count is read again once the running work ends. Nothing is
    /// asked for a repository that isn't loaded, or a screen the role doesn't see.
    /// </summary>
    public void RecountAfter(CountedAction action)
    {
        var screen = Attention.RecountsAfter(action);
        if (Workspace.CurrentLoaded && _navButtons.ContainsKey(screen)) _recountDue.Add(screen);
    }

    /// <summary>
    /// Reads each count asked for, in the background as the count pass runs, and says a rise once. It completes only
    /// for the repository it began with; stopped by other work, what is left stays due and is read after that work.
    /// </summary>
    private async Task RecountAsync(CancellationToken ct)
    {
        var repository = Workspace.Current.OwnerAndName;
        var counter = new AttentionCounter(Workspace);
        foreach (var screen in Attention.Screens.Where(_recountDue.Contains).ToList())
        {
            var count = await counter.CountOneAsync(screen, ct);
            if (!Workspace.CurrentLoaded || !Workspace.Current.OwnerAndName.Equals(repository, StringComparison.OrdinalIgnoreCase)) { _recountDue.Clear(); return; }
            _recountDue.Remove(screen);
            if (count is not { } now) continue;
            bool risen = _counts.TryGetValue(screen, out var was) && now > was;
            ShowCount(screen, now);
            if (risen) Announce(Attention.NavName(ScreenCatalogue.Title(screen), now));
        }
    }

    /// <summary>Clears every badge, for a repository that is chosen but not yet loaded.</summary>
    private void ClearCounts()
    {
        _counts.Clear();
        _countsDue = false;
        _recountDue.Clear();
        foreach (var screen in _badges.Keys.ToList()) ShowBadge(screen);
    }

    /// <summary>
    /// The count pass: every badge's count, read in the background. It completes only for the repository it began
    /// with; stopped by other work, it stays due and runs again after that work.
    /// </summary>
    private async Task CountAsync(CancellationToken ct)
    {
        var repository = Workspace.Current.OwnerAndName;
        _countPassRunning = true;
        try
        {
            var counts = await new AttentionCounter(Workspace).CountAsync(_navButtons.ContainsKey(Screen.Review), ct);
            if (!Workspace.CurrentLoaded || !Workspace.Current.OwnerAndName.Equals(repository, StringComparison.OrdinalIgnoreCase)) return;
            _countsDue = false;
            // The pass has read every count, the ones an action asked for among them (issue 174).
            _recountDue.Clear();
            var before = new Dictionary<Screen, int>(_counts);
            foreach (var (screen, count) in counts) ShowCount(screen, count);
            // A badge that went up is said once, so the change is noticed without looking (issue 126).
            var risen = Attention.Risen(before, counts).Where(_navButtons.ContainsKey).ToList();
            if (risen.Count > 0)
                Announce(string.Join(". ", risen.Select(s => Attention.NavName(ScreenCatalogue.Title(s), counts[s]))));
        }
        finally
        {
            _countPassRunning = false;
        }
    }

    private bool _countPassRunning;

    public void Navigate(Screen screen, int? pullRequest = null)
    {
        if (!ScreenCatalogue.IsBuilt(screen)) return;
        _current = screen;
        if (_navButtons.TryGetValue(screen, out var button) && button.IsChecked != true) button.IsChecked = true;

        if (!_screens.TryGetValue(screen, out var view))
        {
            view = screen switch
            {
                Screen.Repositories => new RepositoriesScreen(this),
                Screen.Scan => new ScanScreen(this),
                Screen.NewRepository => new NewRepositoryScreen(this),
                Screen.Status => new StatusScreen(this),
                Screen.Check => new CheckScreen(this),
                Screen.Triage => new TriageScreen(this),
                Screen.StartWork => new StartWorkScreen(this),
                Screen.SaveAndShare => new SaveShareScreen(this),
                Screen.Submit => new SubmitScreen(this),
                Screen.Review => new ReviewScreen(this),
                Screen.TidyUp => new TidyUpScreen(this),
                Screen.FixProblem => new FixProblemScreen(this),
                _ => throw new InvalidOperationException(screen.ToString()),
            };
            _screens[screen] = view;
        }
        if (pullRequest is not null && view is ReviewScreen review) review.SelectOnLoad(pullRequest.Value);

        // A repository that has been chosen but not loaded shows the Load card in place of the screen, and nothing
        // runs for it until the card's button is pressed (issue 103).
        if (RepositoryLoad.ShowsLoadCard(screen, Workspace.HasRepository, Workspace.CurrentLoaded))
        {
            var card = LoadCardFor(screen);
            if (!ReferenceEquals(ScreenHost.Content, card))
            {
                ScreenHost.Content = card;
                AutomationProperties.SetName(ScreenHost, ScreenCatalogue.Title(screen));
            }
            Dispatcher.BeginInvoke(() => _loadButton?.Focus(), DispatcherPriority.Input);
            return;
        }

        // Every arrival reloads the screen: pull requests, checks and reviews change while the tool is open.
        bool arriving = !ReferenceEquals(ScreenHost.Content, view);
        if (arriving)
        {
            ScreenHost.Content = view;
            AutomationProperties.SetName(ScreenHost, ScreenCatalogue.Title(screen));
        }
        bool canLoad = RepositoryLoad.MayLoad(screen, Workspace.HasRepository, Workspace.CurrentLoaded);
        if ((arriving || view.NeedsRefresh || pullRequest is not null) && canLoad)
            Reload(view);
    }

    // The Load card (issue 103)

    private StackPanel? _loadPage;
    private TextBlock? _loadScreenTitle;
    private TextBlock? _loadTitle;
    private Button? _loadButton;

    /// <summary>The screen's title and a card saying the repository isn't loaded, with the button that loads it.</summary>
    private StackPanel LoadCardFor(Screen screen)
    {
        if (_loadPage is null)
        {
            _loadScreenTitle = new TextBlock { Style = (Style)FindResource("PageTitle") };
            _loadTitle = new TextBlock { Style = (Style)FindResource("CardTitle"), TextWrapping = TextWrapping.Wrap };
            var text = new TextBlock { Text = Strings.LoadCard_Text, TextWrapping = TextWrapping.Wrap, Foreground = UiHelpers.Brush("TextSecondaryBrush"), Margin = new Thickness(0, 0, 0, 12) };
            _loadButton = new Button { Style = (Style)FindResource("ModernButton"), HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetHelpText(_loadButton, Strings.LoadCard_Help);
            _loadButton.Click += LoadRepository_Click;
            var card = new Border { Style = (Style)FindResource("CardStyle"), Child = new StackPanel { Children = { _loadTitle, text, _loadButton } } };
            _loadPage = new StackPanel { MaxWidth = 980, HorizontalAlignment = HorizontalAlignment.Left, Children = { _loadScreenTitle, card } };
        }
        var name = Workspace.Current.OwnerAndName.Length > 0 ? Workspace.Current.OwnerAndName : Workspace.Current.Folder;
        _loadScreenTitle!.Text = ScreenCatalogue.Title(screen);
        _loadTitle!.Text = string.Format(Strings.LoadCard_Title, name);
        _loadButton!.Content = string.Format(Strings.LoadCard_Button, name);
        AutomationProperties.SetName(_loadButton, (string)_loadButton.Content);
        return _loadPage;
    }

    /// <summary>
    /// Loads the current repository: from now on every screen of it loads on arrival, until another is chosen. The
    /// login and role are read first when they aren't known yet, or the role was read for another repository (issue
    /// 124), so the screen loaded first greys out what the role can't do.
    /// </summary>
    private async void LoadRepository_Click(object sender, RoutedEventArgs e)
    {
        Workspace.MarkLoaded();
        // The badges' counts are read once the screen has loaded (issue 114).
        _countsDue = true;
        Workspace.Runner.Note(string.Format(Strings.Activity_RepositoryLoaded, Workspace.Current.OwnerAndName));
        if (RepositoryLoad.ReadsRole(Workspace.IdentityKnown, Workspace.RoleReadFor, Workspace.Current.OwnerAndName))
            await RunAsync(Workspace.RefreshIdentityAsync, WorkKind.Reload, null);
        Navigate(_current);
    }

    /// <summary>
    /// Reloads a screen now, or holds the reload until the running work ends. A running reload of a screen the user
    /// has left is stopped, so the held one starts straight away; a user action is never stopped.
    /// </summary>
    private void Reload(ScreenBase view)
    {
        if (!IsBusy) { _ = RunAsync(view.RefreshAsync, WorkKind.Reload, view); return; }
        _heldReload.Hold(view, DateTime.UtcNow);
        // The badges' count pass gives way to a screen's load, and runs again after it (issue 114).
        if (_countPassRunning && !_cts!.IsCancellationRequested)
        {
            _stoppedForLeave = true;
            _cts.Cancel();
            return;
        }
        if (HeldReload.GivesWay(_runningKind is WorkKind.Reload or WorkKind.Pick, _runningView, view) && !_cts!.IsCancellationRequested)
        {
            Workspace.Runner.Note(string.Format(Strings.Activity_ReloadLeft, ScreenTitleOf(_runningView!)));
            _stoppedForLeave = true;
            _cts.Cancel();
        }
    }

    private string ScreenTitleOf(ScreenBase view)
        => _screens.FirstOrDefault(pair => ReferenceEquals(pair.Value, view)) is { Value: not null } found ? ScreenCatalogue.Title(found.Key) : "";

    /// <summary>Set up a particular repository: shows the wizard with that target chosen.</summary>
    public void NavigateToSetup(string? folder, string ownerAndName, ScanFacts? facts = null)
    {
        Navigate(Screen.NewRepository);
        if (_screens[Screen.NewRepository] is NewRepositoryScreen wizard) wizard.Prefill(folder, ownerAndName, facts);
    }

    public bool ShowDialog(Window dialog)
    {
        dialog.Owner = this;
        return Dialog(dialog.ShowDialog) == true;
    }

    /// <summary>Start work with its New issue card open, for changes that have no issue yet (issue 168).</summary>
    public void NavigateToNewIssue()
    {
        Navigate(Screen.StartWork);
        if (_screens.TryGetValue(Screen.StartWork, out var view) && view is StartWorkScreen startWork) startWork.OpenNewIssue();
    }

    /// <summary>Scan a particular repository: shows the Scan screen with that target chosen.</summary>
    public void NavigateToScan(string? folder, string ownerAndName)
    {
        Navigate(Screen.Scan);
        if (_screens[Screen.Scan] is ScanScreen scan) scan.ScanTarget(folder, ownerAndName);
    }

    /// <summary>Clone a particular repository as it is: shows Repositories with the clone card open for it.</summary>
    public void NavigateToClone(string ownerAndName, bool keepsOwnConventions = false)
    {
        Navigate(Screen.Repositories);
        if (_screens[Screen.Repositories] is RepositoriesScreen repositories) repositories.ShowClone(ownerAndName, keepsOwnConventions);
    }

    /// <summary>
    /// Back in front after a while away: reload the screen on show, unless work is already running. Coming back
    /// from one of the tool's own dialogs doesn't count: a confirmation closing would otherwise start a refresh
    /// before the confirmed action, and the action would be dropped as a click while busy. After five minutes or
    /// more in another application the badges' count pass runs too, after the reload or after the running work
    /// (issue 126).
    /// </summary>
    private void MainWindow_Activated(object? sender, EventArgs e)
    {
        bool fromOwnDialog = _deactivatedForOwnDialog || _dialogShownSinceActivation;
        _deactivatedForOwnDialog = false;
        _dialogShownSinceActivation = false;
        var away = _leftAt is { } left ? DateTime.UtcNow - left : TimeSpan.Zero;
        _leftAt = null;
        if (fromOwnDialog || _firstShow) return;
        if (Workspace.CurrentLoaded && Attention.RecountsOnReturn(away)) _countsDue = true;
        if (IsBusy) return;
        // A repository not yet loaded isn't loaded by coming back to the window either (issue 103).
        if (!RepositoryLoad.MayLoad(_current, Workspace.HasRepository, Workspace.CurrentLoaded)) return;
        if (ScreenHost.Content is ScreenBase view && view.ReloadsOnReturn && view.IsOlderThan(StaleAfter))
        {
            Workspace.Runner.Note(Strings.Activity_ReloadOnReturn);
            _ = RunAsync(view.RefreshAsync, WorkKind.Reload, view);
        }
        // No reload to follow: the count pass, when due, runs now.
        else if (_countsDue && Workspace.CurrentLoaded)
            _ = RunAsync(CountAsync, WorkKind.Reload, null);
    }

    /// <summary>
    /// Decided at the moment focus leaves, which is the reliable moment: a message box or an owned window of ours
    /// is open, or the window taking focus belongs to this process. Otherwise the user went to another application,
    /// and when is kept for coming back (issue 126).
    /// </summary>
    private void MainWindow_Deactivated(object? sender, EventArgs e)
    {
        _deactivatedForOwnDialog = _dialogDepth > 0 || OwnedWindows.Count > 0 || ForegroundWindowIsOurs();
        if (!_deactivatedForOwnDialog) _leftAt = DateTime.UtcNow;
    }

    /// <summary>When the window last went to another application; null once it is back.</summary>
    private DateTime? _leftAt;

    private static bool ForegroundWindowIsOurs()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        _ = GetWindowThreadProcessId(foreground, out var pid);
        return pid == Environment.ProcessId;
    }

    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(60);
    private int _dialogDepth;
    private bool _deactivatedForOwnDialog;
    private bool _dialogShownSinceActivation;
    /// <summary>What the running work is; null when nothing runs.</summary>
    private WorkKind? _runningKind;
    /// <summary>The screen the running reload or pick belongs to; null for a user action.</summary>
    private ScreenBase? _runningView;
    /// <summary>The running work was stopped because its screen was left, or for a newer pick; no "Cancelled" note.</summary>
    private bool _stoppedForLeave;
    /// <summary>What is waiting for the running work to stop, and the ticket that lets only the latest of those start.</summary>
    private WorkKind? _waitingKind;
    private int _ticket;
    private TaskCompletionSource _runningDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HeldReload<ScreenBase> _heldReload = new();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private void RefreshIdentityDisplay()
    {
        if (Workspace.IdentityKnown)
        {
            UserText.Text = Workspace.Login;
            RoleText.Text = Workspace.IsAdmin ? Strings.Role_Admin : Strings.Role_Contributor;
            // A role not read for this repository, as after choosing another, isn't named (issue 124).
            RoleText.Visibility = Workspace.Role == Role.Unknown ? Visibility.Collapsed : Visibility.Visible;
            UserChip.Visibility = Visibility.Visible;
        }
        else
        {
            UserChip.Visibility = Visibility.Collapsed;
        }
        var shown = _navButtons.Keys.ToHashSet();
        var wanted = ScreenCatalogue.ScreensFor(Workspace.Role).Where(ScreenCatalogue.IsBuilt).ToHashSet();
        if (!shown.SetEquals(wanted)) BuildNavigation();
    }

    // Busy work

    public Task RunAsync(Func<CancellationToken, Task> work) => RunAsync(work, WorkKind.Action, null);

    /// <summary>
    /// A screen's Refresh button: the screen reloads, then the badges' count pass runs in the background, as after
    /// Load (issue 126). Refused while an action runs, it stays due and runs after that action.
    /// </summary>
    public Task RunRefreshAsync(Func<CancellationToken, Task> work)
    {
        if (Workspace.CurrentLoaded) _countsDue = true;
        return RunAsync(work, WorkKind.Action, null);
    }

    public Task RunPickAsync(Func<CancellationToken, Task> work) => RunAsync(work, WorkKind.Pick, ScreenHost.Content as ScreenBase);

    /// <summary>
    /// Runs work with the busy strip shown, following <see cref="BusyRules"/>. A reload the tool started by itself, or
    /// a pick that only loads what was picked, gives way to a pick or a user action: it is cancelled and the new work
    /// runs, so a click is never lost to a load and the latest pick wins. A pick or an action while an action runs is
    /// not queued; the user is told. A screen reload asked for while busy is held by <see cref="Reload"/> and runs when
    /// the work ends, after anything waiting to start. A reload or pick names its screen, so leaving that screen can stop it.
    /// </summary>
    private async Task RunAsync(Func<CancellationToken, Task> work, WorkKind kind, ScreenBase? view)
    {
        if (_cts is not null)
        {
            // What runs next is what is waiting, if anything is; otherwise what is running now.
            switch (BusyRules.OnRequest(_waitingKind ?? _runningKind, kind))
            {
                case WorkStart.Drop:
                    return;
                case WorkStart.Refuse:
                    ShowInfo(Strings.Busy_TryAgain);
                    return;
                default:
                    int ticket = ++_ticket;
                    _waitingKind = kind;
                    // A newer pick replaces the one loading without a "Cancelled" line each time.
                    if (kind == WorkKind.Pick && _runningKind == WorkKind.Pick) _stoppedForLeave = true;
                    _cts.Cancel();
                    while (_cts is not null) await _runningDone.Task;
                    if (ticket != _ticket) return;
                    _waitingKind = null;
                    break;
            }
        }
        _cts = new CancellationTokenSource();
        _runningKind = kind;
        _runningView = kind == WorkKind.Action ? null : view;
        _stoppedForLeave = false;
        _runningDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _runningCommand = "";
        _busySince.Restart();
        BusyText.Text = Strings.Busy_Working;
        BusyStrip.Visibility = Visibility.Visible;
        _busyTimer.Start();
        Mouse.OverrideCursor = Cursors.AppStarting;
        try
        {
            await work(_cts.Token);
        }
        catch (OperationCanceledException)
        {
            if (!_stoppedForLeave) Workspace.Runner.Note(Strings.Activity_Cancelled);
        }
        catch (CommandFailedException ex) when (RateLimit.Kind(ex.Message) is var limit && limit != RateLimitKind.None)
        {
            await ShowRateLimitAsync(limit, kind, _cts.Token);
        }
        catch (CommandFailedException ex)
        {
            ShowError(string.Format(Strings.Error_CommandFailed, ex.Result.CommandLine, ex.Message));
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            _runningKind = null;
            _runningView = null;
            _runningDone.TrySetResult();
            _busyTimer.Stop();
            _busySince.Stop();
            Mouse.OverrideCursor = null;
            // Hidden keeps the strip's space, so the page doesn't move up under the pointer.
            BusyStrip.Visibility = Visibility.Hidden;
        }

        // A pick or action that cancelled this work starts next; the held reload then waits for it to end.
        if (_waitingKind is null && _heldReload.Take(ScreenHost.Content as ScreenBase, v => v.LastLoadBegan) is { } next)
            _ = RunAsync(next.RefreshAsync, WorkKind.Reload, next);
        // Then the badges' count pass, when one is due, as a background load that gives way to anything else; not
        // straight after a pass of its own, so a pass stopped with Cancel waits for the next work (issue 114).
        else if (_waitingKind is null && _cts is null && _countsDue && Workspace.CurrentLoaded && work != (Func<CancellationToken, Task>)CountAsync)
            _ = RunAsync(CountAsync, WorkKind.Reload, null);
        // Or the one count an action changed on another screen, read the same way; a pass that is due covers it,
        // and a read stopped by other work waits for the next work, as a stopped pass does (issue 174).
        else if (_waitingKind is null && _cts is null && _recountDue.Count > 0 && Workspace.CurrentLoaded
                 && work != (Func<CancellationToken, Task>)RecountAsync && work != (Func<CancellationToken, Task>)CountAsync)
            _ = RunAsync(RecountAsync, WorkKind.Reload, null);

        // The shown screen works its buttons out again, now that what held them may have ended (issue 141).
        (ScreenHost.Content as ScreenBase)?.WorkEnded();
    }

    /// <summary>Until when a reload or a pick refused by GitHub's rate limit again shows only a note (issue 146).</summary>
    private DateTime _rateLimitQuietUntil;

    /// <summary>
    /// GitHub's rate limit in plain words in place of the command and its text, which the activity panel keeps
    /// (issue 146). The hourly limit's reset time is read first, with what is left of the limit, since GitHub can
    /// refuse with the hourly text while its count shows some left (issue 153). A reload or a pick refused again
    /// before the quiet time is over gets a note in the activity panel only.
    /// </summary>
    private async Task ShowRateLimitAsync(RateLimitKind limit, WorkKind work, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (!RateLimit.ShowsMessage(work, now, _rateLimitQuietUntil))
        {
            Workspace.Runner.Note(Strings.RateLimit_Again);
            return;
        }
        RateLimitState state = default;
        if (limit != RateLimitKind.Secondary)
        {
            try { state = await Workspace.GitHub.RateLimitStateAsync(limit == RateLimitKind.HourlyGraphQl, ct); }
            catch (OperationCanceledException) { }
        }
        _rateLimitQuietUntil = RateLimit.QuietUntil(limit, now, state.ResetUtc, state.Remaining);
        // Its own title and the information icon: GitHub refused the request, nothing in the tool went wrong.
        var message = RateLimit.Message(limit, state.ResetUtc?.ToLocalTime(), state.Remaining);
        Dialog(() => MessageBox.Show(this, message, Strings.RateLimit_Title, MessageBoxButton.OK, MessageBoxImage.Information));
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    // Dialogs and links

    public bool Confirm(string message, string title)
        => Dialog(() => MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)) == MessageBoxResult.Yes;

    public void ShowError(string message) => Dialog(() => MessageBox.Show(this, message, Strings.Common_Error, MessageBoxButton.OK, MessageBoxImage.Error));

    public void ShowInfo(string message) => Dialog(() => MessageBox.Show(this, message, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information));

    /// <summary>Runs a modal dialog, counted so that losing focus to it isn't taken for leaving the application.</summary>
    public T Dialog<T>(Func<T> show)
    {
        _dialogDepth++;
        _dialogShownSinceActivation = true;
        try { return show(); }
        finally { _dialogDepth--; }
    }

    public void OpenUrl(string url)
    {
        Workspace.Runner.Note(string.Format(Strings.Activity_OpeningUrl, url));
        UiHelpers.OpenUrl(url);
    }

    public void Announce(string message)
    {
        Workspace.Runner.Note(message);
        AccessibilityHelper.Announce(ActivityText, message);
    }

    // Activity panel

    /// <summary>
    /// Called on whatever thread the command runner is on. The entry goes into the buffer and one flush is
    /// queued at background priority, behind input and rendering, so a burst of output lines reaches the panel
    /// as a single append and the window stays responsive while a command prints.
    /// </summary>
    private void OnActivity(object? sender, ActivityEntry entry)
    {
        _activity.Add(entry);
        if (entry.Kind == ActivityKind.Command) _runningCommand = ActivityBuffer.ShortCommand(entry.Text);
        if (Interlocked.Exchange(ref _flushQueued, 1) == 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, FlushActivity);
    }

    private void FlushActivity()
    {
        Interlocked.Exchange(ref _flushQueued, 0);
        var flush = _activity.Flush();
        if (flush.Trimmed) ActivityText.Text = flush.Whole;
        else if (flush.Added.Length > 0) ActivityText.AppendText(flush.Added);
        ActivityText.ScrollToEnd();
        UpdateBusyText();
    }

    private void CopyActivity_Click(object sender, RoutedEventArgs e) => UiHelpers.CopyToClipboard(ActivityText.Text);

    private void ClearActivity_Click(object sender, RoutedEventArgs e)
    {
        _activity.Clear();
        ActivityText.Clear();
    }

    // Busy strip

    /// <summary>The strip names the command that is running and how long the run has been going, once a second.</summary>
    private void UpdateBusyText()
    {
        if (_cts is null) return;
        var seconds = (int)_busySince.Elapsed.TotalSeconds;
        BusyText.Text = _runningCommand.Length == 0 ? Strings.Busy_Working : string.Format(Strings.Busy_Running, seconds, _runningCommand);
    }

    private void BusyTimer_Tick(object? sender, EventArgs e) => UpdateBusyText();

    // Header buttons

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Workspace.HasRepository && Workspace.Settings.CurrentRepository is null) { Navigate(Screen.Repositories); return; }
        EditRepository(Workspace.Current);
    }

    /// <summary>Opens the settings window for a known repository, or for a new one when null.</summary>
    public void EditRepository(RepositorySettings? repository, bool readFromGitHub = false)
    {
        var dialog = new SettingsWindow(this, repository, readFromGitHub) { Owner = this };
        Dialog(dialog.ShowDialog);
    }

    private void AboutButton_Click(object sender, RoutedEventArgs e)
    {
        Dialog(new AboutWindow(Workspace) { Owner = this }.ShowDialog);
    }
}
