using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using OffPlay.Engine;

namespace OffPlay.Droid;

/// <summary>
/// The player: the video fills the screen, and a tap brings up the controls over it. This file
/// builds the screen and handles touch; PlayerActivity.Flow.cs is the playback (the folder,
/// resume, skips, Up next), the same rules as the Windows player.
/// </summary>
[Activity(
    Name = "app.offplay.player.PlayerActivity",
    Label = "OffPlay",
    Exported = true,
    Theme = "@style/OffPlayPlayerTheme",
    LaunchMode = LaunchMode.SingleTask,
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard | ConfigChanges.Navigation)]
[IntentFilter(
    [Intent.ActionView],
    Categories = [Intent.CategoryDefault],
    DataMimeType = "video/*")]
public sealed partial class PlayerActivity : Activity
{
    public const string PathExtra = "path";

    private const int ControlsTimeoutMs = 3500;
    private const int PollMs = 250;

    private MpvPlayer? _player;
    private VideoSurface? _surface;
    private Handler _handler = null!;
    private bool _destroyed;
    private bool _polling;

    // controls
    private FrameLayout _root = null!;
    private FrameLayout _controls = null!;
    private TextView _titleText = null!;
    private TextView _detailText = null!;
    private TextView _positionText = null!;
    private TextView _durationText = null!;
    private SeekBar _seek = null!;
    private IconView _playPause = null!;
    private IconView _previous = null!;
    private IconView _next = null!;
    private ProgressBar _spinner = null!;
    private bool _controlsVisible;
    private long _hideControlsAt;
    private bool _dragging;
    private readonly List<View> _tapExtras = [];

    // floating pieces that live outside the controls
    private TextView _skipButton = null!;
    private LinearLayout _upNextCard = null!;
    private TextView _upNextCountdown = null!;
    private TextView _upNextName = null!;
    private TextView _upNextPlay = null!;
    private TextView _upNextCancel = null!;
    private LinearLayout _toast = null!;
    private TextView _toastText = null!;
    private TextView _toastAction = null!;
    private long _toastUntil;
    private Action? _toastOnAction;
    private TextView _seekHint = null!;
    private long _seekHintUntil;
    private LinearLayout _messageCard = null!;
    private TextView _messageTitle = null!;
    private TextView _messageText = null!;
    private LinearLayout _messageButtons = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        AppLog.Init(this);
        _handler = new Handler(Looper.MainLooper!);

        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        BuildScreen();
        HideSystemBars();
        _spinner.Visibility = ViewStates.Visible;

        // The store, the engine and the folder take seconds on a slow phone: they are opened off
        // the screen's thread, which keeps answering touches meanwhile (Android closes an app
        // whose screen does not answer within 5 s).
        var context = ApplicationContext!;
        var intent = Intent;
        int token = ++_openToken;
        Task.Run(() =>
        {
            AppServices.Init(context);
            MpvPlayer? player = null;
            Exception? failure = null;
            try
            {
                player = AndroidEngine.Create(context);
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            string? path = player is null ? null : PathFromIntent(intent);
            var plan = path is null ? null : Prepare(path);
            RunOnUiThread(() => StartPlayer(player, failure, plan, token));
        });
    }

    private void StartPlayer(MpvPlayer? player, Exception? failure, OpenPlan? plan, int token)
    {
        if (_destroyed)
        {
            player?.Dispose(); // closed while it was starting
            return;
        }

        if (player is null)
        {
            _spinner.Visibility = ViewStates.Gone;
            AppLog.Info("Engine could not start: " + failure);
            ShowMessage("The player could not start", failure?.Message ?? "", ("Back", Finish));
            return;
        }

        _player = player;
        _player.FileLoaded += (_, _) => OnUi(OnFileLoaded);
        _player.EndReached += (_, _) => OnUi(OnEndReached);
        _player.LoadFailed += (_, _) => OnUi(OnLoadFailed);
        _player.PauseChanged += (_, _) => OnUi(UpdatePlayPause);
        _surface?.PlayerReady();

        if (token != _openToken)
        {
            // Another video came in meanwhile: it plays instead (or will, once read).
            if (_session is not null)
                LoadCurrent();
            return;
        }

        if (plan is not null)
        {
            Start(plan);
        }
        else
        {
            _spinner.Visibility = ViewStates.Gone;
            ShowMessage("Nothing to play", "This video could not be found on the phone.", ("Back", Finish));
        }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Task.Run(() =>
        {
            // A gallery link is looked up in the phone's media index: not on the screen's thread.
            if (PathFromIntent(intent) is not { } path)
                return;
            OnUi(() =>
            {
                SaveCurrentPosition();
                Open(path);
            });
        });
    }

