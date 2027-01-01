using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// The demo's Google Antigravity tab (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"; §11, "Demo mode"): its
/// conversation as ACP replays it, which the stand-in (<see cref="StandInAntigravity"/>) sends back when the tab loads its
/// session, and the session's files, for History.
/// </summary>
public static class DemoAntigravity
{
    /// <summary>
    /// In a conversation's folder: its updates, one a line, which the stand-in replays for <c>session/load</c> and keeps
    /// adding to. <c>agy</c> itself keeps them in the conversation's database.
    /// </summary>
    public const string UpdatesFileName = "deventry-updates.jsonl";

    /// <summary>The demo tab's session.</summary>
    public const string Session = "c2d81f64-90ab-4e37-8f15-6b3a7e9d0c52";

    public const string TabId = "tab-antigravity";

    public const string Name = "Camera shake on hard landings";

    /// <summary>The model the demo's tab is on, which a new session starts on too.</summary>
    public const string Model = "gemini-4-neon";

    public const string Effort = "high";

    /// <summary>The account the demo's Antigravity says it's signed in to.</summary>
    public const string SignedInAs = "Signed in as " + Core.Demo.DemoHome.Email;

    /// <summary>
    /// The demo plan's limits, as <c>agy usage --json</c> says them: how much is left of each. Their windows end at times
    /// counted from a fixed one, so asking again says the same windows.
    /// </summary>
    internal static JsonObject Usage(DateTimeOffset now) => new()
    {
        ["status"] = "SUCCESS",
        ["command"] = new JsonObject
        {
            ["name"] = "usage",
            ["data"] = new JsonObject
            {
                ["groups"] = new JsonArray(
                    Group("Gemini Models", Bucket("gemini-5h", "5h", 0.78, now), Bucket("gemini-weekly", "weekly", 0.69, now)),
                    Group("Claude and GPT models", Bucket("3p-5h", "5h", 0.95, now), Bucket("3p-weekly", "weekly", 0.86, now))),
            },
        },
    };

    private static JsonObject Group(string name, params JsonNode[] buckets) => new() { ["name"] = name, ["buckets"] = new JsonArray(buckets) };

