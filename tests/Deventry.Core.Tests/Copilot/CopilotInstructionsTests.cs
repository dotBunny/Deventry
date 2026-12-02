using Deventry.Core.Copilot;
using Deventry.Core.Tests.Support;

namespace Deventry.Core.Tests.Copilot;

public sealed class CopilotInstructionsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_the_restored_tabs_instructions_are_kept()
    {
        using var temp = new TempFolder("deventry-copilot-instructions");
        var kept = await CopilotInstructions.WriteAsync(temp.Path, "tab-1", "Kept.", Token);
        var closed = await CopilotInstructions.WriteAsync(temp.Path, "tab-2", "Closed.", Token);

        CopilotInstructions.KeepOnly(temp.Path, ["tab-1"]);

        Assert.Equal("Kept.", await File.ReadAllTextAsync(Path.Combine(kept, "AGENTS.md"), Token));
        Assert.False(Directory.Exists(closed));
    }
}
