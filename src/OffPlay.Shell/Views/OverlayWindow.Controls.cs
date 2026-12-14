using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using OffPlay.Core.Media;

namespace OffPlay.Shell.Views;

/// <summary>
/// The control bar, the title strip, the idle card, and the pointer and keyboard handling
/// for the video area: click to pause, double-click for fullscreen, wheel for volume.
/// </summary>
public partial class OverlayWindow
{
    /// <summary>What the player is doing right now; pushed by MainWindow several times a second.</summary>
    public sealed record PlaybackState(
        bool HasMedia,
        bool IsLoading,
        bool Paused,
        double Position,
        double Duration,
        double Volume,
        bool Muted,
        double Speed,
        string? Title,
        string? Detail,
        bool HasSession,
        bool HasPrevious,
        bool HasNext,
        bool IsFullscreen,
        string? NextSeason = null,
        IReadOnlyList<TimelineMark>? Marks = null,
        bool IsMini = false);

    /// <summary>A known section of the file (intro, credits), drawn on the timeline.</summary>
    public sealed record TimelineMark(double Start, double End, string Label);

    /// <summary>One row of a menu the player fills in. A header row is a caption, not a choice.</summary>
    public sealed record MenuEntry(string Label, bool Selected, Action Chosen, string? Mark = null, bool IsHeader = false);

    /// <summary>A value changed in steps under a menu's choices: subtitle delay, size and so on.</summary>
    public sealed record AdjustRow(string Label, Func<string> Value, Action Less, Action More);

    /// <summary>Everything the controls can ask the player to do.</summary>
    public sealed record PlayerCallbacks(
        Action TogglePause,
        Action<double> SeekTo,
        Action<double> SeekBy,
        Action<double> SetVolume,
        Action ToggleMute,
        Action<double> SetSpeed,
        Action ToggleFullscreen,
        Action Next,
        Action Previous,
        Action Replay,
        Action OpenFile,
        Action<string> OpenPath,
        Func<IReadOnlyList<MediaTrack>> GetTracks,
        Action<MediaTrack> SelectAudio,
        Action<MediaTrack?> SelectSubtitle,
        Func<IReadOnlyList<string>> GetEpisodeTitles,
        Func<int> GetCurrentEpisodeIndex,
        Action<int> JumpToEpisode,
        Func<Key, KeyModifiers, bool> HandleKey,
        Func<IReadOnlyList<string?>> GetEpisodeMarks,
        Action PlayNextSeason,
        Action GoHome,
        Func<double, Avalonia.Media.Imaging.Bitmap?> GetThumbnail,
        Func<IReadOnlyList<MenuEntry>> GetMoreMenu,
        Func<bool, IReadOnlyList<AdjustRow>> GetAdjustRows);

    private const string GlyphPlay = "\uE768";
    private const string GlyphPause = "\uE769";
    private const string GlyphVolume = "\uE767";
    private const string GlyphMute = "\uE74F";
    private const string GlyphFullscreen = "\uE740";
    private const string GlyphExitFullscreen = "\uE73F";

    private static readonly TimeSpan ControlsLinger = TimeSpan.FromSeconds(3);
    private static readonly double[] SpeedChoices = [0.5, 0.75, 1, 1.25, 1.5, 2];
    private static readonly Cursor HiddenCursor = new(StandardCursorType.None);

    internal PlayerCallbacks? Player;

    private PlaybackState? _state;
    private DateTime _controlsUntil = DateTime.MinValue;
    private DateTime _timelineHeldUntil = DateTime.MinValue;
    private DateTime _volumeHeldUntil = DateTime.MinValue;
    private Point _lastPointer = new(-1, -1);
    private bool _pointerOverControls;
    private Button? _menuOwner;
    private bool _pressClosedMenu;
    private bool _updatingControls;

