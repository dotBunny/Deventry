using Avalonia.Input;
using Deventry.Core.Privacy;
using Deventry.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.Services;

/// <summary>
/// <b>Privacy mode</b> (DESIGN.md §3, "Privacy mode"), for sharing the screen: whether it's on, which Settings → General,
/// the header's menu, its shortcut and the command palette turn on and off, and what it hides: paths' folders, email
/// addresses, and the names the user is known by here. <see cref="PrivacyText"/> hides them in what Deventry draws;
/// <see cref="Hide"/> does for what the OS draws, such as a notification. Use on the UI thread.
/// </summary>
public sealed partial class PrivacyService : ObservableObject, IDisposable
{
    private readonly AppServices _services;
    private string? _hides;

    public PrivacyService(AppServices services)
    {
        _services = services;
        foreach (var runtime in services.Agents.All)
        {
            runtime.Changed += Refresh;
        }
        services.StateChanged += OnStateChanged;
        Refresh();
    }

    /// <summary>It was turned on or off, or what it hides changed: an account signed in, a project opened.</summary>
    public event Action? Changed;

    /// <summary>What it hides, while it's on; null while it's off.</summary>
    public PrivacyFilter? Filter { get; private set; }

    /// <summary>Saved, so a Deventry closed in Privacy mode opens in it.</summary>
    public bool IsOn
    {
        get => _services.Settings.General.PrivacyMode;
        set
        {
            if (value != IsOn)
            {
                _services.Settings.General.PrivacyMode = value;
                _services.SaveSettings();
            }
        }
    }

    [RelayCommand]
    public void Toggle() => IsOn = !IsOn;

    public bool IsShortcut(Key key, KeyModifiers modifiers) =>
        Shortcuts.Matches(_services.Settings.Keyboard, KeyboardShortcuts.PrivacyMode, key, modifiers);

    /// <summary><paramref name="text"/> as it may be shown: as it is, or with what's private hidden while it's on.</summary>
    public string Hide(string text) => Filter?.Hide(text) ?? text;

    public void OnSettingsChanged()
    {
        Refresh();
        OnPropertyChanged(string.Empty);
    }

    public void Dispose()
    {
        foreach (var runtime in _services.Agents.All)
        {
            runtime.Changed -= Refresh;
        }
        _services.StateChanged -= OnStateChanged;
    }

    private void OnStateChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        if (!IsOn)
        {
            if (Filter is not null)
            {
                (Filter, _hides) = (null, null);
                Changed?.Invoke();
            }
            return;
        }
        var accounts = _services.Agents.All.Select(a => a.SignIn?.Account).OfType<Core.Sessions.AccountInfo>().ToList();
        string?[] names =
        [
            Environment.UserName,
            Environment.MachineName,
            // A GitHub login, for an agent that signs in with one; an email address is hidden as any is.
            .. accounts.Select(a => a.Email),
            // One word may be any word, in code too; a name of more is the organization's.
            .. accounts.Select(a => a.Organization).Where(o => o?.Trim().Contains(' ') == true),
        ];
        string[] folders =
        [
            .. _services.State.RecentFolders.Select(f => f.Path), .. _services.State.FavoriteFolders, .. _services.State.FolderAgents.Keys,
        ];
        // The state is saved often, and laying every window out again is work: only for something new to hide.
        var hides = string.Join('\n', names.Concat(folders.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)).Prepend(_services.HomeFolder));
        if (hides != _hides)
        {
            _hides = hides;
            Filter = new PrivacyFilter(_services.HomeFolder, names, folders);
            Changed?.Invoke();
        }
    }
}
