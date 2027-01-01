using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Deventry.Core.Acp;
using Deventry.Core.Agents;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Microsoft.Extensions.Logging;

namespace Deventry.Agents.Antigravity;

/// <summary>How an Antigravity session starts, in ACP's words.</summary>
public sealed record AntigravityStartOptions : AcpStartOptions
{
    /// <summary>Carry <see cref="AcpStartOptions.Resume"/> on as a copy, leaving it as it was (<c>session/fork</c>).</summary>
    public bool Fork { get; init; }

    /// <summary>With <see cref="Fork"/>: through the turn this step is in (<see cref="AntigravitySession.IsPoint"/>); null for all of it.</summary>
    public string? ForkAt { get; init; }

    /// <summary>Antigravity's folder (<see cref="AntigravityLocator.DataFolderFor"/>), where it says which subagent is which; null when unknown.</summary>
    public string? DataFolder { get; init; }

    /// <summary>The kinds of call its hook holds (<see cref="AntigravityHooks"/>).</summary>
    public IReadOnlyCollection<ToolGateKind> Gates { get; init; } = [];

    /// <summary>The command <c>agy</c> runs as the MCP server of Deventry's own tools (<see cref="AntigravityTools"/>); null for a session without them.</summary>
    public string? ToolServer { get; init; }
}

/// <summary>Antigravity wants the user to sign in before it starts a session.</summary>
public sealed class AntigravitySignInRequiredException(Exception inner)
    : AgentSignInRequiredException("Google Antigravity needs you to sign in.", inner);