    private void InitializeControls()
    {
        RootPanel.PointerMoved += OnRootPointerMoved;
        RootPanel.PointerPressed += OnRootPointerPressed;
        RootPanel.PointerWheelChanged += OnRootPointerWheel;

        RootPanel.PointerExited += (_, _) => _pointerOverControls = false;

        // Keys belong to the player wherever the focus sits (except while typing a number).
        AddHandler(KeyDownEvent, OnOverlayKeyDown, RoutingStrategies.Tunnel);

        AttachMenu(SpeedButton, "Playback speed", BuildSpeedMenu);
        AttachMenu(AudioButton, "Audio", BuildAudioMenu, () => Player?.GetAdjustRows(false) ?? []);
        AttachMenu(SubtitlesButton, "Subtitles", BuildSubtitleMenu, () => Player?.GetAdjustRows(true) ?? []);
        AttachMenu(EpisodesButton, "Episodes", BuildEpisodeMenu);
        AttachMenu(MoreButton, "More", () => (Player?.GetMoreMenu() ?? [])
            .Select(entry => new MenuChoice(entry.Label, entry.Selected, entry.Chosen, entry.Mark, entry.IsHeader)));
        InitializeSeekPreview();
        AddHandler(PointerPressedEvent, OnAnyPointerPressed, RoutingStrategies.Tunnel);

        DragDrop.SetAllowDrop(RootPanel, true);
        RootPanel.AddHandler(DragDrop.DropEvent, OnFilesDropped);
    }

    /// <summary>Brings the controls up and restarts their hide timer.</summary>
    public void NotifyActivity() => _controlsUntil = DateTime.UtcNow + ControlsLinger;

    public bool AreControlsVisible => ControlBar.IsVisible;

