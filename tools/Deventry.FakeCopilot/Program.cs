// fake-copilot: GitHub Copilot CLI as Deventry's tests and its screenshots' demo see it, with no account and no network.
//
//   fake-copilot --acp --stdio        a tab's session, over the Agent Client Protocol
//   fake-copilot --headless --stdio   its account: who's signed in, the models and the premium requests used
//   fake-copilot --version
//
// It's the app's own demo's stand-in (StandInCopilot, in src/Deventry.Agents.Copilot), which reads and keeps its sessions
// in COPILOT_HOME: the demo's Copilot tab is replayed from there. Only its replies differ, as fake-claude's and fake-codex's
// do: "pong: <message>", or for SLOW, a reply that pauses after its first piece until it's stopped. FAKE_COPILOT_LOGGED_IN=0
// starts it signed out, for the start screen's picture.
using Deventry.Agents.Copilot;

var home = Environment.GetEnvironmentVariable("COPILOT_HOME") is { Length: > 0 } folder ? folder : null;
if (home is null && !args.Contains("--version"))
{
    // Never the user's own .copilot.
    Console.Error.WriteLine("fake-copilot needs COPILOT_HOME: the folder it keeps its sessions in.");
    return 2;
}
using var input = Console.OpenStandardInput();
using var output = Console.OpenStandardOutput();
return await new StandInCopilot(input, output, TimeProvider.System, home ?? "", Environment.CurrentDirectory, reply: Reply,
    signedIn: Environment.GetEnvironmentVariable("FAKE_COPILOT_LOGGED_IN") != "0").RunAsync(args);

static StandInReply Reply(string message) => message == "SLOW"
    ? new("This reply takes its time, so there's a turn to stop.", TimeSpan.FromMinutes(10))
    : new($"pong: {message}");
