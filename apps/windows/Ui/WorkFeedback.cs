using System.Windows;
using System.Windows.Threading;

namespace VolturaEarner.Ui;

internal sealed class WorkFeedback : IDisposable
{
    private readonly MainWindow _window;
    private readonly TrayEarnerWindow _tray;
    private readonly DispatcherTimer _expiry;
    private string? _transient;
    private bool _failed;
    internal bool Failed => _failed;
    private string? _standing;
    private bool _running;
    private bool _saving;
    private string StateText => Strings.Current[_running
        ? "Tracking"
        : "Paused"] + " · " +
        Strings.Current[_saving
            ? "AutoSaveOn"
            : "AutoSaveOffUnsavedWork"];

    internal void Sync(bool running, bool saving)
    {
        _running = running;
        _saving = saving;

        if (!_failed && _standing != null && _window.StatusText.Text == _standing && StateText != _standing)
        {
            _window.StatusText.Text = _standing = StateText;
        }
    }

    internal WorkFeedback(MainWindow window, TrayEarnerWindow tray)
    {
        _window = window;
        _tray = tray;
        _expiry = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromSeconds(5) };

        _expiry.Tick += Expire;
    }

    private void Expire(object? sender, EventArgs args)
    {
        _expiry.Stop();

        if (!_failed && _window.StatusText.Text == _transient)
        {
            _window.StatusText.Text = _standing = StateText;
        }
    }

    internal void Notify(string message)
    {
        if (!_failed)
        {
            _window.StatusText.Text = _transient = message;
            _expiry.Stop();
            _expiry.Start();
        }
    }

    internal void TrackingChanged(bool running, bool saving)
    {
        if (!_failed)
        {
            _expiry.Stop();
            _running = running;
            _saving = saving;
            _window.StatusText.Text = _standing = StateText;
        }
    }

    private void SetFailure(bool value)
    {
        _failed = value;
        _window.RetrySave.Visibility = value
            ? Visibility.Visible
            : Visibility.Collapsed;
        _window.LiveView.SetSaveFailure(value);
        _tray.LiveView.SetSaveFailure(value);
    }

    internal void SaveFailed()
    {
        SetFailure(true);
        _window.StatusText.Text = Strings.Current["SaveFailedTrackingPausedStartToRetry"];
    }

    internal void Saved()
    {
        if (_failed)
        {
            SetFailure(false);
            Notify(Strings.Current["SavedLocal"]);
        }
    }

    public void Dispose()
    {
        _expiry.Stop();
        _expiry.Tick -= Expire;
    }
}
