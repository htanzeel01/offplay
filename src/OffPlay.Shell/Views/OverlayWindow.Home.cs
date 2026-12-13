using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OffPlay.Core.Library;

namespace OffPlay.Shell.Views;

/// <summary>
/// The library (plan Phase 4): what the player shows when no folder is open. A row to continue
/// where the viewer stopped, the series as a grid, a page per series with its seasons and
/// episodes, the files played lately, and a search box. Everything is built here in code from
/// <see cref="HomeData"/>, which MainWindow reads from the store.
/// </summary>
public partial class OverlayWindow
{
    /// <summary>What the library can ask the player to do.</summary>
    public sealed record HomeCallbacks(
        Action<string> Play,
        Action AddFolder,
        Action OpenFile,
        Action<string> RemoveSeries,
        Action<string> RemoveRecent,
        Action<string, string?> RenameSeries,
        Action<string> ChoosePoster,
        Action<string> ResetPoster,
        Action<string> SplitSeries,
        Action<string> JoinSeries,
        Action<string, string> MergeSeries,
        Action<string> SeparateSeries);

    /// <summary>Everything the library shows.</summary>
    /// <param name="Scanning">The folders are being read right now.</param>
    /// <param name="StoreAvailable">False when the data file could not be opened: there is no library to show.</param>
    public sealed record HomeData(
        IReadOnlyList<SeriesProgress> Series,
        IReadOnlyList<EpisodeProgress> Recent,
        bool Scanning,
        bool StoreAvailable);

    private const double CardWidth = 248;
    private const double CardHeight = 140;
    private const int ContinueShown = 8;
    private const int PosterDecodeWidth = 640;