    /// <summary>Refreshes every control from the player's state and decides what is visible.</summary>
    public void UpdatePlayback(PlaybackState state)
    {
        _state = state;
        DateTime now = DateTime.UtcNow;

        bool showControls = state.HasMedia
            && (state.Paused
                || now < _controlsUntil
                || _pointerOverControls
                || IsMenuOpen
                || SettingsCard.IsVisible);

        ControlBar.IsVisible = showControls;
        TitleBar.IsVisible = showControls;
        SettingsPill.IsVisible = showControls || !state.HasMedia || SettingsCard.IsVisible;
        RootPanel.Cursor = state.HasMedia && !showControls ? HiddenCursor : Cursor.Default;

        if (!state.HasMedia)
            CloseMenu();

        if (SeekPreview.IsVisible && (!showControls || (!_timelineDragging && !Timeline.IsPointerOver)))
            HideSeekPreview();

        // Up next can now be up while the video still plays (at the credits): it clears the bar.
        UpNextCard.Margin = new Thickness(28, 28, 28, showControls ? 124 : 28);

        // Nothing playing: with a folder open, the card that says what can be done next; with
        // none, the library.
        bool stopped = !state.HasMedia && !state.IsLoading && !IsEndCardVisible;
        bool idle = stopped && state.HasSession;
        SetHomeVisible(stopped && !state.HasSession);
        IdleCard.IsVisible = idle;
        if (idle)
        {
            bool nextSeason = !state.HasNext && state.NextSeason is not null;
            IdleTitle.Text = state.Title ?? "OffPlay";
            IdleMessage.Text = state.HasNext ? "Playback stopped."
                : nextSeason ? "That was the last episode of this season. Next: " + state.NextSeason
                : "That was the last episode in this folder.";
            IdlePreviousButton.IsVisible = state.HasPrevious;
            IdleNextButton.IsVisible = state.HasNext;
            IdleNextSeasonButton.IsVisible = nextSeason;
        }

        if (!showControls)
            return;

        _updatingControls = true;
        try
        {
            TitleText.Text = state.Title;
            TitleDetailText.Text = state.Detail;
            TitleDetailText.IsVisible = !string.IsNullOrEmpty(state.Detail);

            double duration = Math.Max(state.Duration, 0.001);
            Timeline.Maximum = duration;
            if (now >= _timelineHeldUntil)
                Timeline.Value = Math.Clamp(state.Position, 0, duration);

            PositionText.Text = FormatTime(now >= _timelineHeldUntil ? state.Position : Timeline.Value);
            DurationText.Text = FormatTime(state.Duration);

            // Each button is named for what pressing it will do, for screen readers and tooltips.
            bool silent = state.Muted || state.Volume <= 0;
            Describe(PlayPauseButton, state.Paused ? GlyphPlay : GlyphPause, state.Paused ? "Play" : "Pause", "Space");
            Describe(MuteButton, silent ? GlyphMute : GlyphVolume, state.Muted ? "Unmute" : "Mute", "M");
            if (now >= _volumeHeldUntil)
                VolumeSlider.Value = state.Muted ? 0 : state.Volume;

            SpeedButton.Content = FormatSpeed(state.Speed);
            AutomationProperties.SetName(SpeedButton, "Playback speed " + FormatSpeed(state.Speed));
            PreviousButton.IsEnabled = state.HasSession;
            string previousName = state.HasPrevious ? "Previous episode" : "Start again";
            if (AutomationProperties.GetName(PreviousButton) != previousName)
            {
                AutomationProperties.SetName(PreviousButton, previousName);
                ToolTip.SetTip(PreviousButton, previousName + " (P)");
            }

            NextButton.IsEnabled = state.HasNext || state.NextSeason is not null;
            Describe(FullscreenButton, state.IsFullscreen ? GlyphExitFullscreen : GlyphFullscreen,
                state.IsFullscreen ? "Exit fullscreen" : "Fullscreen", "F");

            // A small window keeps only what fits: play, next, the timeline, More and fullscreen.
            bool roomy = !state.IsMini;
            PreviousButton.IsVisible = roomy;
            Back10Button.IsVisible = roomy;
            Forward10Button.IsVisible = roomy;
            MuteButton.IsVisible = roomy;
            LibraryButton.IsVisible = roomy;
            SpeedButton.IsVisible = roomy;
            AudioButton.IsVisible = roomy;
            SubtitlesButton.IsVisible = roomy;
            EpisodesButton.IsVisible = roomy;
            VolumeSlider.IsVisible = roomy && Bounds.Width >= 780;

            UpdateTimelineMarks(state);
        }
        finally
        {
            _updatingControls = false;
        }
    }