/// <summary>
/// One tab's Google Antigravity CLI (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"), over its ACP endpoint
/// (<see cref="AcpSession"/>). Its own are its tools, which it names; its questions, which are question cards; its plans,
/// files it asks for the user's word on, which are plan cards; copies from any turn; and its subagents, whose calls say
/// which one made them.
/// </summary>
public sealed class AntigravitySession(IClaudeTransport transport, TimeProvider timeProvider, ILogger<AntigravitySession>? logger = null)
    : AcpSession(AntigravityAgent.Instance, transport, timeProvider, logger, new AntigravitySubagents()), IGatesToolCalls, IHostsClientTools
{
    /// <summary>How it reports a model call that failed: as its reply, in a turn that ends as if it had gone well.</summary>
    private const string ErrorReply = "agent executor error:";

    private FrozenSet<ToolGateKind> _gates = FrozenSet<ToolGateKind>.Empty;
    private volatile string? _toolServer;
    // The plan it wrote in this turn, for a card as the turn ends. Under the turn's lock.
    private (string CallId, string Text)? _plan;
    private string? _planCard;

    protected override string Program => "Google Antigravity";

    protected override IReadOnlyList<string> EffortOptions { get; } = ["thought_level"];

    /// <summary>A message goes into the turn, which goes on with it.</summary>
    protected override bool TakesMessagesDuringTurn => true;

    protected override bool PromptsComeWhole => true;

    public bool Gates(ToolGateKind kind) => _gates.Contains(kind);

    /// <summary>
    /// Those <c>agy</c> has from Deventry's server, which it asks for them before it says the session has started: none for
    /// a tab with no use for one, or where <c>agy</c> couldn't run the server, or mayn't.
    /// </summary>
    public IReadOnlyList<string> ClientToolNames => ToolServer?.ListedTools ?? [];

    public McpServerLaunch? ToolServerLaunch => _toolServer is { } command ? new McpServerLaunch(command, [AntigravityTools.Option]) : null;

    /// <summary>The server of Deventry's own tools for the session, when it has one.</summary>
    internal ClientToolServer? ToolServer { get; set; }

    /// <summary>The user or the project has an MCP server with Deventry's name, so the session has none of its tools.</summary>
    public bool IsToolServerNameTaken { get; internal set; }

    /// <summary>
    /// Initializes ACP, then starts a new session, loads <see cref="AcpStartOptions.Resume"/> or loads a copy of it, and sets
    /// the model, effort and mode, which a loaded session has lost.
    /// </summary>
    public async Task StartAsync(AntigravityStartOptions options, CancellationToken cancellationToken = default)
    {
        _gates = options.Gates.ToFrozenSet();
        _toolServer = options.ToolServer;
        await StartSessionAsync(options, cancellationToken).ConfigureAwait(false);
        if (options.DataFolder is { } folder)
        {
            // Before any prompt, which a subagent's work comes after.
            ((AntigravitySubagents)Subagents).Folder = AntigravitySubagents.FolderFor(folder, SessionId!);
        }
    }

    protected override AgentSignInRequiredException SignInRequired(Exception inner) => new AntigravitySignInRequiredException(inner);

    protected override AcpSubagents NewSubagents() => new AntigravitySubagents { IsReplay = true };

    protected override (string Name, ToolCall Call, JsonObject Input) Classify(JsonObject toolCall) => AntigravityToolCalls.From(toolCall);

    protected override IReadOnlyList<ModelInfo> ModelsFrom(JsonObject started, string? defaultModel) =>
        AntigravityModels.FromSession(started, SelectValues(AntigravityModels.OptionIn(started)?.GetArray("options")), defaultModel);

    /// <summary>The model's own id, which setting one takes; <c>currentModelId</c> has its level at the end.</summary>
    protected override string? CurrentModelOf(JsonObject started) => AntigravityModels.OptionIn(started)?.GetString("currentValue");

    /// <summary>Its tokens leave thinking out of the output, which it's billed as, and the cached ones out of the input.</summary>
    protected override UsageCounts CountsFrom(JsonObject usage)
    {
        var counts = base.CountsFrom(usage);
        return counts with { Output = counts.Output + (usage["thoughtTokens"].AsWholeNumber() ?? 0) };
    }

    // ---- Starting --------------------------------------------------------------------------------------------------------

    /// <summary>Deventry's own tools, which it finds its tab for by the environment it gets from <c>agy</c>.</summary>
    protected override JsonArray McpServers(AcpStartOptions options) => ((AntigravityStartOptions)options).ToolServer is { } command
        ? [new JsonObject { ["name"] = AntigravityTools.Server, ["command"] = command, ["args"] = new JsonArray(AntigravityTools.Option), ["env"] = new JsonArray() }]
        : [];

    /// <summary>Deventry's own, by the name only its server's tool has here: a server of anyone else's with its name keeps Deventry's out.</summary>
    protected override bool IsOwnTool(JsonObject toolCall) => _toolServer is not null && toolCall.GetString("name") == AntigravityTools.SendMessage;

    protected override async Task<JsonObject> OpenAsync(JsonObject initialized, AcpStartOptions options, JsonObject parameters, CancellationToken cancellationToken)
    {
        var start = (AntigravityStartOptions)options;
        var id = start.Resume;
        if (start is { Fork: true, Resume: { } original })
        {
            if (initialized.GetObject("agentCapabilities")?.GetObject("sessionCapabilities")?.GetObject("fork") is null)
            {
                throw new NotSupportedException($"This version of {Program} can't carry a session on as a copy.");
            }
            var fork = parameters.DeepClone().AsObject();
            fork["sessionId"] = original;
            // The copy gets them as it's loaded.
            fork["mcpServers"] = new JsonArray();
            if (start.ForkAt is { } point)
            {
                fork["_meta"] = new JsonObject { ["jetbrains"] = new JsonObject { ["air"] = new JsonObject { ["fork"] = new JsonObject { ["messageId"] = point } } } };
            }
            try
            {
                id = (await RequestAsync("session/fork", fork, StartTimeout, cancellationToken).ConfigureAwait(false)).GetString("sessionId")
                    ?? throw new InvalidDataException($"{Agent.Name}'s answer to session/fork had no session id.");
            }
            catch (AcpRequestException ex) when (ex.Message.Contains("invoked subagents", StringComparison.OrdinalIgnoreCase))
            {
                // All of it can be copied, and any point before its first one.
                throw new NotSupportedException($"{Program} can't go back to a point after the conversation used subagents. Open a copy of the whole conversation instead.", ex);
            }
        }
        if (start.ToolServer is not null)
        {
            // Its tools under their own names from the start, rather than found by the model as it needs them.
            parameters["_meta"] = new JsonObject { ["antigravity"] = new JsonObject { ["eagerMcpServers"] = new JsonArray(AntigravityTools.Server) } };
        }
        if (id is not { Length: > 0 })
        {
            return await base.OpenAsync(initialized, options, parameters, cancellationToken).ConfigureAwait(false);
        }
        var loaded = await LoadAsync(initialized, id, parameters, cancellationToken).ConfigureAwait(false);
        loaded["sessionId"] = id;
        return loaded;
    }

    /// <summary>A step of a session, which a copy can go on from: through the turn it's in.</summary>
    public static bool IsPoint(string? point) =>
        point?.StartsWith(StepPrefix, StringComparison.Ordinal) == true && int.TryParse(point.AsSpan(StepPrefix.Length), out var step) && step >= 0;

    private const string StepPrefix = "step-";

    protected override string? PointAt(string? messageId) => IsPoint(messageId) ? messageId : null;

    /// <summary>
    /// A turn that made calls and said nothing: its first step comes after the last message before it, whichever turn's that
    /// was, and any step of a turn stands for it.
    /// </summary>
    protected override string? PointAfterCall(string? lastMessageId) =>
        lastMessageId is null ? StepPrefix + "0"
        : IsPoint(lastMessageId) ? $"{StepPrefix}{int.Parse(lastMessageId.AsSpan(StepPrefix.Length), System.Globalization.CultureInfo.InvariantCulture) + 1}"
        : null;

    // ---- Turns -----------------------------------------------------------------------------------------------------------

    /// <summary>It takes no message while the user hasn't answered a permission or a question.</summary>
    protected override bool IsRefusedForNow(AcpRequestException refusal) =>
        refusal.Code == AcpRequestException.InternalError && refusal.Message.Contains("waiting for a permission or question", StringComparison.OrdinalIgnoreCase);

    protected override string? FailureIn(string text)
    {
        // After a warning sign, and nothing else: a reply that quotes one isn't one.
        var said = text.TrimStart();
        var at = said.IndexOf(ErrorReply, StringComparison.Ordinal);
        return at is < 0 or > 3 ? null : said[(at + ErrorReply.Length)..].Trim() is { Length: > 0 } reason ? reason : $"{Agent.Name} couldn't finish the turn.";
    }

    /// <summary>A change has the whole file, before and after.</summary>
    protected override WholeFileChange? ChangeIn(JsonObject update) =>
        update.GetString("name") is AntigravityToolCalls.WriteTool or AntigravityToolCalls.EditTool
        && AntigravityToolCalls.DiffOf(update) is { } diff && diff.GetString("newText") is { } after
        && AntigravityToolCalls.PathOf(update.GetObject("args")?.GetString("Path") ?? diff.GetString("path")) is { } path
            ? new WholeFileChange(path, diff.GetString("oldText"), after)
            : null;

    // ---- Permissions, questions and plans --------------------------------------------------------------------------------

    /// <summary>Accept edits, for an edit in a mode that asks; its commands always ask.</summary>
    protected override string? ModeAllowing(ToolCall call) =>
        call.Kind is ToolKind.Edit or ToolKind.Write && PermissionMode == AntigravityModes.Ask ? "acceptEdits" : null;

    /// <summary>Its own questions come as a form, as a server's would, and name their call: they're a question card.</summary>
    protected override bool HandleRequest(JsonNode id, string method, JsonObject parameters)
    {
        if (method != "elicitation/create" || AntigravityQuestions.From(parameters) is not { } questions)
        {
            return false;
        }
        _ = AskQuestionsAsync(id, questions);
        return true;
    }

    private async Task AskQuestionsAsync(JsonNode id, AntigravityQuestions questions)
    {
        var decision = await AskAsync(AgentCards.Question(RequestIdOf(id), questions.ToolCallId, questions.ForCard())).ConfigureAwait(false);
        await AnswerAsync(id, decision switch
        {
            AllowDecision allow => new JsonObject { ["action"] = "accept", ["content"] = questions.Answer(allow.UpdatedInput.GetObject("answers") ?? []) },
            DenyDecision => new JsonObject { ["action"] = "decline" },
            _ => new JsonObject { ["action"] = "cancel" },
        }).ConfigureAwait(false);
    }

    /// <summary>A plan is a file it asks for the user's word on. Written again in the same turn, the last is the plan.</summary>
    protected override void CallFinished(JsonObject update, ToolCall? call)
    {
        if (update.GetString("status") == "completed" && update.GetString("toolCallId") is { } callId && Subagents.AgentOf(update) is null
            && update.GetObject("args") is { } args && AntigravityToolCalls.AsksForFeedback(args)
            && (ChangeIn(update)?.After ?? args.GetString("Content")) is { Length: > 0 } text)
        {
            _plan = (callId, text);
        }
    }

    /// <summary>A new message moves it on from a plan still waiting: its card goes.</summary>
    protected override void PromptSending()
    {
        _plan = null;
        if (_planCard is { } card)
        {
            _planCard = null;
            Withdraw(card);
        }
    }

    /// <summary>It waits for nothing itself: its turn ends with the plan, and the card's answer is the next message.</summary>
    protected override void TurnEnding(TurnOutcome outcome)
    {
        if (_plan is { } plan && outcome == TurnOutcome.Completed)
        {
            _planCard = $"plan:{plan.CallId}";
            _ = OfferPlanAsync(AgentCards.Plan(_planCard, plan.CallId, plan.Text));
        }
        _plan = null;
    }

    private async Task OfferPlanAsync(PermissionRequest request)
    {
        var decision = await AskAsync(request).ConfigureAwait(false);
        try
        {
            switch (decision)
            {
                case AllowDecision allow:
                    await SetPermissionModeAsync(AgentCards.ModeAskedFor(allow) ?? AntigravityModes.Ask, Lifetime).ConfigureAwait(false);
                    await SayAsync(AgentCards.ImplementPlan).ConfigureAwait(false);
                    break;
                case DenyDecision deny when AgentCards.FeedbackOf(deny) is { } feedback:
                    await SayAsync(feedback).ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            Logger.LogWarning(ex, "Couldn't carry on after Antigravity's plan.");
        }
    }

    /// <summary>Sends what the user answered a plan's card with, as their message.</summary>
    private ValueTask SayAsync(string text) => SendUserMessageAsync(text, [], null, new MessageStamp(Guid.NewGuid().ToString(), FromUser: true), Lifetime);
}
