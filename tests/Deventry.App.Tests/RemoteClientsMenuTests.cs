using System.Collections.Concurrent;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Remote;
using Deventry.Core.Remote.Telegram;

namespace Deventry.App.Tests;

/// <summary>
/// The remote clients in the header's menu (DESIGN.md §18, "Remote clients", "In the header's menu"): each one that's on
/// with its state, which of them needs the user, what they share, and the quiet.
/// </summary>
public class RemoteClientsMenuTests
{
    private sealed class Menu : IAsyncDisposable
    {
        public required TabTestHarness H { get; init; }

        public required ConcurrentDictionary<string, FakeRemoteClient> Clients { get; init; }

        public required RemoteClientsMenuViewModel View { get; init; }

        public FakeRemoteClient Telegram => Clients["telegram"];

        public FakeRemoteClient Discord => Clients["discord"];

        public T Read<T>(Func<RemoteClientsMenuViewModel, T> read) => InlineDispatcher.Read(() => read(View));

        /// <summary>Pairs an account with the client of <paramref name="kind"/>, so it has someone to send to.</summary>
        public Task PairAsync(string kind)
        {
            var pairing = H.Services.RemoteClients.PairingOf(kind);
            Assert.Equal(PairingOutcome.Paired, pairing.TryPair(pairing.Start().Code, 11, "Matt", "reapazor"));
            return TabTestHarness.Eventually(() => H.Services.State.RemoteClients.Accounts.Any(a => a.Client == kind), "the account kept");
        }

        public void SetAppActive(bool active) => H.OnUiThread(() => H.Services.Notifications.SetAppActive(active));

        public ValueTask DisposeAsync()
        {
            View.Dispose();
            return H.DisposeAsync();
        }
    }

    /// <summary>Deventry with Telegram and a second kind, Discord, offered, and the kinds in <paramref name="on"/> turned on and started.</summary>
    private static async Task<Menu> StartAsync(params string[] on)
    {
        var h = new TabTestHarness(settings =>
        {
            foreach (var kind in on)
            {
                settings.RemoteClients.SetEnabled(kind, true);
            }
        });
        IRemoteClientType[] types = [new TelegramClientType(), new FakeRemoteClientType("discord", "Discord")];
        h.Services.RemoteClients.UseTypes(types);
        var keys = new FakeCredentialStore();
        foreach (var type in types)
        {
            keys.Secrets[h.Services.RemoteClients.CredentialKeyOf(type.Kind)] = "a secret";
        }
        h.Services.RemoteClients.Credentials = keys;
        var clients = new ConcurrentDictionary<string, FakeRemoteClient>(StringComparer.Ordinal);
        h.Services.RemoteClients.ClientFactory = (type, _, _) => clients[type.Kind] = new FakeRemoteClient();
        var view = new RemoteClientsMenuViewModel(h.Services);
        await h.OpenTabAsync();
        h.OnUiThread(() => h.Services.RemoteClients.Start(h.Shell));
        await TabTestHarness.Eventually(() => on.All(clients.ContainsKey) && (on.Length == 0 || h.Services.RemoteClients.IsActive), "the clients to start");
        return new Menu { H = h, Clients = clients, View = view };
    }

    [Fact]
    public async Task It_lists_the_clients_that_are_turned_on()
    {
        await using var menu = await StartAsync();
        Assert.Empty(menu.Read(v => v.Clients));
        Assert.False(menu.Read(v => v.NeedsUser));
        Assert.Equal(("Menu", "Menu"), menu.Read(v => (v.MenuTip, v.MenuName)));

        menu.H.OnUiThread(() =>
        {
            menu.H.Services.Settings.RemoteClients.SetEnabled("telegram", true);
            menu.H.Services.SaveSettings();
        });

        await TabTestHarness.Eventually(() => menu.View.Clients.Select(c => c.Name).SequenceEqual(["Telegram"]), "the client");
    }

    [Fact]
    public async Task At_the_desk_messages_wait_and_away_they_go_to_the_phone()
    {
        await using var menu = await StartAsync("telegram");
        await menu.PairAsync("telegram");
        menu.SetAppActive(true);

        Assert.Equal("At the desk: messages wait until you're away.", menu.Read(v => v.SharedLine));

        menu.SetAppActive(false);

        Assert.Equal("You're away, so messages go to your phone.", menu.Read(v => v.SharedLine));
        Assert.Equal("Connected", menu.Read(v => v.Clients.Single().StatusText));
        Assert.Equal(("Menu", "Menu"), menu.Read(v => (v.MenuTip, v.MenuName)));
    }

    [Fact]
    public async Task With_Always_the_desk_says_messages_come_silently()
    {
        await using var menu = await StartAsync("telegram");
        menu.H.OnUiThread(() =>
        {
            menu.H.Services.Settings.RemoteClients.When = RemoteSendWhen.Always;
            menu.H.Services.SaveSettings();
        });
        await menu.PairAsync("telegram");
        menu.SetAppActive(true);

        Assert.Equal("At the desk: messages come silently.", menu.Read(v => v.SharedLine));
    }

