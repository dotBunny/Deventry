using Deventry.Core.Installation;
using Microsoft.Extensions.Logging;

namespace Deventry.App.Services;

/// <summary>Checks Copilot CLI's own update status without installing updates.</summary>
public sealed class CopilotUpdateService : IAsyncDisposable
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);

    private readonly AppServices _services;
    private readonly ILogger _logger;
    private readonly Lock _checkLock = new();
    private readonly CancellationTokenSource _closing = new();
    private ITimer? _timer;
    private Task? _checking;
    private CopilotInstall? _install;
    private bool _started;
    private bool _disposed;

    public CopilotUpdateService(AppServices services)
    {
        _services = services;
        _logger = services.Loggers.CreateLogger<CopilotUpdateService>();
    }

    public string? Status { get; private set; }

    public bool IsChecking { get; private set; }

    public DateTimeOffset? LastChecked { get; private set; }

    public event Action? Changed;

    public void Start()
    {
        _started = true;
        OnSettingsChanged();
    }

    public void SetInstall(CopilotInstall? install)
    {
        if (_install == install)
        {
            return;
        }
        _install = install;
        Status = null;
        LastChecked = null;
        Changed?.Invoke();
        if (_started)
        {
            OnSettingsChanged();
        }
    }

    public void OnSettingsChanged()
    {
        if (!_disposed && _started && _install is not null && _services.Settings.Agents.Copilot && _services.Settings.Copilot.CheckForUpdates)
        {
            _timer ??= _services.Time.CreateTimer(_ => _ = CheckNowAsync(), null, TimeSpan.Zero, CheckInterval);
        }
        else
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    public Task CheckNowAsync()
    {
        if (_disposed || !_services.Settings.Agents.Copilot || _install is not { } install)
        {
            return Task.CompletedTask;
        }
        lock (_checkLock)
        {
            return _checking is { IsCompleted: false } running ? running : _checking = RunCheckAsync(install);
        }
    }

    private async Task RunCheckAsync(CopilotInstall install)
    {
        _services.Dispatcher.Post(() =>
        {
            IsChecking = true;
            Changed?.Invoke();
        });
        string? status = null;
        try
        {
            status = await Task.Run(() => _services.CopilotLocator.CheckVersionAsync(install.Path, _closing.Token), _closing.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _logger.LogInformation(ex, "Couldn't check GitHub Copilot CLI updates.");
            status = $"Couldn't check for updates: {ex.Message}";
        }
        _services.Dispatcher.Post(() =>
        {
            IsChecking = false;
            if (!_closing.IsCancellationRequested && _install == install && status is not null)
            {
                Status = status;
                LastChecked = _services.Time.GetUtcNow();
            }
            Changed?.Invoke();
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _closing.Cancel();
        if (_timer is not null)
        {
            await _timer.DisposeAsync();
            _timer = null;
        }
        _closing.Dispose();
    }
}
