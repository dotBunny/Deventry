using Deventry.Core.Auth;
using Deventry.Core.Copilot;
using Microsoft.Extensions.Logging;

namespace Deventry.App.Services;

/// <summary>On-demand account usage, shared by the header and Usage window; never a model request.</summary>
public sealed class CopilotUsageService : IAsyncDisposable
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

    private readonly AppServices _services;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _closing = new();
    private Task _reading = Task.CompletedTask;
    private int _revision;
    private (CopilotAuth? Auth, bool Enabled, string? Type, string? Host) _account;
    private bool _checking;

    public CopilotUsageService(AppServices services)
    {
        _services = services;
        _logger = services.Loggers.CreateLogger<CopilotUsageService>();
        _account = Account();
        services.SettingsChanged += OnSettingsChanged;
        services.CopilotChanged += AccountChanged;
    }

    public IReadOnlyList<CopilotQuota> Quotas { get; private set; } = [];

    public string Status { get; private set; } = "Copilot account usage hasn't been checked yet.";

    public DateTimeOffset? CheckedAt { get; private set; }

    public event Action? Changed;

    private (CopilotAuth?, bool, string?, string?) Account() =>
        (_services.CopilotAuth, _services.Settings.Agents.Copilot, _services.Settings.Copilot.AccountType, _services.Settings.Copilot.EnterpriseHost);

    private void OnSettingsChanged(object? sender, EventArgs e) => AccountChanged();

    private void AccountChanged()
    {
        if (_account != Account())
        {
            _account = Account();
            Invalidate();
        }
    }

    public void Invalidate()
    {
        ++_revision;
        Quotas = [];
        CheckedAt = null;
        Status = "Copilot account usage hasn't been checked yet.";
        Changed?.Invoke();
    }

    public Task RefreshAsync(bool force = false)
    {
        if (_closing.IsCancellationRequested || !_services.Settings.Agents.Copilot || _checking
            || !force && CheckedAt is { } checkedAt && _services.Time.GetUtcNow() - checkedAt < RefreshInterval)
        {
            return _reading;
        }
        if (_services.CopilotAuth is not { } auth)
        {
            Status = "Find and sign in to Copilot CLI in Settings to see account usage.";
            Changed?.Invoke();
            return Task.CompletedTask;
        }
        var host = CopilotAccountTypes.Host(_services.Settings.Copilot);
        if (_services.Settings.Copilot.AccountType == CopilotAccountTypes.Enterprise && host is null)
        {
            Status = "Enter a valid GitHub Enterprise host in Settings to see account usage.";
            Changed?.Invoke();
            return Task.CompletedTask;
        }
        _checking = true;
        Status = "Checking Copilot account usage…";
        Changed?.Invoke();
        return _reading = ReadAsync(auth, host, _revision);
    }

    private async Task ReadAsync(CopilotAuth auth, string? host, int revision)
    {
        IReadOnlyList<CopilotQuota> quotas = [];
        string status;
        try
        {
            quotas = await auth.GetQuotaAsync(_services.Paths.DataDirectory, host, _closing.Token).ConfigureAwait(false);
            status = quotas.Count == 0 ? "Copilot didn't report account quotas." : "Account usage reported by Copilot CLI.";
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or InvalidOperationException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception)
        {
            _logger.LogInformation(ex, "Couldn't read Copilot account usage.");
            status = $"Copilot account usage unavailable: {ex.Message}";
        }
        _services.Dispatcher.Post(() =>
        {
            _checking = false;
            if (_closing.IsCancellationRequested || revision != _revision)
            {
                return;
            }
            Quotas = quotas;
            Status = status;
            CheckedAt = _services.Time.GetUtcNow();
            Changed?.Invoke();
        });
    }

    public async ValueTask DisposeAsync()
    {
        _services.SettingsChanged -= OnSettingsChanged;
        _services.CopilotChanged -= AccountChanged;
        _closing.Cancel();
        await _reading.ConfigureAwait(false);
        _closing.Dispose();
    }
}