    private static JsonNode Bucket(string id, string window, double left, DateTimeOffset now)
    {
        var length = window == "5h" ? TimeSpan.FromHours(5) : TimeSpan.FromDays(7);
        return new JsonObject
        {
            ["id"] = id,
            ["window"] = window,
            ["remaining_fraction"] = left,
            ["reset_time"] = new DateTimeOffset(((now.UtcTicks / length.Ticks) + 1) * length.Ticks, TimeSpan.Zero).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    /// <summary>The demo's models, by their own ids, with the levels each has.</summary>
    internal static IReadOnlyList<(string Id, string Name, string[] Levels)> Models { get; } =
    [
        (Model, "Gemini 4 Neon", ["low", "medium", "high", "xhigh"]),
        ("gemini-4-carbon", "Gemini 4 Carbon", ["low", "medium", "high"]),
        ("gemini-3.8-flash", "Gemini 3.8 Flash", ["low", "medium", "high"]),
    ];

    /// <summary>What a session says of its models, and the model, level and mode it's at.</summary>
    internal static JsonObject Started(string model, string effort, string mode) => new()
    {
        ["models"] = new JsonObject
        {
            ["availableModels"] = new JsonArray([.. Models.SelectMany(m => m.Levels.Select(level => (JsonNode)new JsonObject { ["modelId"] = $"{m.Id}-{level}", ["name"] = $"{m.Name} ({level})" }))]),
            ["currentModelId"] = $"{model}-{effort}",
        },
        ["modes"] = new JsonObject
        {
            ["currentModeId"] = mode,
            ["availableModes"] = new JsonArray(
                new JsonObject { ["id"] = AntigravityModes.Ask, ["name"] = "Default" },
                new JsonObject { ["id"] = AntigravityModes.AcceptEdits, ["name"] = "Accept edits" },
                new JsonObject { ["id"] = AntigravityModes.Plan, ["name"] = "Plan" }),
        },
        ["configOptions"] = ConfigOptions(model, effort),
    };

    internal static JsonArray ConfigOptions(string model, string effort) =>
    [
        Option("model", model, Models.Select(m => (m.Id, m.Name))),
        Option("thought_level", effort, (Models.FirstOrDefault(m => m.Id == model).Levels ?? []).Select(level => (level, level))),
    ];

    private static JsonObject Option(string id, string value, IEnumerable<(string Value, string Name)> options) => new()
    {
        ["id"] = id,
        ["type"] = "select",
        ["currentValue"] = value,
        ["options"] = new JsonArray([.. options.Select(o => (JsonNode)new JsonObject { ["value"] = o.Value, ["name"] = o.Name })]),
    };

    /// <summary>What the demo's state remembers Antigravity offered, so the tab's row names its model before the tab starts.</summary>
    public static IReadOnlyList<ModelInfo> Offered { get; } = OfferedModels();

    private static IReadOnlyList<ModelInfo> OfferedModels()
    {
        var started = Started(Model, Effort, AntigravityModes.Ask);
        return AntigravityModels.FromSession(started, AntigravityModels.OptionIn(started)!.GetArray("options")!.OfType<JsonObject>(), Model);
    }

    /// <summary>The file a conversation's updates are kept in.</summary>
    public static string UpdatesFile(string home, string session) => Path.Combine(home, "brain", session, UpdatesFileName);

    /// <summary>
    /// Writes the tab's conversation and its session's files into <paramref name="home"/>, an hour or two before
    /// <paramref name="now"/>, about the project in <paramref name="folder"/>; returns the tab.
    /// </summary>
    public static TabState Write(string home, string folder, DateTimeOffset now)
    {
        var ended = now.AddMinutes(-80);
        var player = Path.Combine(folder, "Source", "Starfall", "Player");
        const string Ask = "Landing from a height feels weightless. Shake the camera on a hard landing, harder the faster you hit the ground.";
        const string Go = "Do that, and give players a way to turn it off.";
        const string Plan = """
            Nothing listens for landings yet, and the engine already announces them: `ACharacter` raises `LandedDelegate` while the character still has its falling speed. I'd put the shake in a small component of its own:

            - **Nothing below 900 cm/s.** An ordinary jump leaves the ground at 700 and lands at about the same, so it stays still.
            - **Full strength at 2,400 cm/s**, and in proportion between the two.
            - **Only for the player's own camera**, so nobody else's landings shake it.

            Shall I go ahead?
            """;
        const string Done = """
            Hard landings shake the camera now, from 900 cm/s and up, at full strength from 2,400.

            - `ULandingShakeComponent` goes on the character. Give it your camera shake in its **Shake** property.
            - **Shake On Landing** turns it off. It's readable and writable from Blueprint, so your settings menu can bind to it.

            The new tests pass, with the ones you had. To feel it, drop from the bell tower: that's about 2,000 cm/s.
            """;
        const string Listens = "Add a component that listens for landings", Scales = "Scale the shake by the landing's speed", Tests = "Run the tests";
        var c = new Steps();
        c.Say("user_message_chunk", Ask);
        c.Say("agent_thought_chunk", "A landing's strength is the speed it ends. First, what the character does when it lands, and how fast a plain jump comes down.");
        c.Call("run_command", "execute", "rg -n \"Landed|CameraShake\" Source", new JsonObject { ["CommandLine"] = "rg -n \"Landed|CameraShake\" Source", ["toolSummary"] = "Look for landings and camera shakes" },
            "Command exited with code 1.\n\nCommand output:\n");
        c.Call("read_file", "read", "File StarfallCharacter.cpp", new JsonObject { ["Path"] = Path.Combine(player, "StarfallCharacter.cpp") }, CharacterExcerpt);
        c.Say("agent_message_chunk", Plan);
        c.Say("user_message_chunk", Go);
        c.Plan((Listens, "in_progress"), (Scales, "pending"), (Tests, "pending"));
        c.Create(Path.Combine(player, "LandingShakeComponent.h"), Header);
        c.Create(Path.Combine(player, "LandingShakeComponent.cpp"), Source);
        c.Plan((Listens, "done"), (Scales, "done"), (Tests, "in_progress"));
        c.Call("run_command", "execute", RunTests, new JsonObject { ["CommandLine"] = RunTests, ["toolSummary"] = "Run the automation tests" },
            "Command exited with code 0.\n\nCommand output:\nStarfall.Player.LandingShake.JumpIsStill: Success\nStarfall.Player.LandingShake.GrowsWithSpeed: Success\n6 tests, 6 succeeded\n");
        c.Plan((Listens, "done"), (Scales, "done"), (Tests, "done"));
        c.Say("agent_message_chunk", Done);
        AntigravityDemo.WriteSession(home, Session, folder, Name, ended, [(Ask, Plan), (Go, Done)]);
        File.WriteAllLines(UpdatesFile(home, Session), c.Updates.Select(u => u.ToJsonString()));

        return new TabState
        {
            Id = TabId,
            Folder = folder,
            Agent = AntigravityAgent.KindName,
            SessionId = Session,
            UserName = Name,
            Overrides = new TabOverrides { Model = Model, Effort = Effort },
            SessionStartedAt = ended.AddMinutes(-8),
        };
    }

    /// <summary>A conversation's updates as <c>agy</c> replays them: a prompt with no id, and each other step's in its id.</summary>
    private sealed class Steps
    {
        public List<JsonObject> Updates { get; } = [];

        public void Say(string kind, string text) => Updates.Add(Message(kind, kind == "user_message_chunk" ? null : Updates.Count, text));

        public void Call(string tool, string kind, string title, JsonObject args, string result) =>
            Updates.Add(Finished(DemoAntigravity.Call($"call-{Updates.Count}", tool, kind, title, args), "tool_call", result));

        public void Plan(params (string Title, string Status)[] steps) =>
            Updates.Add(Finished(DemoAntigravity.Call($"call-{Updates.Count}", AntigravityToolCalls.StepsTool, "other", "Run update_steps", new JsonObject
            {
                ["steps"] = new JsonArray([.. steps.Select(s => (JsonNode)new JsonObject { ["title"] = s.Title, ["status"] = s.Status })]),
            }), "tool_call"));

        public void Create(string path, string content)
        {
            content = content.ReplaceLineEndings("\n");
            var update = Finished(DemoAntigravity.Call($"call-{Updates.Count}", AntigravityToolCalls.WriteTool, "edit", $"File {Path.GetFileName(path)}", new JsonObject { ["Path"] = path, ["Content"] = content }), "tool_call");
            update["content"] = new JsonArray(new JsonObject { ["type"] = "diff", ["path"] = path, ["newText"] = content });
            Updates.Add(update);
        }
    }

    /// <summary>A message's text as one chunk: <c>user_message_chunk</c>, <c>agent_message_chunk</c> or <c>agent_thought_chunk</c>.</summary>
    /// <param name="step">The step it's in, which a copy can go on from; a prompt's isn't said.</param>
    internal static JsonObject Message(string kind, int? step, string text)
    {
        var update = new JsonObject
        {
            ["sessionUpdate"] = kind,
            ["content"] = new JsonObject { ["type"] = "text", ["text"] = text.ReplaceLineEndings("\n") },
        };
        if (step is { } at)
        {
            update["messageId"] = $"step-{at}";
        }
        return update;
    }

    /// <summary>A tool call as it starts: its tool's name and arguments, which ACP leaves out, besides what ACP says of it.</summary>
    internal static JsonObject Call(string id, string tool, string kind, string title, JsonObject args) => new()
    {
        ["sessionUpdate"] = "tool_call",
        ["toolCallId"] = id,
        ["name"] = tool,
        ["args"] = args,
        ["status"] = "in_progress",
        ["kind"] = kind,
        ["title"] = title,
        ["rawInput"] = args.DeepClone(),
    };

    /// <summary><paramref name="call"/> finished, with what it returned.</summary>
    /// <param name="sessionUpdate"><c>tool_call_update</c> as it happens, and <c>tool_call</c> in a replay, which has it once.</param>
    internal static JsonObject Finished(JsonObject call, string sessionUpdate, string? result = null)
    {
        var finished = call.DeepClone().AsObject();
        finished["sessionUpdate"] = sessionUpdate;
        finished["status"] = "completed";
        if (result is not null)
        {
            finished["rawOutput"] = result;
            finished["content"] = new JsonArray(new JsonObject { ["type"] = "content", ["content"] = new JsonObject { ["type"] = "text", ["text"] = result } });
        }
        return finished;
    }

    private const string RunTests = "UnrealEditor-Cmd Starfall.uproject -ExecCmds=\"Automation RunTests Starfall\" -unattended";

    private const string CharacterExcerpt = """
        Showing lines 1-10 of 44
        #include "Player/StarfallCharacter.h"
        #include "EnhancedInputComponent.h"
        #include "GameFramework/CharacterMovementComponent.h"
        #include "InputActionValue.h"

        AStarfallCharacter::AStarfallCharacter()
        {
            GetCharacterMovement()->AirControl = 0.35f;
            GetCharacterMovement()->JumpZVelocity = 700.f;
        }
        """;

    private const string Header = """
        #pragma once

        #include "CoreMinimal.h"
        #include "Components/ActorComponent.h"
        #include "LandingShakeComponent.generated.h"

        class UCameraShakeBase;

        /** Shakes the player's camera when its character lands hard, harder the faster it was falling. */
        UCLASS(ClassGroup = (Camera), meta = (BlueprintSpawnableComponent))
        class STARFALL_API ULandingShakeComponent : public UActorComponent
        {
            GENERATED_BODY()

        public:
            /** Players can turn it off, from the settings menu. */
            UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Landing")
            bool bShakeOnLanding = true;

            /** How strong a landing at Speed is, from 0 to 1. */
            float StrengthAt(float Speed) const;

        protected:
            virtual void BeginPlay() override;

            UFUNCTION()
            void OnLanded(const FHitResult& Hit);

            UPROPERTY(EditDefaultsOnly, Category = "Landing")
            TSubclassOf<UCameraShakeBase> Shake;

            /** An ordinary jump lands at about 700. */
            UPROPERTY(EditDefaultsOnly, Category = "Landing")
            float QuietSpeed = 900.f;

            UPROPERTY(EditDefaultsOnly, Category = "Landing")
            float FullSpeed = 2400.f;
        };

        """;

    private const string Source = """
        #include "Player/LandingShakeComponent.h"
        #include "GameFramework/Character.h"
        #include "GameFramework/PlayerController.h"

        void ULandingShakeComponent::BeginPlay()
        {
            Super::BeginPlay();
            CastChecked<ACharacter>(GetOwner())->LandedDelegate.AddDynamic(this, &ULandingShakeComponent::OnLanded);
        }

        float ULandingShakeComponent::StrengthAt(float Speed) const
        {
            return FMath::GetMappedRangeValueClamped(FVector2D(QuietSpeed, FullSpeed), FVector2D(0.f, 1.f), Speed);
        }

        void ULandingShakeComponent::OnLanded(const FHitResult& Hit)
        {
            // Landing is announced before the movement stops, so this is still the falling speed.
            const ACharacter* Character = CastChecked<ACharacter>(GetOwner());
            const float Strength = StrengthAt(-Character->GetVelocity().Z);
            APlayerController* Player = Character->GetController<APlayerController>();
            if (bShakeOnLanding && Shake && Strength > 0.f && Player && Player->IsLocalController())
            {
                Player->ClientStartCameraShake(Shake, Strength);
            }
        }

        """;
}