    [Fact]
    public async Task Connected_with_no_phone_paired_needs_the_user()
    {
        await using var menu = await StartAsync("telegram");

        Assert.True(menu.Read(v => v.NeedsUser));
        Assert.Equal("Connected, but no account is paired", menu.Read(v => v.Clients.Single().StatusText));
        Assert.Equal("Menu\nTelegram: connected, but no account is paired", menu.Read(v => v.MenuTip));
        // No message goes anywhere, so nothing says one does.
        menu.SetAppActive(false);
        Assert.Null(menu.Read(v => v.SharedLine));
    }

    [Fact]
    public async Task A_client_that_stopped_needs_the_user_and_one_connecting_doesnt()
    {
        await using var menu = await StartAsync("telegram");
        await menu.PairAsync("telegram");

        menu.Telegram.Become(new RemoteClientState(RemoteClientStatus.Connecting, "Couldn't reach Telegram."));
        await TabTestHarness.Eventually(() => menu.View.Clients.Single().Status.StartsWith("connecting", StringComparison.Ordinal), "connecting");
        Assert.Equal("Connecting. Couldn't reach Telegram.", menu.Read(v => v.Clients.Single().StatusText));
        Assert.False(menu.Read(v => v.NeedsUser));

        menu.Telegram.Become(new RemoteClientState(RemoteClientStatus.Failed, TelegramClient.TokenRefused));
        await TabTestHarness.Eventually(() => menu.View.NeedsUser, "the failure");
        Assert.Equal($"Telegram: stopped. {TelegramClient.TokenRefused}", menu.Read(v => v.Clients.Single().Line));
        Assert.Equal("Menu, a remote client needs you", menu.Read(v => v.MenuName));
    }

    [Fact]
    public async Task With_two_clients_each_has_its_line_and_the_tip_says_which_needs_the_user()
    {
        await using var menu = await StartAsync("telegram", "discord");
        await menu.PairAsync("telegram");
        await menu.PairAsync("discord");
        menu.H.OnUiThread(() => menu.H.Services.State.RemoteClients.Identities["telegram"] = "deventry_bot");

        menu.Discord.Become(new RemoteClientState(RemoteClientStatus.Failed, "Discord didn't accept the bot's token."));

        await TabTestHarness.Eventually(() => menu.View.NeedsUser, "Discord's failure");
        var clients = menu.Read(v => v.Clients);
        Assert.Equal(["Telegram (@deventry_bot): connected", "Discord: stopped. Discord didn't accept the bot's token."], clients.Select(c => c.Line));
        Assert.Equal(["Telegram#telegram", "Discord#discord"], clients.Select(c => c.SettingsTarget));
        Assert.Equal(["IconSettingsTelegram", "IconSettingsDiscord"], clients.Select(c => c.IconKey));
        Assert.Equal([false, true], clients.Select(c => c.NeedsUser));
        Assert.Equal("Telegram settings…", clients[0].SettingsText);
        Assert.Equal("Menu\nDiscord: stopped. Discord didn't accept the bot's token.", menu.Read(v => v.MenuTip));
    }

    [Fact]
    public async Task Quiet_for_an_hour_holds_every_client_until_it_ends_or_messages_resume()
    {
        await using var menu = await StartAsync("telegram");
        await menu.PairAsync("telegram");
        menu.SetAppActive(false);

        menu.H.OnUiThread(() => menu.View.QuietForAnHourCommand.Execute(null));

        Assert.True(menu.Read(v => v.IsQuiet));
        Assert.StartsWith("Quiet until 13:00: messages wait", menu.Read(v => v.SharedLine));
        // The desk every client reads: Telegram's /quiet is the same switch.
        Assert.Equal(menu.H.Time.GetUtcNow() + RemoteClientsMenuViewModel.QuietFor, ((IRemoteDesk)menu.H.Services.RemoteClients).QuietUntil);

        menu.H.Time.Advance(RemoteClientsMenuViewModel.QuietFor);

        await TabTestHarness.Eventually(() => !menu.View.IsQuiet, "the quiet to end");
        Assert.Equal("You're away, so messages go to your phone.", menu.Read(v => v.SharedLine));

        menu.H.OnUiThread(() => menu.View.QuietForAnHourCommand.Execute(null));
        menu.H.OnUiThread(() => menu.View.ResumeCommand.Execute(null));
        Assert.False(menu.Read(v => v.IsQuiet));
        Assert.Null(menu.H.Services.RemoteClients.QuietUntil);
    }

    [Fact]
    public async Task A_message_sent_says_when_and_one_received_doesnt()
    {
        await using var menu = await StartAsync("telegram");
        await menu.PairAsync("telegram");

        menu.Telegram.Act(RemoteActivity.Received);
        Assert.Equal("Connected", menu.Read(v => v.Clients.Single().StatusText));

        menu.Telegram.Act(RemoteActivity.Sent);
        Assert.Equal("Connected, last sent 12:00", menu.Read(v => v.Clients.Single().StatusText));
    }
}