    private static void Describe(Button button, string glyph, string name, string key)
    {
        if (Equals(button.Content, glyph) && AutomationProperties.GetName(button) == name)
            return;

        button.Content = glyph;
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, $"{name} ({key})");
    }

    internal static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0)
            seconds = 0;

        var time = TimeSpan.FromSeconds(Math.Floor(seconds));
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes}:{time.Seconds:00}";
    }

    internal static string FormatSpeed(double speed)
        => speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "×";

    // ---- pointer on the video area -------------------------------------------------------

    private void OnRootPointerMoved(object? sender, PointerEventArgs e)
    {
        // Windows re-sends a move when a control appears or the cursor changes; only real movement counts.
        Point position = e.GetPosition(RootPanel);
        if (Math.Abs(position.X - _lastPointer.X) < 2 && Math.Abs(position.Y - _lastPointer.Y) < 2)
            return;

        // Resting the pointer on the bar keeps it up; worked out from the position, so it cannot stick.
        _pointerOverControls = ControlBar.IsVisible && ControlBar.Bounds.Contains(position);

        _lastPointer = position;
        NotifyActivity();
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        NotifyActivity();

        if (_pressClosedMenu)
            return; // this press only closed the menu

        // Only the bare video area: clicks on cards and buttons are theirs.
        if (!ReferenceEquals(e.Source, RootPanel) || Player is null)
            return;

        if (!e.GetCurrentPoint(RootPanel).Properties.IsLeftButtonPressed)
            return;

        if (SettingsCard.IsVisible)
        {
            HideSettings();
            return;
        }

        if (_state is not { HasMedia: true })
            return;

        // The second click of a pair takes back the pause the first one made, so a double-click
        // changes fullscreen and nothing else.
        Player.TogglePause();
        if (e.ClickCount == 2)
            Player.ToggleFullscreen();
    }

    private void OnRootPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!ReferenceEquals(e.Source, RootPanel) || Player is null || _state is not { HasMedia: true } state)
            return;

        NotifyActivity();
        Player.SetVolume(Math.Clamp((state.Muted ? 0 : state.Volume) + (e.Delta.Y > 0 ? 5 : -5), 0, 100));
    }

    private void OnOverlayKeyDown(object? sender, KeyEventArgs e)
    {
        if (Player is null)
            return;

        // Typing a number in the settings card, or in the library's search box. (A box that is no
        // longer on screen may still hold the focus; it must not swallow the player's keys.)
        if (e.Source is TextBox { IsEffectivelyVisible: true } && e.Key != Key.Escape)
            return;

        if (e.Key == Key.Escape && IsMenuOpen)
        {
            CloseMenu();
            e.Handled = true;
            return;
        }

        if (HomeView.IsVisible && HandleHomeKey(e))
        {
            e.Handled = true;
            return;
        }

        if (Player.HandleKey(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            NotifyActivity();
        }
    }

    private void OnFilesDropped(object? sender, DragEventArgs e)
    {
        string? path = e.DataTransfer.TryGetFiles()?
            .Select(item => item.TryGetLocalPath())
            .FirstOrDefault(p => !string.IsNullOrEmpty(p));

        if (path is not null)
            Player?.OpenPath(path);
    }

    // ---- control bar ----------------------------------------------------------------------

    private void OnPlayPauseClicked(object? sender, RoutedEventArgs e) => Player?.TogglePause();

    private void OnPreviousClicked(object? sender, RoutedEventArgs e) => Player?.Previous();

    private void OnNextClicked(object? sender, RoutedEventArgs e) => Player?.Next();

    private void OnBack10Clicked(object? sender, RoutedEventArgs e) => Player?.SeekBy(-10);

    private void OnForward10Clicked(object? sender, RoutedEventArgs e) => Player?.SeekBy(10);

    private void OnMuteClicked(object? sender, RoutedEventArgs e) => Player?.ToggleMute();

    private void OnFullscreenClicked(object? sender, RoutedEventArgs e) => Player?.ToggleFullscreen();

    private void OnTimelineChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updatingControls || Player is null)
            return;

        // The viewer moved the thumb: seek, and leave the thumb alone until the engine catches up.
        _timelineHeldUntil = DateTime.UtcNow + TimeSpan.FromMilliseconds(700);
        PositionText.Text = FormatTime(e.NewValue);
        Player.SeekTo(e.NewValue);
        NotifyActivity();
    }

    private void OnVolumeChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updatingControls || Player is null)
            return;

        _volumeHeldUntil = DateTime.UtcNow + TimeSpan.FromMilliseconds(500);
        Player.SetVolume(e.NewValue);
        NotifyActivity();
    }

    // ---- idle card --------------------------------------------------------------------------

    private void OnIdleReplayClicked(object? sender, RoutedEventArgs e) => Player?.Replay();

    private void OnIdlePreviousClicked(object? sender, RoutedEventArgs e)
    {
        if (Player is not null)
            Player.JumpToEpisode(Player.GetCurrentEpisodeIndex() - 1);
    }

    private void OnIdleNextClicked(object? sender, RoutedEventArgs e) => Player?.Next();

    private void OnIdleOpenClicked(object? sender, RoutedEventArgs e) => Player?.OpenFile();

    private void OnIdleNextSeasonClicked(object? sender, RoutedEventArgs e) => Player?.PlayNextSeason();

    private void OnIdleLibraryClicked(object? sender, RoutedEventArgs e) => Player?.GoHome();

    private void OnLibraryClicked(object? sender, RoutedEventArgs e) => Player?.GoHome();

    // ---- menus --------------------------------------------------------------------------------
    // Drawn inside this window, like every other card: the theme's pop-up menus open as
    // separate windows, and those do not show over the transparent video layer.

    /// <param name="Mark">A short note at the row's end: "✓" for a watched episode, "12 min left" for one in progress.</param>
    /// <param name="Header">A caption between groups of choices; cannot be chosen.</param>
    private sealed record MenuChoice(string Label, bool Selected, Action Chosen, string? Mark = null, bool Header = false);

    private const string GlyphCheck = "\uE73E";

    public bool IsMenuOpen => MenuCard.IsVisible;

    public void CloseMenu()
    {
        if (!MenuCard.IsVisible)
            return;

        MenuCard.IsVisible = false;
        _menuOwner = null;
        NotifyActivity();
    }

    private void AttachMenu(Button button, string title, Func<IEnumerable<MenuChoice>> build, Func<IReadOnlyList<AdjustRow>>? adjust = null)
        => button.Click += (_, _) =>
        {
            if (MenuCard.IsVisible && ReferenceEquals(_menuOwner, button))
                CloseMenu();
            else
                OpenMenu(button, title, build().ToList(), adjust?.Invoke() ?? []);
        };

    private void OpenMenu(Button owner, string title, IReadOnlyList<MenuChoice> choices, IReadOnlyList<AdjustRow> adjust)
    {
        HideSettings();
        MenuTitle.Text = title;
        MenuItemsPanel.Children.Clear();
        BuildAdjustRows(adjust);

        Button? current = null;
        foreach (MenuChoice choice in choices)
        {
            if (choice.Header)
            {
                MenuItemsPanel.Children.Add(new TextBlock
                {
                    Text = choice.Label,
                    FontSize = 12,
                    Opacity = 0.6,
                    Margin = new Thickness(12, 10, 12, 4),
                });
                continue;
            }

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*,Auto") };
            row.Children.Add(new TextBlock
            {
                Text = GlyphCheck,
                FontFamily = new Avalonia.Media.FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"),
                FontSize = 12,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Opacity = choice.Selected ? 1 : 0,
            });
            var label = new TextBlock
            {
                Text = choice.Label,
                TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                FontWeight = choice.Selected ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal,
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);

            if (choice.Mark is not null)
            {
                var mark = new TextBlock
                {
                    Text = choice.Mark,
                    FontSize = 12,
                    Opacity = 0.65,
                    Margin = new Thickness(12, 0, 4, 0),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                };
                Grid.SetColumn(mark, 2);
                row.Children.Add(mark);
            }

            var item = new Button { Content = row };
            item.Classes.Add("menuitem");
            AutomationProperties.SetName(item, choice.Label
                + (choice.Selected ? " (selected)" : string.Empty)
                + (choice.Mark is null ? string.Empty : " [" + choice.Mark + "]"));
            item.Click += (_, _) =>
            {
                CloseMenu();
                choice.Chosen();
            };

            MenuItemsPanel.Children.Add(item);
            if (choice.Selected)
                current = item;
        }

        MenuEmptyText.IsVisible = choices.Count == 0 && adjust.Count == 0;
        _menuOwner = owner;
        MenuCard.IsVisible = true;
        NotifyActivity();

        // A long episode list opens at the episode that is playing.
        if (current is not null)
            Avalonia.Threading.Dispatcher.UIThread.Post(current.BringIntoView, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>A press anywhere outside an open menu closes it, and does nothing else.</summary>
    private void OnAnyPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressClosedMenu = false;

        // Over the library there is no bare video area to click, so a press outside the open
        // settings card closes it here.
        if (SettingsCard.IsVisible && HomeView.IsVisible && e.Source is Visual pressed
            && !ReferenceEquals(pressed, SettingsCard) && !SettingsCard.IsVisualAncestorOf(pressed)
            && !ReferenceEquals(pressed, SettingsPill) && !SettingsPill.IsVisualAncestorOf(pressed))
        {
            HideSettings();
        }

        if (!MenuCard.IsVisible || e.Source is not Visual source)
            return;

        if (ReferenceEquals(source, MenuCard) || MenuCard.IsVisualAncestorOf(source))
            return;

        if (_menuOwner is { } owner && (ReferenceEquals(source, owner) || owner.IsVisualAncestorOf(source)))
            return; // the owner's own click toggles the menu

        CloseMenu();
        _pressClosedMenu = true;
    }

    /// <summary>Steppers under the choices. A press changes the value and leaves the menu open.</summary>
    private void BuildAdjustRows(IReadOnlyList<AdjustRow> rows)
    {
        MenuAdjustPanel.Children.Clear();
        MenuAdjustPanel.IsVisible = rows.Count > 0;

        for (int i = 0; i < rows.Count; i++)
        {
            AdjustRow row = rows[i];
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), MinWidth = 250 };
            grid.Children.Add(new TextBlock { Text = row.Label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });

            var value = new TextBlock
            {
                Text = row.Value(),
                MinWidth = 62,
                TextAlignment = Avalonia.Media.TextAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            AutomationProperties.SetAutomationId(value, "AdjustValue" + i);

            Button Stepper(string text, string name, Action action, int column)
            {
                var button = new Button { Content = text, Focusable = false, MinWidth = 34, Padding = new Thickness(8, 3), HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
                AutomationProperties.SetName(button, row.Label + " " + name);
                AutomationProperties.SetAutomationId(button, "Adjust" + name + i);
                button.Click += (_, _) =>
                {
                    action();
                    value.Text = row.Value();
                    NotifyActivity();
                };
                Grid.SetColumn(button, column);
                return button;
            }

            grid.Children.Add(Stepper("−", "Less", row.Less, 1));
            Grid.SetColumn(value, 2);
            grid.Children.Add(value);
            grid.Children.Add(Stepper("+", "More", row.More, 3));
            MenuAdjustPanel.Children.Add(grid);
        }
    }

    // ---- the timeline: sections, and a picture of the place under the pointer -----------------

    private bool _timelineDragging;
    private string _marksKey = string.Empty;

    private void InitializeSeekPreview()
    {
        Timeline.AddHandler(PointerMovedEvent, OnTimelinePointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        Timeline.AddHandler(PointerPressedEvent, (_, _) => _timelineDragging = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        Timeline.AddHandler(PointerReleasedEvent, (_, _) => _timelineDragging = false, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        Timeline.AddHandler(PointerCaptureLostEvent, (_, _) => _timelineDragging = false, RoutingStrategies.Bubble, handledEventsToo: true);
        Timeline.PointerExited += (_, _) =>
        {
            if (!_timelineDragging)
                HideSeekPreview();
        };
    }

    /// <summary>Where the track starts inside the slider, and how long it is: the thumb's centre cannot reach the ends.</summary>
    private (double Left, double Width) TimelineTrack()
    {
        var thumb = Timeline.GetVisualDescendants().OfType<Thumb>().FirstOrDefault();
        double half = thumb is { Bounds.Width: > 0 } ? thumb.Bounds.Width / 2 : 10;
        return (half, Math.Max(1, Timeline.Bounds.Width - (2 * half)));
    }

    private void OnTimelinePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_state is not { HasMedia: true, Duration: > 0 } state || Player is null)
        {
            HideSeekPreview();
            return;
        }

        var (left, width) = TimelineTrack();
        double x = e.GetPosition(Timeline).X;
        double seconds = Math.Clamp((x - left) / width, 0, 1) * state.Duration;

        var picture = Player.GetThumbnail(seconds);
        SeekPreviewImage.Source = picture;
        SeekPreviewFrame.IsVisible = picture is not null;

        var section = state.Marks?.FirstOrDefault(mark => seconds >= mark.Start && seconds < mark.End);
        SeekPreviewTime.Text = FormatTime(seconds) + (section is null ? string.Empty : " · " + section.Label);
        AutomationProperties.SetHelpText(SeekPreviewTime, picture is null ? "no picture" : "picture");

        Point origin = Timeline.TranslatePoint(new Point(0, 0), RootPanel) ?? default;
        double cardWidth = picture is null ? 96 : 232;
        SeekPreview.Width = cardWidth;
        double cardLeft = Math.Clamp(origin.X + x - (cardWidth / 2), 8, Math.Max(8, RootPanel.Bounds.Width - cardWidth - 8));
        SeekPreview.Margin = new Thickness(cardLeft, 0, 0, RootPanel.Bounds.Height - origin.Y + 6);
        SeekPreview.IsVisible = true;
        NotifyActivity();
    }

    private void HideSeekPreview()
    {
        SeekPreview.IsVisible = false;
        SeekPreviewImage.Source = null;
    }

    /// <summary>Intro and credits as strips under the track; redrawn only when they or the bar's width change.</summary>
    private void UpdateTimelineMarks(PlaybackState state)
    {
        var marks = state.Marks ?? [];
        var (left, width) = TimelineTrack();
        string described = string.Join("; ", marks.Select(mark => $"{mark.Label} {FormatTime(mark.Start)}-{FormatTime(mark.End)}"));
        string key = $"{described}|{width:0}|{state.Duration:0}";
        if (key == _marksKey)
            return;

        _marksKey = key;
        AutomationProperties.SetName(Timeline, described.Length == 0 ? "Timeline" : "Timeline. " + described);
        TimelineMarks.Children.Clear();
        if (state.Duration <= 0)
            return;

        foreach (TimelineMark mark in marks)
        {
            var strip = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Width = Math.Max(3, (mark.End - mark.Start) / state.Duration * width),
                Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(mark.Label switch { "Intro" => "#FF8A3D", "Recap" => "#F0387B", _ => "#B48CFF" })),
            };
            Canvas.SetLeft(strip, left + (mark.Start / state.Duration * width));
            TimelineMarks.Children.Add(strip);
        }
    }

    private IEnumerable<MenuChoice> BuildSpeedMenu()
    {
        double current = _state?.Speed ?? 1;
        return SpeedChoices.Select(speed => new MenuChoice(
            speed == 1 ? "Normal" : FormatSpeed(speed),
            Math.Abs(speed - current) < 0.01,
            () => Player?.SetSpeed(speed)));
    }

    private IEnumerable<MenuChoice> BuildAudioMenu()
        => (Player?.GetTracks() ?? [])
            .Where(t => t.Kind == MediaTrackKind.Audio)
            .Select(track => new MenuChoice(track.Label, track.Selected, () => Player?.SelectAudio(track)));

    private IEnumerable<MenuChoice> BuildSubtitleMenu()
    {
        var tracks = (Player?.GetTracks() ?? []).Where(t => t.Kind == MediaTrackKind.Subtitle).ToList();
        if (tracks.Count == 0)
            return [];

        var items = new List<MenuChoice>
        {
            new("Off", !tracks.Any(t => t.Selected), () => Player?.SelectSubtitle(null)),
        };
        items.AddRange(tracks.Select(track => new MenuChoice(track.Label, track.Selected, () => Player?.SelectSubtitle(track))));
        return items;
    }

    private IEnumerable<MenuChoice> BuildEpisodeMenu()
    {
        var titles = Player?.GetEpisodeTitles() ?? [];
        var marks = Player?.GetEpisodeMarks() ?? [];
        int current = Player?.GetCurrentEpisodeIndex() ?? -1;
        return titles.Select((title, index) => new MenuChoice(
            $"{index + 1}. {title}",
            index == current,
            () => Player?.JumpToEpisode(index),
            index != current && index < marks.Count ? marks[index] : null));
    }
}