    private static readonly IBrush AccentBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#FF8A3D"), 0), new GradientStop(Color.Parse("#F0387B"), 1) },
    };

    private static readonly IBrush PlaceholderBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#3A2470"), 0), new GradientStop(Color.Parse("#6B1F4A"), 1) },
    };

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons,Segoe MDL2 Assets");

    internal HomeCallbacks? Home;

    private readonly Dictionary<string, Bitmap?> _posters = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _openSeasons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Control> _homeRows = new();
    private HomeData _home = new([], [], Scanning: false, StoreAvailable: true);
    private string? _seriesPagePath;
    private string _homeQuery = string.Empty;
    private bool _homeStale = true;

    /// <summary>The card or button the arrow keys are on, and its id, by which it is found again after the screen is rebuilt.</summary>
    private Button? _homeSelected;
    private string? _homeSelectedId;

    private bool _renamingSeries;
    private TextBox? _seriesNameBox;

    public bool IsHomeVisible => HomeView.IsVisible;

    private void InitializeHome()
        => HomeScroll.SizeChanged += (_, _) =>
        {
            double width = HomeRowWidth();
            foreach (var row in _homeRows)
                row.Width = width;
        };

    /// <summary>Lists (episodes, seasons, recent files) keep to the left edge and a readable width.</summary>
    private double HomeRowWidth() => Math.Clamp(HomeScroll.Bounds.Width - 56, 280, 900);

    private T AsRow<T>(T control) where T : Control
    {
        control.HorizontalAlignment = HorizontalAlignment.Left;
        control.Width = HomeRowWidth();
        _homeRows.Add(control);
        return control;
    }

    /// <summary>New library contents. Drawn at once if the library is on screen, otherwise when it next is.</summary>
    public void SetHomeData(HomeData data)
    {
        _home = data;

        if (HomeView.IsVisible)
            RebuildHome();
        else
            _homeStale = true;
    }

    /// <summary>Forgets a decoded poster, so a picture that was just made or replaced is read again.</summary>
    public void ForgetPoster(string path) => _posters.Remove(path);

    private void SetHomeVisible(bool visible)
    {
        if (HomeView.IsVisible == visible)
            return;

        HomeView.IsVisible = visible;

        if (visible)
        {
            if (_homeStale)
                RebuildHome();
        }
        else
        {
            // The search box must not keep the keyboard once a video is playing.
            FocusManager?.Focus(null);
        }
    }

    // ---- building ---------------------------------------------------------------------------

    private void RebuildHome()
    {
        RebuildHomeContent();

        // The arrow keys' place survives a rebuild (new data, a season opened) when its card is still there.
        string? wanted = _homeSelectedId;
        _homeSelected = null;
        _homeSelectedId = null;
        if (wanted is not null)
        {
            SelectHomeButton(
                HomeContent.GetLogicalDescendants().OfType<Button>().FirstOrDefault(button => AutomationProperties.GetAutomationId(button) == wanted),
                show: false);
        }
    }

    private void RebuildHomeContent()
    {
        _homeStale = false;
        HomeContent.Children.Clear();
        _homeRows.Clear();

        var page = _seriesPagePath is null
            ? null
            : _home.Series.FirstOrDefault(series => string.Equals(series.Path, _seriesPagePath, StringComparison.OrdinalIgnoreCase));

        if (page is null)
            _seriesPagePath = null;

        HomeBackButton.IsVisible = page is not null;
        HomeHeading.Text = page is null ? "OffPlay" : "Library";
        HomeSearchBox.IsVisible = page is null && _home.Series.Count > 0;
        HomeStatusText.Text = _home.Scanning ? "Looking through your folders…" : string.Empty;

        if (page is not null)
        {
            BuildSeriesPage(page);
            return;
        }

        string query = _homeQuery.Trim();
        if (query.Length > 0 && _home.Series.Count > 0)
        {
            BuildSearchResults(query);
            return;
        }

        if (_home.Series.Count == 0 && _home.Recent.Count == 0)
        {
            BuildEmptyState();
            return;
        }

        var continuing = _home.Series
            .Select(series => (Series: series, Point: series.Continue))
            .Where(entry => entry.Point is not null)
            .OrderByDescending(entry => entry.Series.LastActivityUtc, StringComparer.Ordinal)
            .Take(ContinueShown)
            .ToList();

        if (continuing.Count > 0)
        {
            AddHeading("Continue watching");
            var row = NewCardPanel();
            for (int i = 0; i < continuing.Count; i++)
                row.Children.Add(BuildContinueCard(continuing[i].Series, continuing[i].Point!, i));
            HomeContent.Children.Add(row);
        }

        if (_home.Series.Count > 0)
        {
            AddHeading(_home.Series.Count == 1 ? "Your series" : $"Your series · {_home.Series.Count}");
            var grid = NewCardPanel();
            for (int i = 0; i < _home.Series.Count; i++)
                grid.Children.Add(BuildSeriesCard(_home.Series[i], i));
            HomeContent.Children.Add(grid);
        }

        if (_home.Recent.Count > 0)
        {
            AddHeading("Recent files");
            for (int i = 0; i < _home.Recent.Count; i++)
                HomeContent.Children.Add(BuildRecentRow(_home.Recent[i], i));
        }
    }

    private void BuildEmptyState()
    {
        var panel = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 90, 0, 0), MaxWidth = 560 };

        panel.Children.Add(new TextBlock
        {
            Text = _home.StoreAvailable ? "Your library is empty" : "The library is off",
            FontSize = 24,
            FontWeight = FontWeight.SemiBold,
            TextAlignment = TextAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = _home.StoreAvailable
                ? _home.Scanning
                    ? "Looking through your folders…"
                    : "Add a folder that holds your series, or just open a video: its series is added here by itself, "
                      + "and the rest of its folder plays after it, in order. Nothing is copied or moved."
                : "OffPlay could not open its data file, so it cannot remember series or where you stopped. You can still open a video.",
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        if (_home.StoreAvailable)
            buttons.Children.Add(NewButton("Add a folder…", "HomeEmptyAddFolder", () => Home?.AddFolder(), primary: true));
        buttons.Children.Add(NewButton("Open a video…", "HomeEmptyOpen", () => Home?.OpenFile(), primary: !_home.StoreAvailable));
        panel.Children.Add(buttons);

        HomeContent.Children.Add(panel);
    }

    private void BuildSearchResults(string query)
    {
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Matches(string text) => words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

        var series = _home.Series.Where(entry => Matches(entry.Name) || Matches(Path.GetFileName(entry.Path))).ToList();
        var recent = _home.Recent.Where(file => Matches(file.FileName)).ToList();

        AddHeading(series.Count + recent.Count == 0 ? $"Nothing matches “{query}”" : $"Results for “{query}”");

        if (series.Count > 0)
        {
            var grid = NewCardPanel();
            for (int i = 0; i < series.Count; i++)
                grid.Children.Add(BuildSeriesCard(series[i], i));
            HomeContent.Children.Add(grid);
        }

        for (int i = 0; i < recent.Count; i++)
            HomeContent.Children.Add(BuildRecentRow(recent[i], i));
    }

    private Control BuildContinueCard(SeriesProgress series, ContinuePoint point, int index)
    {
        var episode = point.Episode;
        var stack = new StackPanel { Width = CardWidth, Spacing = 3 };
        stack.Children.Add(BuildThumb(series, CardWidth, CardHeight, point.Resumes ? episode.Fraction : null, badge: null, playGlyph: true));
        stack.Children.Add(NewText(series.Name, 14, FontWeight.SemiBold, margin: new Thickness(2, 6, 2, 0)));
        stack.Children.Add(NewText(EpisodeLabel(series, episode), 12, opacity: 0.8, margin: new Thickness(2, 0)));
        stack.Children.Add(NewText(point.Resumes ? TimeLeft(episode.RemainingSeconds) : "Next episode", 12, opacity: 0.6, margin: new Thickness(2, 0)));

        return NewCard(stack, "HomeContinue" + index, $"Continue {series.Name}: {episode.Title}", () => Home?.Play(episode.Path));
    }

    private Control BuildSeriesCard(SeriesProgress series, int index)
    {
        int watched = series.WatchedCount;
        string? badge = series.Finished ? "✓ Watched" : watched > 0 || series.Continue is not null ? "In progress" : null;
        double? fraction = watched > 0 && !series.Finished ? (double)watched / series.Episodes.Count : null;

        var stack = new StackPanel { Width = CardWidth, Spacing = 3 };
        stack.Children.Add(BuildThumb(series, CardWidth, CardHeight, fraction, badge, playGlyph: false));
        stack.Children.Add(NewText(series.Name, 14, FontWeight.SemiBold, margin: new Thickness(2, 6, 2, 0)));
        stack.Children.Add(NewText(Summary(series), 12, opacity: 0.65, margin: new Thickness(2, 0)));

        return NewCard(stack, "HomeSeries" + index, series.Name, () => OpenSeriesPage(series.Path));
    }

    private Control BuildRecentRow(EpisodeProgress file, int index)
    {
        string state = file.InProgress ? TimeLeft(file.RemainingSeconds) : file.Watched ? "Watched" : string.Empty;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,Auto,Auto") };
        grid.Children.Add(NewGlyph(file.Watched && !file.InProgress ? "" : "", 12, opacity: file.Watched || file.InProgress ? 0.9 : 0.35));
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(NewText(file.Title, 14));
        text.Children.Add(NewText(file.SeasonPath, 11, opacity: 0.5));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var right = NewText(state, 12, opacity: 0.65, margin: new Thickness(12, 0));
        right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var row = AsRow(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") });
        var open = NewCard(grid, "HomeRecent" + index, "Play " + file.Title, () => Home?.Play(file.Path));
        open.Padding = new Thickness(10, 7);
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        row.Children.Add(open);

        var remove = new Button { Content = "", FontFamily = IconFont, FontSize = 11, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center };
        remove.Classes.Add("bar");
        ToolTip.SetTip(remove, "Take off this list");
        AutomationProperties.SetName(remove, "Take " + file.Title + " off the recent list");
        remove.Click += (_, _) => Home?.RemoveRecent(file.Path);
        Grid.SetColumn(remove, 1);
        row.Children.Add(remove);

        return row;
    }

    // ---- a series' page ---------------------------------------------------------------------

    private bool _mergePicking;

    private void OpenSeriesPage(string seriesPath)
    {
        _mergePicking = false;
        _seriesPagePath = seriesPath;
        _openSeasons.Clear();
        _homeSelectedId = null;
        _renamingSeries = false;

        // Open at the season the viewer is in.
        var series = _home.Series.FirstOrDefault(entry => string.Equals(entry.Path, seriesPath, StringComparison.OrdinalIgnoreCase));
        if (series?.PlayPoint is { } point)
            _openSeasons.Add(point.Episode.SeasonPath);

        RebuildHome();
        HomeScroll.Offset = default;
    }

    private void CloseSeriesPage()
    {
        _mergePicking = false;
        _seriesPagePath = null;
        _homeSelectedId = null;
        _renamingSeries = false;
        RebuildHome();
        HomeScroll.Offset = default;
    }

    private void BuildSeriesPage(SeriesProgress series)
    {
        var point = series.PlayPoint;
        var seasons = series.Seasons;

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(8, 6, 8, 14) };
        header.Children.Add(BuildThumb(series, 336, 189, null, null, playGlyph: false));

        var about = new StackPanel { Spacing = 6, Margin = new Thickness(24, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (_renamingSeries)
        {
            about.Children.Add(BuildNameEditor(series));
        }
        else
        {
            var name = new TextBlock { Text = series.Name, FontSize = 28, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2 };
            AutomationProperties.SetAutomationId(name, "HomeSeriesName");
            about.Children.Add(name);
        }

        about.Children.Add(NewText(Summary(series), 13, opacity: 0.7));

        if (point is not null)
        {
            var episode = point.Episode;
            string label = point.Resumes ? "Resume"
                : series.Continue is not null ? "Continue"
                : series.Finished ? "Play again"
                : "Play";

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 10, 0, 0) };
            var play = NewButton("▶  " + label, "HomeSeriesPlay", () => Home?.Play(episode.Path), primary: true);
            AutomationProperties.SetName(play, label + " " + episode.Title);
            buttons.Children.Add(play);
            buttons.Children.Add(NewButton("Remove from library", "HomeSeriesRemove", () => Home?.RemoveSeries(series.Path)));
            about.Children.Add(buttons);

            // How the series looks in the library: nothing here touches the folder or its files.
            var looks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            looks.Children.Add(NewButton("Rename", "HomeSeriesRename", () =>
            {
                _renamingSeries = true;
                RebuildHome();
            }));
            looks.Children.Add(NewButton("Choose poster", "HomeSeriesPoster", () => Home?.ChoosePoster(series.Path)));
            if (series.HasOwnPoster)
                looks.Children.Add(NewButton("Automatic poster", "HomeSeriesPosterReset", () => Home?.ResetPoster(series.Path)));
            about.Children.Add(looks);

            // How the folders were read into series: corrections the viewer can take back.
            var others = _home.Series
                .Where(other => !string.Equals(other.Path, series.Path, StringComparison.OrdinalIgnoreCase)
                    && series.LibraryFolder is not null
                    && string.Equals(other.LibraryFolder, series.LibraryFolder, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var arrange = new WrapPanel { Orientation = Orientation.Horizontal };
            void Add(Button button)
            {
                button.Margin = new Thickness(0, 0, 10, 8);
                arrange.Children.Add(button);
            }

            if (_mergePicking)
            {
                arrange.Children.Add(NewText("Add which series to this one?", 13, opacity: 0.8, margin: new Thickness(0, 6, 12, 8)));
                for (int i = 0; i < others.Count; i++)
                {
                    string child = others[i].Path;
                    Add(NewButton(others[i].Name, "HomeMergeCandidate" + i, () =>
                    {
                        _mergePicking = false;
                        Home?.MergeSeries(child, series.Path);
                    }));
                }

                Add(NewButton("Cancel", "HomeMergeCancel", () =>
                {
                    _mergePicking = false;
                    RebuildHome();
                }));
            }
            else
            {
                if (others.Count > 0)
                {
                    Add(NewButton("Add a series to this one…", "HomeSeriesMerge", () =>
                    {
                        _mergePicking = true;
                        RebuildHome();
                    }));
                }

                if (series.IsMerged)
                    Add(NewButton("Separate the merged series", "HomeSeriesSeparate", () => Home?.SeparateSeries(series.Path)));

                if (series.SplitFrom is { } origin)
                    Add(NewButton("Join the seasons again", "HomeSeriesJoin", () => Home?.JoinSeries(origin)));
                else if (!series.IsMerged && series.Seasons.Count >= 2)
                    Add(NewButton("Split into one series per season", "HomeSeriesSplit", () => Home?.SplitSeries(series.Path)));
            }

            if (arrange.Children.Count > 0)
                about.Children.Add(arrange);

            string what = EpisodeLabel(series, episode) + (point.Resumes ? " · " + TimeLeft(episode.RemainingSeconds) : string.Empty);
            about.Children.Add(NewText(what, 13, opacity: 0.85, margin: new Thickness(0, 4, 0, 0)));
        }

        about.Children.Add(NewText(series.Path, 11, opacity: 0.45, margin: new Thickness(0, 4, 0, 0)));
        Grid.SetColumn(about, 1);
        header.Children.Add(about);
        HomeContent.Children.Add(header);

        bool oneUnnamed = seasons.Count == 1 && seasons[0].Name.Length == 0;
        int number = 0;

        foreach (var season in seasons)
        {
            int firstNumber = number;
            number += season.Episodes.Count;

            if (oneUnnamed)
            {
                HomeContent.Children.Add(BuildEpisodeList(series, season, firstNumber));
                continue;
            }

            bool open = _openSeasons.Contains(season.Path);
            int watched = season.Episodes.Count(episode => episode.Watched);
            string name = season.Name.Length == 0 ? "Episodes" : season.Name;

            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,Auto") };
            line.Children.Add(NewGlyph(open ? "" : "", 11, opacity: 0.8));
            var title = NewText(name, 15, FontWeight.SemiBold);
            Grid.SetColumn(title, 1);
            line.Children.Add(title);
            var count = NewText(
                watched == season.Episodes.Count ? $"✓ all {watched} watched" : watched > 0 ? $"{watched} of {season.Episodes.Count} watched" : Plural(season.Episodes.Count, "episode"),
                12, opacity: 0.6, margin: new Thickness(12, 0));
            count.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(count, 2);
            line.Children.Add(count);

            int seasonIndex = seasons.ToList().IndexOf(season);
            var heading = NewCard(line, "HomeSeason" + seasonIndex, name + (open ? " (open)" : " (closed)"), () =>
            {
                if (!_openSeasons.Remove(season.Path))
                    _openSeasons.Add(season.Path);
                RebuildHome();
            });
            heading.Padding = new Thickness(10, 9);
            heading.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            HomeContent.Children.Add(AsRow(heading));

            if (open)
                HomeContent.Children.Add(BuildEpisodeList(series, season, firstNumber));
        }
    }

    /// <summary>The series' name as a box to type in. An empty box gives the series its folder's name back.</summary>
    private Control BuildNameEditor(SeriesProgress series)
    {
        var box = new TextBox
        {
            Text = series.Name,
            PlaceholderText = series.FolderName ?? series.Name,
            FontSize = 20,
            MinWidth = 320,
            MaxWidth = 460,
            MaxLength = 120,
        };
        AutomationProperties.SetAutomationId(box, "HomeSeriesNameBox");
        AutomationProperties.SetName(box, "Series name");
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                FinishRename(series.Path, save: true);
            }
        };
        _seriesNameBox = box;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(box);
        row.Children.Add(NewButton("Save", "HomeSeriesNameSave", () => FinishRename(series.Path, save: true), primary: true));
        row.Children.Add(NewButton("Cancel", "HomeSeriesNameCancel", () => FinishRename(series.Path, save: false)));

        Dispatcher.UIThread.Post(
            () =>
            {
                box.Focus();
                box.SelectAll();
            },
            DispatcherPriority.Loaded);

        return row;
    }

    private void FinishRename(string seriesPath, bool save)
    {
        string? typed = _seriesNameBox?.Text?.Trim();
        _renamingSeries = false;
        _seriesNameBox = null;
        FocusManager?.Focus(null);

        if (save)
            Home?.RenameSeries(seriesPath, string.IsNullOrEmpty(typed) ? null : typed);

        RebuildHome();
    }

    // ---- arrow keys -----------------------------------------------------------------------------

    private void SelectHomeButton(Button? button, bool show = true)
    {
        if (_homeSelected is { } old)
        {
            old.Classes.Remove("selected");
            old.ClearValue(AutomationProperties.HelpTextProperty);
        }

        _homeSelected = button;
        _homeSelectedId = button is null ? null : AutomationProperties.GetAutomationId(button);

        if (button is null)
            return;

        button.Classes.Add("selected");
        AutomationProperties.SetHelpText(button, "selected");
        if (show)
            button.BringIntoView();
    }

    /// <summary>
    /// Left, right, up and down move over the cards, rows and buttons as they lie on the screen;
    /// Enter then does what a click on that one would. The first arrow starts at the top left.
    /// </summary>
    private bool MoveHomeSelection(Key key)
    {
        var buttons = HomeContent.GetVisualDescendants().OfType<Button>()
            .Where(button => button.IsEffectivelyVisible && button.IsEffectivelyEnabled)
            .Select(button => (Button: button, Box: button.TranslatePoint(default, HomeContent) is { } origin ? new Rect(origin, button.Bounds.Size) : default))
            .Where(entry => entry.Box.Width > 0 && entry.Box.Height > 0)
            .ToList();

        if (buttons.Count == 0)
            return false;

        var current = buttons.FirstOrDefault(entry => ReferenceEquals(entry.Button, _homeSelected));
        if (current.Button is null)
        {
            SelectHomeButton(buttons.OrderBy(entry => Math.Round(entry.Box.Top / 8)).ThenBy(entry => entry.Box.Left).First().Button);
            return true;
        }

        Rect from = current.Box;
        Button? target = null;

        if (key is Key.Left or Key.Right)
        {
            bool right = key == Key.Right;
            target = buttons
                .Where(entry => !ReferenceEquals(entry.Button, current.Button)
                    && entry.Box.Top < from.Bottom && entry.Box.Bottom > from.Top
                    && (right ? entry.Box.Center.X > from.Center.X + 1 : entry.Box.Center.X < from.Center.X - 1))
                .OrderBy(entry => Math.Abs(entry.Box.Center.X - from.Center.X))
                .Select(entry => entry.Button)
                .FirstOrDefault();
        }
        else
        {
            bool down = key == Key.Down;
            var beyond = buttons
                .Where(entry => down ? entry.Box.Top >= from.Bottom - 1 : entry.Box.Bottom <= from.Top + 1)
                .ToList();

            if (beyond.Count > 0)
            {
                // The nearest row in that direction, then the one in it closest to straight above or below.
                double nearest = down ? beyond.Min(entry => entry.Box.Top) : beyond.Max(entry => entry.Box.Bottom);
                target = beyond
                    .Where(entry => Math.Abs((down ? entry.Box.Top : entry.Box.Bottom) - nearest) <= 8)
                    .OrderBy(entry => Math.Abs(entry.Box.Center.X - from.Center.X))
                    .First().Button;
            }
        }

        if (target is not null)
            SelectHomeButton(target);

        return true; // an arrow at the edge stays where it is; the key is still the library's
    }

    private Control BuildEpisodeList(SeriesProgress series, SeasonProgress season, int firstNumber)
    {
        string? continuePath = series.PlayPoint?.Episode.Path;
        var list = AsRow(new StackPanel { Margin = new Thickness(0, 0, 0, 8) });

        for (int i = 0; i < season.Episodes.Count; i++)
        {
            var episode = season.Episodes[i];
            bool isNext = string.Equals(episode.Path, continuePath, StringComparison.OrdinalIgnoreCase);

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,Auto") };
            grid.Children.Add(NewGlyph(
                episode.InProgress ? "" : episode.Watched ? "" : string.Empty,
                12,
                opacity: 0.9,
                brush: episode.InProgress ? Brushes.White : null));

            var title = NewText($"{i + 1}. {ShortTitle(series, episode)}", 14, isNext ? FontWeight.SemiBold : FontWeight.Normal, opacity: episode.Watched && !episode.InProgress ? 0.6 : 1);
            Grid.SetColumn(title, 1);
            grid.Children.Add(title);

            var state = NewText(
                episode.InProgress ? TimeLeft(episode.RemainingSeconds) : episode.Watched ? "Watched" : string.Empty,
                12, opacity: 0.6, margin: new Thickness(12, 0));
            state.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(state, 2);
            grid.Children.Add(state);

            Control content = grid;
            if (episode.InProgress)
            {
                // A thin bar under the row: how far in the viewer is.
                var track = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(Color.Parse("#30FFFFFF")), Margin = new Thickness(26, 5, 12, 0) };
                var fill = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = AccentBrush, HorizontalAlignment = HorizontalAlignment.Left };
                track.Child = fill;
                double fraction = episode.Fraction;
                track.SizeChanged += (_, e) => fill.Width = Math.Max(3, e.NewSize.Width * fraction);

                var both = new StackPanel();
                both.Children.Add(grid);
                both.Children.Add(track);
                content = both;
            }

            string spoken = episode.Title + (episode.InProgress ? " (in progress)" : episode.Watched ? " (watched)" : string.Empty);
            var row = NewCard(content, "HomeEpisode" + (firstNumber + i), spoken, () => Home?.Play(episode.Path));
            row.Padding = new Thickness(10, 7);
            row.CornerRadius = new CornerRadius(6);
            row.HorizontalAlignment = HorizontalAlignment.Stretch;
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            list.Children.Add(row);
        }

        return list;
    }

    // ---- pieces -----------------------------------------------------------------------------

    private Control BuildThumb(SeriesProgress series, double width, double height, double? fraction, string? badge, bool playGlyph)
    {
        var grid = new Grid { Width = width, Height = height };

        grid.Children.Add(new Border
        {
            Background = PlaceholderBrush,
            CornerRadius = new CornerRadius(10),
            Child = new TextBlock
            {
                Text = Initials(series.Name),
                FontSize = height * 0.3,
                FontWeight = FontWeight.Bold,
                Opacity = 0.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });

        if (!string.IsNullOrEmpty(series.PosterPath))
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            grid.Children.Add(new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = image });
            LoadPoster(series.PosterPath, image);
        }

        if (playGlyph)
        {
            grid.Children.Add(new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(22),
                Background = new SolidColorBrush(Color.Parse("#B0101014")),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "",
                    FontFamily = IconFont,
                    FontSize = 18,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            });
        }

        if (badge is not null)
        {
            grid.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.Parse("#D8101014")),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 2),
                Margin = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = badge, FontSize = 11, FontWeight = FontWeight.SemiBold },
            });
        }

        if (fraction is { } part)
        {
            double trackWidth = width - 16;
            grid.Children.Add(new Border
            {
                Height = 4,
                Width = trackWidth,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Color.Parse("#70000000")),
                Margin = new Thickness(8, 0, 8, 8),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Child = new Border
                {
                    Height = 4,
                    Width = Math.Max(4, trackWidth * Math.Clamp(part, 0, 1)),
                    CornerRadius = new CornerRadius(2),
                    Background = AccentBrush,
                    HorizontalAlignment = HorizontalAlignment.Left,
                },
            });
        }

        return grid;
    }

    /// <summary>Decodes a poster off the UI thread, once; later cards get the same bitmap.</summary>
    private void LoadPoster(string path, Image image)
    {
        if (_posters.TryGetValue(path, out var known))
        {
            image.Source = known;
            return;
        }

        Task.Run(() =>
        {
            Bitmap? bitmap = null;
            try
            {
                using var stream = File.OpenRead(path);
                bitmap = Bitmap.DecodeToWidth(stream, PosterDecodeWidth, BitmapInterpolationMode.MediumQuality);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Poster '" + path + "' could not be read: " + ex.Message);
            }

            Dispatcher.UIThread.Post(() =>
            {
                _posters[path] = bitmap;
                image.Source = bitmap;
            });
        });
    }

    private void AddHeading(string text)
        => HomeContent.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Opacity = 0.9,
            Margin = new Thickness(8, 14, 8, 2),
        });

    private static WrapPanel NewCardPanel() => new() { ItemSpacing = 6, LineSpacing = 8 };

    private static TextBlock NewText(string text, double size, FontWeight weight = FontWeight.Normal, double opacity = 1, Thickness margin = default)
        => new()
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            Opacity = opacity,
            Margin = margin,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

    private static TextBlock NewGlyph(string glyph, double size, double opacity = 1, IBrush? brush = null)
    {
        var text = new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = size,
            Opacity = opacity,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (brush is not null)
            text.Foreground = brush;

        return text;
    }

    private static Button NewCard(Control content, string automationId, string name, Action clicked)
    {
        var button = new Button { Content = content };
        button.Classes.Add("card");
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => clicked();
        return button;
    }

    private static Button NewButton(string label, string automationId, Action clicked, bool primary = false)
    {
        var button = new Button { Content = label };
        button.Classes.Add("home");
        if (primary)
            button.Classes.Add("primary");
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += (_, _) => clicked();
        return button;
    }

    /// <summary>"Season 2 · Episode title" inside a series with seasons, otherwise the episode's title alone.</summary>
    private static string EpisodeLabel(SeriesProgress series, EpisodeProgress episode)
        => episode.SeasonName.Length > 0 && series.Seasons.Count > 1
            ? episode.SeasonName + " · " + ShortTitle(series, episode)
            : ShortTitle(series, episode);

    /// <summary>
    /// The episode's title without the series' name in front: under the heading "Dragon Ball Z",
    /// "S01 E001 - The New Threat" says everything "Dragon Ball Z - S01 E001 - The New Threat" does.
    /// </summary>
    private static string ShortTitle(SeriesProgress series, EpisodeProgress episode)
    {
        string title = episode.Title;
        string seriesName = (series.FolderName ?? series.Name).Split(" · ")[0]; // file names follow the folder, not a name given later

        if (seriesName.Length < 2 || !title.StartsWith(seriesName, StringComparison.OrdinalIgnoreCase))
            return title;

        string rest = title[seriesName.Length..].TrimStart(' ', '-', '–', '—', '.', '_', ':');
        if (rest.Length == 0)
            return title;

        // "Show - 07" leaves only the number: say what it is.
        return rest.All(char.IsDigit) ? "Episode " + rest.TrimStart('0').PadLeft(1, '0') : rest;
    }

    private static string Summary(SeriesProgress series)
    {
        int seasons = series.Seasons.Count(season => season.Name.Length > 0);
        string text = Plural(series.Episodes.Count, "episode");
        if (seasons > 1)
            text += " · " + Plural(seasons, "season");

        int watched = series.WatchedCount;
        if (series.Finished)
            text += " · all watched";
        else if (watched > 0)
            text += $" · {watched} watched";

        return text;
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    private static string TimeLeft(double seconds)
    {
        if (seconds <= 0)
            return "In progress";

        int minutes = (int)Math.Ceiling(seconds / 60);
        return minutes >= 60 ? $"{minutes / 60} h {minutes % 60} min left" : $"{minutes} min left";
    }

    private static string Initials(string name)
    {
        var letters = name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => char.IsLetterOrDigit(word[0]))
            .Take(3)
            .Select(word => char.ToUpperInvariant(word[0]));

        return new string(letters.ToArray());
    }

    // ---- input ------------------------------------------------------------------------------

    private void OnHomeBackClicked(object? sender, RoutedEventArgs e) => CloseSeriesPage();

    private void OnHomeAddFolderClicked(object? sender, RoutedEventArgs e) => Home?.AddFolder();

    private void OnHomeOpenClicked(object? sender, RoutedEventArgs e) => Home?.OpenFile();

    private void OnHomeSearchChanged(object? sender, TextChangedEventArgs e)
    {
        string query = HomeSearchBox.Text ?? string.Empty;
        if (query == _homeQuery)
            return;

        _homeQuery = query;
        if (HomeView.IsVisible)
            RebuildHome();
    }

    /// <summary>The library's own keys. Returns true when the key was used.</summary>
    private bool HandleHomeKey(KeyEventArgs e)
    {
        if (SettingsCard.IsVisible)
            return false; // the settings card is on top; Esc closes it

        bool typing = e.Source is TextBox;

        if (e.Key == Key.Escape && _renamingSeries && _seriesPagePath is not null)
        {
            FinishRename(_seriesPagePath, save: false);
            return true;
        }

        if (e.Key == Key.Escape)
        {
            if (typing && !string.IsNullOrEmpty(HomeSearchBox.Text))
                HomeSearchBox.Text = string.Empty;
            else if (typing)
                FocusManager?.Focus(null);
            else if (_seriesPagePath is not null)
                CloseSeriesPage();
            else
                return false;

            return true;
        }

        if (typing)
            return false;

        bool control = e.KeyModifiers == KeyModifiers.Control;

        if ((control && e.Key == Key.F) || (e.KeyModifiers == KeyModifiers.None && e.Key == Key.OemQuestion))
        {
            if (!HomeSearchBox.IsVisible)
                return false;

            HomeSearchBox.Focus();
            return true;
        }

        if (e.KeyModifiers != KeyModifiers.None)
            return false;

        if (e.Key == Key.Back && _seriesPagePath is not null)
        {
            CloseSeriesPage();
            return true;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            return MoveHomeSelection(e.Key);

        if (e.Key == Key.Enter && _homeSelected is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } chosen)
        {
            chosen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return true;
        }

        if (e.Key == Key.Enter)
        {
            // Enter does the obvious thing: this series' Play button, or the first "Continue watching" card.
            var series = _seriesPagePath is not null
                ? _home.Series.FirstOrDefault(entry => string.Equals(entry.Path, _seriesPagePath, StringComparison.OrdinalIgnoreCase))
                : _home.Series
                    .Where(entry => entry.Continue is not null)
                    .OrderByDescending(entry => entry.LastActivityUtc, StringComparer.Ordinal)
                    .FirstOrDefault();

            if (series?.PlayPoint is not { } point)
                return false;

            Home?.Play(point.Episode.Path);
            return true;
        }

        return false;
    }
}
