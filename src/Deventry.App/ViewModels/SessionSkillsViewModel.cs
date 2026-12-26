using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;

namespace Deventry.App.ViewModels;

public sealed partial class SessionSkillsViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly TabViewModel _tab;
    private readonly ShellViewModel _shell;
    private readonly SemaphoreSlim _dispatch = new(1, 1);
    private IAgentSession? _session;
    private SkillPreferences? _applied;
    private CancellationTokenSource? _read;
    private CancellationTokenSource? _reload;
    private bool _profileChanged;
    private bool _visible;

    internal SessionSkillsViewModel(AppServices services, TabViewModel tab, ShellViewModel shell)
    {
        _services = services;
        _tab = tab;
        _shell = shell;
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TabViewModel.Status))
            {
                ReloadCommand.NotifyCanExecuteChanged();
            }
            else if (e.PropertyName == nameof(TabViewModel.DisplayName))
            {
                OnPropertyChanged(nameof(ReloadLabel));
            }
        };
    }

    public SkillListViewModel List { get; } = new();
    public bool CanInspect => _session is IHasSkills;
    public bool OffersReload => _services.Demo is null && _session is IHasSkills { CanReloadSkills: true };
    public string ReloadLabel => $"Reload in {_tab.DisplayName}";
    private SkillPreferences Preferences => _tab.Agent.SettingsIn(_services.Settings.Agents).Skills;
    public bool HasPendingChanges => _profileChanged || _applied is not null && !_applied.Matches(Preferences);

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    public partial bool HasResult { get; private set; }

    internal void Attach(IAgentSession? session, SkillPreferences? preferences = null)
    {
        if (_session is IHasSkills previous)
        {
            previous.SkillsChanged -= OnSkillsChanged;
            _services.SettingsChanged -= OnSettingsChanged;
            _services.SkillProfileChanged -= OnProfileChanged;
        }
        CancelRead();
        _reload?.Cancel();
        _session = session;
        _profileChanged = false;
        _applied = preferences;
        HasResult = false;
        List.Show(new([]));
        Notice = null;
        Error = null;
        if (session is IHasSkills current)
        {
            current.SkillsChanged += OnSkillsChanged;
            _services.SettingsChanged += OnSettingsChanged;
            _services.SkillProfileChanged += OnProfileChanged;
        }
        if (_visible && CanInspect)
        {
            _ = RefreshAsync();
        }
        OnPropertyChanged(nameof(CanInspect));
        OnPropertyChanged(nameof(OffersReload));
        OnPropertyChanged(nameof(HasPendingChanges));
        ReloadCommand.NotifyCanExecuteChanged();
    }

    private void OnSettingsChanged(object? sender, EventArgs args) => OnPropertyChanged(nameof(HasPendingChanges));

    private void OnProfileChanged(IAgentSkills provider)
    {
        if (ReferenceEquals(provider, _services.Agents.For(_tab.Agent).Skills))
        {
            _profileChanged = true;
            OnPropertyChanged(nameof(HasPendingChanges));
        }
    }

    internal async Task<IReadOnlyList<SkillEntry>> DemoSkillsAsync(CancellationToken token) =>
        _services.Demo is not null && _session is IHasSkills current ? (await current.ReadSkillsAsync(token)).Skills : [];

    internal void SetVisible(bool visible)
    {
        if (_visible == visible)
        {
            return;
        }
        _visible = visible;
        if (visible)
        {
            _ = RefreshAsync();
        }
        else
        {
            CancelRead();
        }
    }

    private void OnSkillsChanged() => _services.Dispatcher.Post(() =>
    {
        if (_visible && !ReloadCommand.IsRunning)
        {
            _ = RefreshAsync();
        }
    });

    private void CancelRead()
    {
        var read = _read;
        _read = null;
        read?.Cancel();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        CancelRead();
        if (_session is not IHasSkills current)
        {
            return;
        }
        using var read = new CancellationTokenSource();
        _read = read;
        // The last report stays on screen until the next one is in.
        Error = null;
        Notice = "Reading this session's skills…";
        try
        {
            var result = await current.ReadSkillsAsync(read.Token);
            if (_read == read)
            {
                List.Show(result);
                Notice = result.Notice;
                HasResult = result.Reported;
            }
        }
        catch (Exception ex) when (SkillListViewModel.IsReadFailure(ex))
        {
            if (_read == read)
            {
                HasResult = false;
                Notice = null;
                Error = $"Skills unavailable: {ex.Message}";
            }
        }
        finally
        {
            if (_read == read)
            {
                _read = null;
                OnPropertyChanged(nameof(OffersReload));
                ReloadCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private bool CanReload() => OffersReload && _session?.State == SessionState.Idle && _tab.Status is TabStatus.Idle or TabStatus.Unread;

    [RelayCommand(CanExecute = nameof(CanReload))]
    private async Task ReloadAsync()
    {
        if (_session is not IHasSkills current || !ReferenceEquals(_shell.ToolWindows.Session, _tab) || !CanReload() || !_dispatch.Wait(0))
        {
            Error = "Select an idle session to reload its skills.";
            return;
        }
        var preferences = Preferences;
        using var reload = new CancellationTokenSource();
        _reload = reload;
        // The rescan reads the profile again too, so what changed in it before now isn't waiting for the next launch.
        var profileChanged = _profileChanged;
        _profileChanged = false;
        try
        {
            CancelRead();
            Error = null;
            await current.ReloadSkillsAsync(preferences, reload.Token);
            if (ReferenceEquals(_session, current))
            {
                _applied = preferences;
                OnPropertyChanged(nameof(HasPendingChanges));
            }
        }
        catch (Exception ex) when (SkillListViewModel.IsReadFailure(ex))
        {
            if (ReferenceEquals(_session, current))
            {
                _profileChanged |= profileChanged;
                Error = $"Couldn't reload skills: {ex.Message}";
            }
            return;
        }
        finally
        {
            _reload = null;
            _dispatch.Release();
            OnPropertyChanged(nameof(OffersReload));
        }
        if (_visible && ReferenceEquals(_session, current))
        {
            await RefreshAsync();
        }
    }

    // A reload cannot overtake a message, and a message submitted during a reload waits for its result.
    internal async ValueTask SendAsync(Func<ValueTask> send, CancellationToken token)
    {
        if (!OffersReload && _reload is null)
        {
            await send();
            return;
        }
        var session = _session;
        await _dispatch.WaitAsync(token);
        try
        {
            if (!ReferenceEquals(session, _session))
            {
                throw new InvalidOperationException("The session changed while skills were reloading.");
            }
            await send();
        }
        finally
        {
            _dispatch.Release();
        }
    }

    [RelayCommand]
    private Task ManageAsync() => _shell.OpenSettingsAtAsync(_tab.Agent.Name, "skills");
}
