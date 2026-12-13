using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using Android.Window;
using OffPlay.Core.Playlists;
using OffPlay.Store;

namespace OffPlay.Droid;

/// <summary>
/// The first screen: what you were watching, then the phone's folders. Opening a video plays it
/// and every episode after it in that folder, as on Windows.
/// </summary>
[Activity(
    Name = "app.offplay.player.MainActivity",
    Label = "OffPlay",
    MainLauncher = true,
    Exported = true,
    Theme = "@style/OffPlayTheme",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public sealed class MainActivity : Activity
{
    public const string FolderExtra = "folder";
    private const string Preferences = "offplay";
    private const string LastFolderKey = "last_folder";
    private const int StoragePermissionRequest = 1;

    private LinearLayout _rows = null!;
    private ScrollView _scroll = null!;
    private TextView _title = null!;
    private TextView _subtitle = null!;
    private IconView _up = null!;
    private string? _folder;
    private BackCallback? _backCallback;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        AppLog.Init(this);
        AppLog.Info($"Browser started (Android {Build.VERSION.Release}, API {(int)Build.VERSION.SdkInt}, {Build.Model}).");

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetBackgroundColor(Ui.Background);
        root.SetFitsSystemWindows(true);

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetPadding(Ui.Dp(this, 8), Ui.Dp(this, 12), Ui.Dp(this, 16), Ui.Dp(this, 12));

        _up = new IconView(this, Icon.Back, "Up one folder");
        _up.Click += (_, _) => GoUp();
        header.AddView(_up, new LinearLayout.LayoutParams(Ui.Dp(this, 48), Ui.Dp(this, 48)));

        var titles = new LinearLayout(this) { Orientation = Orientation.Vertical };
        titles.SetPadding(Ui.Dp(this, 8), 0, 0, 0);
        _title = Ui.Label(this, "OffPlay", 22, Ui.Text, bold: true);
        _title.SetSingleLine(true);
        _title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        _subtitle = Ui.Label(this, "", 13, Ui.Muted);
        _subtitle.SetSingleLine(true);
        _subtitle.Ellipsize = Android.Text.TextUtils.TruncateAt.Start;
        titles.AddView(_title);
        titles.AddView(_subtitle);
        header.AddView(titles, new LinearLayout.LayoutParams(0, Ui.Wrap, 1));
        root.AddView(header, new LinearLayout.LayoutParams(Ui.Match, Ui.Wrap));

        _scroll = new ScrollView(this);
        _rows = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _rows.SetPadding(0, 0, 0, Ui.Dp(this, 24));
        _scroll.AddView(_rows, new FrameLayout.LayoutParams(Ui.Match, Ui.Wrap));
        root.AddView(_scroll, new LinearLayout.LayoutParams(Ui.Match, 0, 1));

        SetContentView(root);

        _folder = Intent?.GetStringExtra(FolderExtra)
            ?? savedInstanceState?.GetString(LastFolderKey)
            ?? GetSharedPreferences(Preferences, FileCreationMode.Private)!.GetString(LastFolderKey, null);
        if (_folder is not null && !Directory.Exists(_folder))
            _folder = null;
    }

    /// <summary>The player's "Back to folders" names the folder to show.</summary>
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent?.GetStringExtra(FolderExtra) is { } folder && Directory.Exists(folder))
            _folder = folder;   // OnResume shows it
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.PutString(LastFolderKey, _folder);
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (HasStorageAccess())
            Show(_folder);
        else
            ShowAccessRequest();
    }

    // ---- storage access --------------------------------------------------------------------

    private bool HasStorageAccess()
        => OperatingSystem.IsAndroidVersionAtLeast(30)
            ? Android.OS.Environment.IsExternalStorageManager
            : CheckSelfPermission(Manifest.Permission.ReadExternalStorage) == Permission.Granted;

    private void ShowAccessRequest()
    {
        SetHeader("OffPlay", "Your videos stay on this phone", canGoUp: false);
        _rows.RemoveAllViews();

        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        box.SetPadding(Ui.Dp(this, 24), Ui.Dp(this, 32), Ui.Dp(this, 24), 0);
        box.AddView(Ui.Label(this, "Let OffPlay read your video folders", 20, Ui.Text, bold: true));
        var why = Ui.Label(this,
            "OffPlay plays a folder of episodes one after another, so it needs to see the folders themselves. " +
            "It reads them where they are, copies nothing, and has no internet access.",
            15, Ui.Muted);
        why.SetPadding(0, Ui.Dp(this, 12), 0, Ui.Dp(this, 24));
        box.AddView(why);

        var allow = Ui.Button(this, "Allow access", primary: true);
        allow.Click += (_, _) => RequestStorageAccess();
        box.AddView(allow, new LinearLayout.LayoutParams(Ui.Wrap, Ui.Wrap));
        _rows.AddView(box);
        AppLog.Info("Browser: asking for storage access.");
    }

    private void RequestStorageAccess()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            try
            {
                StartActivity(new Intent(
                    Android.Provider.Settings.ActionManageAppAllFilesAccessPermission,
                    Android.Net.Uri.Parse("package:" + PackageName)));
            }
            catch (ActivityNotFoundException)
            {
                StartActivity(new Intent(Android.Provider.Settings.ActionManageAllFilesAccessPermission));
            }
        }
        else
        {
            RequestPermissions([Manifest.Permission.ReadExternalStorage], StoragePermissionRequest);
        }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (HasStorageAccess())
            Show(_folder);
    }

    // ---- folders ---------------------------------------------------------------------------

    private static IReadOnlyList<string> StorageRoots(Context context)
    {
        var roots = new List<string>();
        string? primary = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath;
        if (primary is not null)
            roots.Add(primary);

        // Memory cards: the app's own folder on each volume, cut back to the volume.
        foreach (var dir in context.GetExternalFilesDirs(null) ?? [])
        {
            string? path = dir?.AbsolutePath;
            int at = path?.IndexOf("/Android/data/", StringComparison.Ordinal) ?? -1;
            if (path is not null && at > 0 && !roots.Contains(path[..at]))
                roots.Add(path[..at]);
        }

        return roots;
    }

    private bool IsRoot(string folder) => StorageRoots(this).Contains(folder.TrimEnd('/'));

    /// <summary>One screen of the browser, as read from the disk and the store.</summary>
    private sealed record Listing(
        string? Folder,
        IReadOnlyList<string> Roots,
        IReadOnlyList<(string Path, FileProgress Progress)> Unfinished,
        string[] Subfolders,
        IReadOnlyList<VideoFile> Videos,
        IReadOnlyDictionary<string, FileProgress> Progress,
        string? ReadError);

    private int _showToken;

    /// <summary>
    /// Shows a folder (null: the storage list). The folder is read off the screen's thread, which
    /// must keep answering touches: a big folder on a memory card can take seconds.
    /// </summary>
    private void Show(string? folder)
    {
        _folder = folder;
        GetSharedPreferences(Preferences, FileCreationMode.Private)!.Edit()!.PutString(LastFolderKey, folder)!.Apply();
        UpdateBackHandling();

        // The old list goes at once, so no row of it can be tapped while the new one is read.
        _rows.RemoveAllViews();
        if (folder is null)
            SetHeader("OffPlay", "Pick a folder of episodes", canGoUp: false);
        else
            SetHeader(Path.GetFileName(folder.TrimEnd('/')) is { Length: > 0 } name ? name : folder, folder, canGoUp: true);

        int token = ++_showToken;
        var context = ApplicationContext!;
        Task.Run(() =>
        {
            Listing listing;
            try
            {
                listing = Read(context, folder);
            }
            catch (Exception ex)
            {
                listing = new Listing(folder, [], [], [], [], new Dictionary<string, FileProgress>(), ex.Message);
            }

            RunOnUiThread(() =>
            {
                if (token == _showToken && !IsDestroyed)
                    Render(listing);
            });
        });
    }

    private static Listing Read(Context context, string? folder)
    {
        AppServices.Init(context); // first screen: the store opens here, not on the screen's thread
        var noProgress = new Dictionary<string, FileProgress>();

        if (folder is null)
        {
            var recent = AppServices.Use(database => new LibraryRepository(database).GetRecent(6), []);
            var unfinished = recent
                .Where(e => e.WatchedUtc is null && e.ResumeSeconds >= 5 && File.Exists(e.Path))
                .Take(3)
                .Select(e => (e.Path, new FileProgress(false, e.ResumeSeconds, e.DurationSeconds)))
                .ToList();
            return new Listing(null, StorageRoots(context), unfinished, [], [], noProgress, null);
        }

        try
        {
            string[] subfolders = Directory.GetDirectories(folder)
                .Where(d => !Path.GetFileName(d).StartsWith('.'))
                .OrderBy(d => Path.GetFileName(d), NaturalStringComparer.Instance)
                .ToArray();
            var videos = new PlaylistBuilder().Order(new VideoFileScanner().ScanFolder(folder));
            var progress = videos.Count == 0 ? noProgress : AppServices.Use(
                database => new LibraryRepository(database).GetProgress(videos.Select(v => v.Path).ToList()),
                noProgress);
            return new Listing(folder, [], [], subfolders, videos, progress, null);
        }
        catch (Exception ex)
        {
            return new Listing(folder, [], [], [], [], noProgress, ex.Message);
        }
    }

    private void Render(Listing listing)
    {
        _rows.RemoveAllViews();

        if (AppServices.StoreError is { } error)
            _rows.AddView(Notice("Watch history is off: the data file could not be opened (" + error + ")."));

        if (listing.Folder is not { } folder)
        {
            SetHeader("OffPlay", "Pick a folder of episodes", canGoUp: false);
            if (listing.Unfinished.Count > 0)
            {
                AddSection("Continue watching");
                foreach (var (path, progress) in listing.Unfinished)
                    AddVideoRow(path, DisplayTitle.FromFileName(Path.GetFileName(path)), progress,
                        Path.GetFileName(Path.GetDirectoryName(path)));
            }

            AddSection("On this phone");
            var roots = listing.Roots;
            for (int i = 0; i < roots.Count; i++)
                AddFolderRow(roots[i], i == 0 ? "Phone storage" : "Memory card " + (roots.Count > 2 ? i.ToString() : ""));
            _scroll.ScrollTo(0, 0);
            AppLog.Info("Browser: storage roots shown.");
            return;
        }

        SetHeader(Path.GetFileName(folder.TrimEnd('/')) is { Length: > 0 } name ? name : folder, folder, canGoUp: true);

        if (listing.ReadError is { } readError)
        {
            _rows.AddView(Notice("This folder cannot be read: " + readError));
            AppLog.Info($"Browser: cannot read {folder}: {readError}");
            return;
        }

        foreach (string subfolder in listing.Subfolders)
            AddFolderRow(subfolder, Path.GetFileName(subfolder));

        var videos = listing.Videos;
        if (videos.Count > 0)
        {
            AddSection(videos.Count == 1 ? "1 video" : $"{videos.Count} videos, in playing order");
            foreach (var video in videos)
                AddVideoRow(video.Path, DisplayTitle.FromFileName(video.FileName), listing.Progress.GetValueOrDefault(video.Path));
        }

        if (listing.Subfolders.Length == 0 && videos.Count == 0)
            _rows.AddView(Notice("No videos or folders here."));

        _scroll.ScrollTo(0, 0);
        AppLog.Info($"Browser: {folder} ({listing.Subfolders.Length} folders, {videos.Count} videos).");
    }

    private void SetHeader(string title, string subtitle, bool canGoUp)
    {
        _title.Text = title;
        _subtitle.Text = subtitle;
        _subtitle.Visibility = string.IsNullOrEmpty(subtitle) ? ViewStates.Gone : ViewStates.Visible;
        _up.Visibility = canGoUp ? ViewStates.Visible : ViewStates.Invisible;
    }

    private void AddSection(string text)
    {
        var label = Ui.Label(this, text.ToUpperInvariant(), 12, Ui.Muted, bold: true);
        label.LetterSpacing = 0.08f;
        label.SetPadding(Ui.Dp(this, 20), Ui.Dp(this, 20), Ui.Dp(this, 20), Ui.Dp(this, 6));
        _rows.AddView(label);
    }

    private TextView Notice(string text)
    {
        var label = Ui.Label(this, text, 14, Ui.Muted);
        label.SetPadding(Ui.Dp(this, 20), Ui.Dp(this, 16), Ui.Dp(this, 20), Ui.Dp(this, 16));
        return label;
    }

    private void AddFolderRow(string path, string name)
    {
        var row = Row(Icon.Folder, name, null, null);
        row.ContentDescription = "Folder " + name;
        row.Click += (_, _) => Show(path);
        _rows.AddView(row);
    }

    private void AddVideoRow(string path, string title, FileProgress? progress, string? detail = null)
    {
        string? status = progress switch
        {
            { Watched: true } => "Watched",
            { InProgress: true } p => $"Resume at {Ui.Time(p.ResumeSeconds)}" + (p.DurationSeconds > 0 ? $" of {Ui.Time(p.DurationSeconds)}" : ""),
            _ => null,
        };
        if (detail is not null)
            status = status is null ? detail : $"{detail} · {status}";

        var row = Row(Icon.Video, title, status, progress);
        row.ContentDescription = "Video " + Path.GetFileName(path);
        row.Click += (_, _) => Play(path);
        _rows.AddView(row);
    }

    private LinearLayout Row(Icon icon, string title, string? status, FileProgress? progress)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal, Clickable = true, Focusable = true };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Ui.Dp(this, 16), Ui.Dp(this, 10), Ui.Dp(this, 16), Ui.Dp(this, 10));
        var outValue = new Android.Util.TypedValue();
        Theme!.ResolveAttribute(Android.Resource.Attribute.SelectableItemBackground, outValue, true);
        row.SetBackgroundResource(outValue.ResourceId);

        var iconView = new IconView(this, icon, "") { Clickable = false, Focusable = false, Background = null };
        iconView.ImportantForAccessibility = ImportantForAccessibility.No;
        iconView.Tint = progress is { Watched: true } ? Ui.Watched : icon == Icon.Folder ? Ui.Accent : Ui.Muted;
        row.AddView(iconView, new LinearLayout.LayoutParams(Ui.Dp(this, 40), Ui.Dp(this, 40)));

        var texts = new LinearLayout(this) { Orientation = Orientation.Vertical };
        texts.SetPadding(Ui.Dp(this, 14), 0, 0, 0);
        var name = Ui.Label(this, title, 16, Ui.Text);
        name.SetMaxLines(2);
        name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        texts.AddView(name);

        if (status is not null)
        {
            var line = Ui.Label(this, status, 13, progress is { Watched: true } ? Ui.Watched : Ui.Muted);
            texts.AddView(line);
        }

        if (progress is { InProgress: true } inProgress)
        {
            var bar = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
            {
                Max = 1000,
                Progress = (int)(inProgress.Fraction * 1000),
            };
            bar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Ui.Accent);
            var barParams = new LinearLayout.LayoutParams(Ui.Match, Ui.Dp(this, 4)) { TopMargin = Ui.Dp(this, 6) };
            texts.AddView(bar, barParams);
        }

        row.AddView(texts, new LinearLayout.LayoutParams(0, Ui.Wrap, 1));
        return row;
    }

    private void Play(string path)
    {
        AppLog.Info("Browser: open " + path);
        var intent = new Intent(this, typeof(PlayerActivity));
        intent.PutExtra(PlayerActivity.PathExtra, path);
        StartActivity(intent);
    }

    // ---- back ------------------------------------------------------------------------------

    private void GoUp()
    {
        if (_folder is null)
            return;
        string? parent = IsRoot(_folder) ? null : Path.GetDirectoryName(_folder.TrimEnd('/'));
        Show(parent);
    }

    /// <summary>Back goes up a folder; at the list of storage it leaves the app, as usual.</summary>
    private void UpdateBackHandling()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
            return; // OnBackPressed below

        bool inFolder = _folder is not null;
        if (inFolder && _backCallback is null)
        {
            _backCallback = new BackCallback(GoUp);
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, _backCallback);
        }
        else if (!inFolder && _backCallback is not null)
        {
            OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(_backCallback);
            _backCallback = null;
        }
    }

#pragma warning disable CA1422, CS0672, CS0618 // the pre-Android 13 way, used only there
    public override void OnBackPressed()
    {
        if (_folder is not null)
            GoUp();
        else
            base.OnBackPressed();
    }
#pragma warning restore CA1422, CS0672, CS0618

    private sealed class BackCallback(Action action) : Java.Lang.Object, IOnBackInvokedCallback
    {
        public void OnBackInvoked() => action();
    }
}
