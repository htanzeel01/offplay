using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace OffPlay.Shell.Views;

/// <summary>
/// Transparent owned window glued to the main window's video area. Hosts everything the
/// viewer sees above the embedded libmpv video (which otherwise covers all the main window
/// draws): the control bar, the Up next countdown, the Still watching? prompt, skip buttons
/// and the settings card.
/// </summary>
public partial class OverlayWindow : Window
{
    private DispatcherTimer? _countdownTimer;
    private int _remainingSeconds;
    private Action? _playNowAction;
    private Action? _countdownElapsedAction;
    private Action? _cancelAction;

    public OverlayWindow()
    {
        InitializeComponent();
        InitializeControls();
        InitializeHome();
    }

    /// <summary>True while the Up next or Still watching? card is on screen.</summary>
    public bool IsEndCardVisible => UpNextCard.IsVisible || StillWatchingCard.IsVisible;

    /// <summary>
    /// Up next card with a live countdown (plan: configurable, with Play now and Cancel buttons).
    /// <paramref name="onCountdownElapsed"/> runs when nobody touched anything;
    /// <paramref name="onPlayNow"/> when the viewer pressed the button.
    /// </summary>
    public void ShowUpNext(string nextTitle, int countdownSeconds, Action onCountdownElapsed, Action onPlayNow, Action onCancel, string cancelLabel = "Cancel")
    {
        CancelButton.Content = cancelLabel;
        _playNowAction = onPlayNow;
        _countdownElapsedAction = onCountdownElapsed;
        _cancelAction = onCancel;
        UpNextFileName.Text = nextTitle;
        StillWatchingCard.IsVisible = false;
        UpNextCard.IsVisible = true;
        StartCountdown(countdownSeconds);
    }

    /// <summary>The sleeping-viewer guardrail: nothing advances until the viewer confirms.</summary>
    public void ShowStillWatching(string nextTitle, Action onContinue, Action onStop)
    {
        _playNowAction = onContinue;
        _countdownElapsedAction = null;
        _cancelAction = onStop;
        StillWatchingNextName.Text = "Next: " + nextTitle;
        UpNextCard.IsVisible = false;
        StillWatchingCard.IsVisible = true;
        StopCountdown();
    }

    public void HideCards()
    {
        StopCountdown();
        UpNextCard.IsVisible = false;
        StillWatchingCard.IsVisible = false;
        _playNowAction = null;
        _countdownElapsedAction = null;
        _cancelAction = null;
    }

    /// <summary>Presses the visible end card's main button (Play now / Continue). False when no card is up.</summary>
    public bool ConfirmEndCard()
    {
        if (!IsEndCardVisible)
            return false;

        InvokePlayNow();
        return true;
    }

    /// <summary>Presses the visible end card's Cancel / Stop. False when no card is up.</summary>
    public bool DismissEndCard()
    {
        if (!IsEndCardVisible)
            return false;

        Action? action = _cancelAction;
        HideCards();
        action?.Invoke();
        return true;
    }

    private void StartCountdown(int seconds)
    {
        StopCountdown();

        _remainingSeconds = Math.Max(1, seconds);
        UpdateCountdownText();

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += OnCountdownTick;
        _countdownTimer.Start();
    }

    private void StopCountdown()
    {
        if (_countdownTimer is null)
            return;

        _countdownTimer.Tick -= OnCountdownTick;
        _countdownTimer.Stop();
        _countdownTimer = null;
    }

    private void OnCountdownTick(object? sender, EventArgs e)
    {
        if (--_remainingSeconds > 0)
        {
            UpdateCountdownText();
            return;
        }

        // Countdown elapsed → the next file plays automatically.
        Action? action = _countdownElapsedAction;
        HideCards();
        action?.Invoke();
    }

    private void UpdateCountdownText()
        => UpNextCountdown.Text = $"Playing in {_remainingSeconds}s";

    private void OnPlayNowClicked(object? sender, RoutedEventArgs e)
        => InvokePlayNow();

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
        => DismissEndCard();

    private void InvokePlayNow()
    {
        Action? action = _playNowAction;
        HideCards();
        action?.Invoke();
    }
}
