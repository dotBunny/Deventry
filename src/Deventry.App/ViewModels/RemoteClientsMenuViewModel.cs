using System.Globalization;
using Deventry.App.Services;
using Deventry.Core.Remote;
using Deventry.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>One client that's on, in the header's menu.</summary>
/// <param name="NeedsUser">It stopped and needs the user, or has no account paired.</param>
/// <param name="SettingsTarget">Its page and section in Settings, for <b>Telegram settings…</b>: <c>Telegram#telegram</c>.</param>
public sealed record RemoteMenuClient(string Name, string IconKey, string Line, string Status, bool NeedsUser, string SettingsTarget)
{
    public string SettingsText => $"{Name} settings…";

    /// <summary>Its status as a line of its own, under its entry: "Connected, last sent 14:09".</summary>
    public string StatusText => char.ToUpper(Status[0], CultureInfo.CurrentCulture) + Status[1..];
}

/// <summary>
/// The remote clients in the header's menu, <b>≡</b> (DESIGN.md §18, "Remote clients", "In the header's menu"): each
/// client that's on with its state, whether their messages wait or go to the phone, and the quiet. A dot on <b>≡</b>, and
/// its tip, say when one of them needs the user, which can't wait for the menu to be opened. Use on the UI thread.
/// </summary>
public sealed partial class RemoteClientsMenuViewModel : ObservableObject, IDisposable
{
    /// <summary>How long <b>Quiet for an hour</b> holds messages.</summary>
    public static readonly TimeSpan QuietFor = TimeSpan.FromHours(1);

    public const string AllClientsTarget = "All clients#messages";

    private readonly AppServices _services;
    private readonly RemoteClientsService _remote;

    public RemoteClientsMenuViewModel(AppServices services)
    {
        _services = services;
        _remote = services.RemoteClients;
        _remote.Changed += Refresh;
        services.SettingsChanged += OnSettingsChanged;
    }

    public void Dispose()
    {
        _remote.Changed -= Refresh;
        _services.SettingsChanged -= OnSettingsChanged;
    }

    private RemoteClientSettings Settings => _services.Settings.RemoteClients;

    /// <summary>The clients that are on, in the order Settings lists them.</summary>
    public IReadOnlyList<RemoteMenuClient> Clients => [.. _remote.Types.Where(t => Settings.IsEnabled(t.Kind)).Select(type =>
    {
        var status = StatusOf(type);
        var name = _remote.IdentityOf(type.Kind) is { } identity ? $"{type.Name} ({type.ShowIdentity(identity)})" : type.Name;
        return new RemoteMenuClient(type.Name, RemoteClientIcons.For(type.Kind), $"{name}: {status}", status, NeedsUserFor(type), $"{type.Name}#{type.Kind}");
    })];

    /// <summary>One of them needs the user: the dot on the menu's button.</summary>
    public bool NeedsUser => Clients.Any(c => c.NeedsUser);

    private bool NeedsUserFor(IRemoteClientType type) => _remote.StateOf(type.Kind).Status switch
    {
        RemoteClientStatus.Failed => true,
        RemoteClientStatus.Connected => _remote.PairingOf(type.Kind).Accounts.Count == 0,
        // Connecting, or not started yet: Deventry starts the clients once the tabs are up.
        _ => false,
    };

    private string StatusOf(IRemoteClientType type)
    {
        var state = _remote.StateOf(type.Kind);
        return state.Status switch
        {
            RemoteClientStatus.Connected when _remote.PairingOf(type.Kind).Accounts.Count == 0 => "connected, but no account is paired",
            RemoteClientStatus.Connected => _remote.LastSent(type.Kind) is { } sent ? $"connected, last sent {Time(sent)}" : "connected",
            RemoteClientStatus.Connecting => state.Reason is { } why ? $"connecting. {why}" : "connecting…",
            RemoteClientStatus.Failed => state.Reason is { } reason ? $"stopped. {reason}" : "stopped",
            _ => "starting…",
        };
    }

    /// <summary>What every client shares: away, at the desk, or quiet. Null while each of them needs the user, as no message goes then.</summary>
    public string? SharedLine => _remote.QuietUntil is { } until
        ? $"Quiet until {Time(until)}: messages wait, but answers to what you do from your phone still come."
        : Clients.All(c => c.NeedsUser) ? null
        : _remote.IsAway ? "You're away, so messages go to your phone."
        : Settings.When == RemoteSendWhen.Always ? "At the desk: messages come silently."
        : "At the desk: messages wait until you're away.";

    /// <summary>The tip of the menu's button: with a client that needs the user, which and why.</summary>
    public string MenuTip => string.Join("\n", Clients.Where(c => c.NeedsUser).Select(c => c.Line).Prepend("Menu"));

    /// <summary>The menu's button for screen readers.</summary>
    public string MenuName => NeedsUser ? "Menu, a remote client needs you" : "Menu";

    // ---- Quiet ------------------------------------------------------------------------------------------------------

    public bool IsQuiet => _remote.QuietUntil is not null;

    /// <summary><b>Quiet for an hour</b>: the same as <c>/quiet</c>, for every client.</summary>
    [RelayCommand]
    private void QuietForAnHour() => _remote.SetQuiet(_services.Time.GetUtcNow() + QuietFor);

    /// <summary><b>Resume messages</b>.</summary>
    [RelayCommand]
    private void Resume() => _remote.SetQuiet(null);

    private string Time(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, _services.Time.LocalTimeZone).ToString("t", CultureInfo.CurrentCulture);

    private void OnSettingsChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh() => OnPropertyChanged(string.Empty);
}