    protected override void OnResume()
    {
        base.OnResume();
        HideSystemBars();
        StartPolling();
    }

    protected override void OnPause()
    {
        base.OnPause();
        SaveCurrentPosition();
        // Like any video app: leaving the screen pauses; coming back shows the controls to go on.
        if (_player is { HasMedia: true, IsPaused: false } player)
        {
            try { player.Pause(); } catch (MpvException) { }
        }
        _polling = false;
        _handler.RemoveCallbacksAndMessages(null);
    }

    protected override void OnDestroy()
    {
        _destroyed = true;
        StopDetection();
        StopRecapSearch();
        _handler.RemoveCallbacksAndMessages(null);
        _surface?.Detach();
        _player?.Dispose();
        _player = null;
        AppLog.Info("Player closed.");
        base.OnDestroy();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus)
            HideSystemBars();
    }

    private void OnUi(Action action)
    {
        if (_destroyed)
            return;
        RunOnUiThread(() =>
        {
            if (!_destroyed)
                action();
        });
    }

    /// <summary>A path from the browser, or a video opened from a file manager or the gallery.</summary>
    private string? PathFromIntent(Intent? intent)
    {
        if (intent?.GetStringExtra(PathExtra) is { } path)
            return File.Exists(path) ? path : null;

        if (intent?.Data is not { } uri)
            return null;

        if (uri.Scheme == "file" && uri.Path is { } filePath && File.Exists(filePath))
            return filePath;

        // content:// — the folder matters for the playlist, so the file's real path is looked up.
        try
        {
            using var cursor = ContentResolver!.Query(uri, ["_data"], null, null, null);
            if (cursor is not null && cursor.MoveToFirst())
            {
                string? data = cursor.GetString(0);
                if (data is not null && File.Exists(data))
                    return data;
            }
        }
        catch (Exception ex)
        {
            AppLog.Info($"Open with: no path for {uri}: {ex.Message}");
        }

        AppLog.Info($"Open with: cannot play {uri} (no file path).");
        return null;
    }

    private void HideSystemBars()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
                Window!.SetDecorFitsSystemWindows(false); // from Android 15 apps are edge to edge anyway
            if (Window!.InsetsController is { } insets)
            {
                insets.Hide(WindowInsets.Type.SystemBars());
                insets.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            }
        }
        else
        {
#pragma warning disable CA1422, CS0618 // the pre-Android 11 way, used only there
            Window!.DecorView.SystemUiVisibility = (StatusBarVisibility)(SystemUiFlags.ImmersiveSticky
                | SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation | SystemUiFlags.LayoutStable
                | SystemUiFlags.LayoutHideNavigation | SystemUiFlags.LayoutFullscreen);
#pragma warning restore CA1422, CS0618
        }
    }

    // ---- screen ----------------------------------------------------------------------------

    private void BuildScreen()
    {
        _root = new FrameLayout(this);
        _root.SetBackgroundColor(Android.Graphics.Color.Black);

        var video = new SurfaceView(this) { ContentDescription = "Video" };
        _surface = new VideoSurface(() => _player);
        video.Holder!.AddCallback(_surface);
        _root.AddView(video, Ui.Frame(Ui.Match, Ui.Match, GravityFlags.Center));

        // Taps on the picture: one shows or hides the controls; two on a side jump 10 s.
        // Swipes: sideways seeks, up and down sets the volume (right) or brightness (left).
        var touch = new View(this) { ContentDescription = "Video area" };
        var gestures = new GestureDetector(this, new Gestures(this));
        touch.Touch += (_, e) =>
        {
            MotionEvent motion = e.Event!;
            if (TrackSwipe(motion, out bool began))
            {
                if (began)
                {
                    // The touch became a swipe: it is no tap, so the tap detector forgets it.
                    MotionEvent cancel = MotionEvent.Obtain(motion)!;
                    cancel.Action = MotionEventActions.Cancel;
                    gestures.OnTouchEvent(cancel);
                    cancel.Recycle();
                }
            }
            else
            {
                gestures.OnTouchEvent(motion);
            }

            e.Handled = true;
        };
        _root.AddView(touch, Ui.Frame(Ui.Match, Ui.Match, GravityFlags.Center));

        _spinner = new ProgressBar(this) { Indeterminate = true, Visibility = ViewStates.Gone };
        _root.AddView(_spinner, Ui.Frame(Ui.Dp(this, 56), Ui.Dp(this, 56), GravityFlags.Center));

        _seekHint = Ui.Label(this, "", 18, Ui.Text, bold: true);
        _seekHint.Background = Ui.Rounded(Ui.Scrim, Ui.Dp(this, 24));
        _seekHint.SetPadding(Ui.Dp(this, 18), Ui.Dp(this, 8), Ui.Dp(this, 18), Ui.Dp(this, 8));
        _seekHint.Visibility = ViewStates.Gone;
        _root.AddView(_seekHint, Ui.Frame(Ui.Wrap, Ui.Wrap, GravityFlags.Center));
        BuildSwipePanel();

        BuildControls();
        BuildFloatingPieces();
        SetContentView(_root);
        ShowControls();
    }

    private void BuildControls()
    {
        int edge = Ui.Dp(this, 24);
        _controls = new FrameLayout(this);
        _controls.Background = new GradientDrawable(GradientDrawable.Orientation.TopBottom!,
            [Android.Graphics.Color.Argb(170, 0, 0, 0), Android.Graphics.Color.Argb(40, 0, 0, 0), Android.Graphics.Color.Argb(190, 0, 0, 0)]);

        // top: back, title, settings
        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        top.SetPadding(edge - Ui.Dp(this, 8), Ui.Dp(this, 12), edge - Ui.Dp(this, 8), 0);
        var back = MakeIcon(Droid.Icon.Back, "Back");
        back.Click += (_, _) => Finish();
        top.AddView(back, Square(48));
        var titles = new LinearLayout(this) { Orientation = Orientation.Vertical };
        titles.SetPadding(Ui.Dp(this, 8), 0, Ui.Dp(this, 8), 0);
        _titleText = Ui.Label(this, "", 18, Ui.Text, bold: true);
        _titleText.SetSingleLine(true);
        _titleText.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        _detailText = Ui.Label(this, "", 13, Ui.Muted);
        _detailText.SetSingleLine(true);
        titles.AddView(_titleText);
        titles.AddView(_detailText);
        top.AddView(titles, new LinearLayout.LayoutParams(0, Ui.Wrap, 1));
        var settings = MakeIcon(Droid.Icon.Settings, "Settings");
        settings.Click += (_, _) => ShowSettings();
        _tapExtras.Add(back);
        _tapExtras.Add(settings);
        top.AddView(settings, Square(48));
        _controls.AddView(top, Ui.Frame(Ui.Match, Ui.Wrap, GravityFlags.Top));

        // centre: previous, back 10, play/pause, forward 10, next
        var centre = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        centre.SetGravity(GravityFlags.Center);
        _previous = MakeIcon(Droid.Icon.Previous, "Previous episode");
        _previous.Click += (_, _) => { PlayPrevious(); ShowControls(); };
        var back10 = MakeIcon(Droid.Icon.Back10, "Back 10 seconds");
        back10.Click += (_, _) => { SeekBy(-10); ShowControls(); };
        _playPause = MakeIcon(Droid.Icon.Pause, "Pause");
        _playPause.Click += (_, _) => { TogglePause(); ShowControls(); };
        var forward10 = MakeIcon(Droid.Icon.Forward10, "Forward 10 seconds");
        forward10.Click += (_, _) => { SeekBy(10); ShowControls(); };
        _tapExtras.Add(back10);
        _tapExtras.Add(forward10);
        _next = MakeIcon(Droid.Icon.Next, "Next episode");
        _next.Click += (_, _) => { PlayNext(auto: false); ShowControls(); };
        foreach (var (view, size) in new (View, int)[] { (_previous, 56), (back10, 56), (_playPause, 76), (forward10, 56), (_next, 56) })
        {
            var p = Square(size);
            p.LeftMargin = p.RightMargin = Ui.Dp(this, 14);
            centre.AddView(view, p);
        }
        _controls.AddView(centre, Ui.Frame(Ui.Wrap, Ui.Wrap, GravityFlags.Center));

        // bottom: position, timeline, length
        var bottom = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bottom.SetGravity(GravityFlags.CenterVertical);
        bottom.SetPadding(edge, 0, edge, Ui.Dp(this, 16));
        _positionText = Ui.Label(this, "0:00", 14, Ui.Text);
        _positionText.ContentDescription = "Position";
        _durationText = Ui.Label(this, "0:00", 14, Ui.Muted);
        _durationText.ContentDescription = "Length";
        _seek = new SeekBar(this) { Max = 1000, ContentDescription = "Timeline" };
        _seek.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(Ui.Accent);
        _seek.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(Ui.Accent);
        _seek.ProgressBackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Argb(110, 255, 255, 255));
        _seek.StartTrackingTouch += (_, _) => { _dragging = true; ShowControls(); };
        _seek.ProgressChanged += (_, e) =>
        {
            if (e.FromUser && _player is { DurationSeconds: > 0 } p)
                _positionText.Text = Ui.Time(e.Progress / 1000.0 * p.DurationSeconds);
        };
        _seek.StopTrackingTouch += (_, _) =>
        {
            _dragging = false;
            if (_player is { DurationSeconds: > 0 } p)
                SeekTo(_seek.Progress / 1000.0 * p.DurationSeconds, "timeline");
            ShowControls();
        };
        bottom.AddView(_positionText);
        bottom.AddView(_seek, new LinearLayout.LayoutParams(0, Ui.Dp(this, 40), 1));
        bottom.AddView(_durationText);
        _controls.AddView(bottom, Ui.Frame(Ui.Match, Ui.Wrap, GravityFlags.Bottom));

        _root.AddView(_controls, Ui.Frame(Ui.Match, Ui.Match, GravityFlags.Center));
    }

    private void BuildFloatingPieces()
    {
        int edge = Ui.Dp(this, 24);

        _skipButton = Ui.Button(this, "Skip Intro", primary: false);
        _skipButton.Background = Ui.Rounded(Android.Graphics.Color.Argb(230, 245, 245, 250), Ui.Dp(this, 6));
        _skipButton.SetTextColor(Android.Graphics.Color.Black);
        _skipButton.SetPadding(Ui.Dp(this, 22), Ui.Dp(this, 12), Ui.Dp(this, 22), Ui.Dp(this, 12));
        _skipButton.Visibility = ViewStates.Gone;
        _skipButton.Click += (_, _) => PressSkip();
        var skipAt = Ui.Frame(Ui.Wrap, Ui.Wrap, GravityFlags.Bottom | GravityFlags.End);
        skipAt.RightMargin = edge;
        skipAt.BottomMargin = Ui.Dp(this, 84);
        _root.AddView(_skipButton, skipAt);

        _upNextCard = new LinearLayout(this) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
        _upNextCard.Background = Ui.Rounded(Android.Graphics.Color.Argb(235, 26, 26, 33), Ui.Dp(this, 12));
        _upNextCard.SetPadding(Ui.Dp(this, 18), Ui.Dp(this, 14), Ui.Dp(this, 18), Ui.Dp(this, 14));
        _upNextCountdown = Ui.Label(this, "Up next", 13, Ui.Muted, bold: true);
        _upNextCountdown.ContentDescription = "Up next countdown";
        _upNextName = Ui.Label(this, "", 16, Ui.Text, bold: true);
        _upNextName.SetMaxLines(2);
        _upNextName.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        var upNextButtons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        upNextButtons.SetPadding(0, Ui.Dp(this, 12), 0, 0);
        _upNextPlay = Ui.Button(this, "Play now", primary: true);
        _upNextPlay.Click += (_, _) => PlayNext(auto: true);
        _upNextCancel = Ui.Button(this, "Cancel", primary: false);
        _upNextCancel.Click += (_, _) => CancelUpNext();
        upNextButtons.AddView(_upNextPlay);
        var gap = new LinearLayout.LayoutParams(Ui.Wrap, Ui.Wrap) { LeftMargin = Ui.Dp(this, 10) };
        upNextButtons.AddView(_upNextCancel, gap);
        _upNextCard.AddView(_upNextCountdown);
        _upNextCard.AddView(_upNextName, new LinearLayout.LayoutParams(Ui.Dp(this, 280), Ui.Wrap));
        _upNextCard.AddView(upNextButtons);
        var cardAt = Ui.Frame(Ui.Wrap, Ui.Wrap, GravityFlags.Bottom | GravityFlags.End);
        cardAt.RightMargin = edge;
        cardAt.BottomMargin = Ui.Dp(this, 84);
        _root.AddView(_upNextCard, cardAt);

        _toast = new LinearLayout(this) { Orientation = Orientation.Horizontal, Visibility = ViewStates.Gone };
        _toast.SetGravity(GravityFlags.CenterVertical);
        _toast.Background = Ui.Rounded(Android.Graphics.Color.Argb(235, 26, 26, 33), Ui.Dp(this, 22));
        _toast.SetPadding(Ui.Dp(this, 18), Ui.Dp(this, 6), Ui.Dp(this, 8), Ui.Dp(this, 6));
        _toastText = Ui.Label(this, "", 14, Ui.Text);
        _toastText.ContentDescription = "Notice";
        _toastAction = Ui.Label(this, "", 14, Ui.Accent, bold: true);
        _toastAction.SetPadding(Ui.Dp(this, 14), Ui.Dp(this, 8), Ui.Dp(this, 10), Ui.Dp(this, 8));
        _toastAction.Clickable = true;
        _toastAction.Click += (_, _) => { var act = _toastOnAction; HideToast(); act?.Invoke(); };
        _toast.AddView(_toastText);
        _toast.AddView(_toastAction);
        var toastAt = Ui.Frame(Ui.Wrap, Ui.Wrap, GravityFlags.Top | GravityFlags.CenterHorizontal);
        toastAt.TopMargin = Ui.Dp(this, 76);
        _root.AddView(_toast, toastAt);

        _messageCard = new LinearLayout(this) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone, Clickable = true };
        _messageCard.Background = Ui.Rounded(Android.Graphics.Color.Argb(245, 26, 26, 33), Ui.Dp(this, 16));
        _messageCard.SetPadding(Ui.Dp(this, 24), Ui.Dp(this, 20), Ui.Dp(this, 24), Ui.Dp(this, 20));
        _messageTitle = Ui.Label(this, "", 19, Ui.Text, bold: true);
        _messageTitle.ContentDescription = "Message title";
        _messageText = Ui.Label(this, "", 15, Ui.Muted);
        _messageText.SetPadding(0, Ui.Dp(this, 6), 0, 0);
        _messageButtons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _messageButtons.SetPadding(0, Ui.Dp(this, 18), 0, 0);
        _messageCard.AddView(_messageTitle);
        _messageCard.AddView(_messageText, new LinearLayout.LayoutParams(Ui.Dp(this, 360), Ui.Wrap));
        _messageCard.AddView(_messageButtons);
        _root.AddView(_messageCard, Ui.Frame(Ui.Wrap, Ui.Wrap, GravityFlags.Center));
    }

    private IconView MakeIcon(Icon icon, string description) => new(this, icon, description);

    private LinearLayout.LayoutParams Square(int dp) => new(Ui.Dp(this, dp), Ui.Dp(this, dp));

    // ---- showing and hiding ----------------------------------------------------------------

    private void ShowControls()
    {
        _controlsVisible = true;
        _controls.Visibility = ViewStates.Visible;
        _hideControlsAt = SystemClock.UptimeMillis() + ControlsTimeoutMs;
    }

    private void HideControls()
    {
        _controlsVisible = false;
        _controls.Visibility = ViewStates.Gone;
        HideSystemBars();
    }

    private void ToggleControls()
    {
        if (_controlsVisible)
            HideControls();
        else
            ShowControls();
    }

    private void UpdateControlsTimeout()
    {
        bool paused = _player is not { IsPaused: false };
        if (_controlsVisible && !paused && !_dragging && _messageCard.Visibility != ViewStates.Visible
            && SystemClock.UptimeMillis() > _hideControlsAt)
            HideControls();
    }

    private void UpdatePlayPause()
    {
        bool paused = _player?.IsPaused ?? true;
        _playPause.Icon = paused ? Droid.Icon.Play : Droid.Icon.Pause;
        _playPause.ContentDescription = paused ? "Play" : "Pause";
        if (paused)
            ShowControls();
    }

    private void ShowToast(string text, string? action = null, Action? onAction = null, int milliseconds = 5000)
    {
        _toastText.Text = text;
        _toastAction.Text = action ?? "";
        _toastAction.ContentDescription = action ?? "";
        _toastAction.Visibility = action is null ? ViewStates.Gone : ViewStates.Visible;
        _toastOnAction = onAction;
        _toast.Visibility = ViewStates.Visible;
        _toastUntil = SystemClock.UptimeMillis() + milliseconds;
    }

    private void HideToast()
    {
        _toast.Visibility = ViewStates.Gone;
        _toastOnAction = null;
    }

    private void ShowSeekHint(string text)
    {
        _seekHint.Text = text;
        _seekHint.Visibility = ViewStates.Visible;
        _seekHintUntil = SystemClock.UptimeMillis() + 700;
    }

    private void ShowMessage(string title, string text, params (string Label, Action OnClick)[] buttons)
    {
        _messageTitle.Text = title;
        _messageText.Text = text;
        _messageText.Visibility = string.IsNullOrEmpty(text) ? ViewStates.Gone : ViewStates.Visible;
        _messageButtons.RemoveAllViews();
        for (int i = 0; i < buttons.Length; i++)
        {
            var (label, onClick) = buttons[i];
            var button = Ui.Button(this, label, primary: i == 0);
            button.Click += (_, _) => { HideMessage(); onClick(); };
            var p = new LinearLayout.LayoutParams(Ui.Wrap, Ui.Wrap) { LeftMargin = i == 0 ? 0 : Ui.Dp(this, 10) };
            _messageButtons.AddView(button, p);
        }
        _messageCard.Visibility = ViewStates.Visible;
        ShowControls();
        AppLog.Info($"Message: {title}" + (string.IsNullOrEmpty(text) ? "" : $" — {text}"));
    }

    private void HideMessage() => _messageCard.Visibility = ViewStates.Gone;

    private void UpdateTransients()
    {
        long now = SystemClock.UptimeMillis();
        if (_toast.Visibility == ViewStates.Visible && now > _toastUntil)
            HideToast();
        if (_seekHint.Visibility == ViewStates.Visible && now > _seekHintUntil)
            _seekHint.Visibility = ViewStates.Gone;
        UpdateSwipePanel();
    }

    private sealed class Gestures(PlayerActivity activity) : GestureDetector.SimpleOnGestureListener
    {
        public override bool OnDown(MotionEvent e) => true;

        public override bool OnSingleTapConfirmed(MotionEvent e)
        {
            activity.ToggleControls();
            return true;
        }

        public override bool OnDoubleTap(MotionEvent e)
        {
            float third = activity._root.Width / 3f;
            if (e.GetX() < third)
                activity.SeekBy(-10);
            else if (e.GetX() > third * 2)
                activity.SeekBy(10);
            else
                activity.TogglePause();
            return true;
        }
    }
}
