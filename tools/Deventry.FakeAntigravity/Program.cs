// fake-agy: Google Antigravity CLI as Deventry's tests and its screenshots' demo see it, with no account and no network.
//
//   fake-agy acp              a tab's session, over the Agent Client Protocol
//   fake-agy login --status   whether it's signed in
//   fake-agy usage --json     its plan's limits
//   fake-agy --version
//
// It's the app's own demo's stand-in (StandInAntigravity, in src/Deventry.Agents.Antigravity), which reads and keeps its
// sessions in DEVENTRY_ANTIGRAVITY_HOME, a variable of Deventry's own, as agy has none for its folder: the demo's
// Antigravity tab is replayed from there. Only its replies differ, as the other fakes' do: "pong: <message>", or for SLOW,
// a reply that pauses after its first piece until it's stopped. FAKE_AGY_LOGGED_IN=0 starts it signed out, for the start
// screen's picture.
using Deventry.Agents.Antigravity;

var home = Environment.GetEnvironmentVariable(AntigravityDemo.Home) is { Length: > 0 } folder ? folder : null;
if (home is null && args is ["acp", ..])
{
    // Never the user's own .gemini.
    Console.Error.WriteLine($"fake-agy needs {AntigravityDemo.Home}: the folder it keeps its sessions in.");
    return 2;
}
using var input = Console.OpenStandardInput();
using var output = Console.OpenStandardOutput();
return await new StandInAntigravity(input, output, TimeProvider.System, home ?? "", Environment.CurrentDirectory, reply: Reply,
    signedIn: Environment.GetEnvironmentVariable("FAKE_AGY_LOGGED_IN") != "0").RunAsync(args);

static StandInReply Reply(string message) => message == "SLOW"
    ? new("This reply takes its time, so there's a turn to stop.", TimeSpan.FromMinutes(10))
    : new($"pong: {message}");
