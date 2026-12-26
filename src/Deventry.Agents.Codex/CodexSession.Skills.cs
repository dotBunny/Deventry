using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Files;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.Agents.Codex;

public sealed partial class CodexSession
{
    private string _skillFolder = "";
    private string? _skillsNotice;
    private bool _sentSkillFolders;

    public event Action? SkillsChanged;

    public bool CanReloadSkills { get; internal set; } = true;

    public Task<SkillCatalog> ReadSkillsAsync(CancellationToken cancellationToken) =>
        ListSkillsAsync(_skillFolder, forceReload: false, cancellationToken);

    public async Task ReloadSkillsAsync(SkillPreferences preferences, CancellationToken cancellationToken)
    {
        if (!CanReloadSkills || State != SessionState.Idle)
        {
            throw new InvalidOperationException("This Codex session can't reload skills now.");
        }
        if (_sentSkillFolders || preferences.Folders.Count > 0)
        {
            if (preferences.Folders.Any(p => !IsAvailable(p)))
            {
                throw new InvalidOperationException("Check or detach missing or linked skill folders in Skills & plugins.");
            }
            await SetSkillFoldersAsync(preferences.Folders, cancellationToken).ConfigureAwait(false);
        }
        await ListSkillsAsync(_skillFolder, forceReload: true, cancellationToken).ConfigureAwait(false);
        _skillsNotice = "Codex rescanned its skills. This doesn't replace instructions already in the conversation.";
    }

    private async Task AttachSkillFoldersAsync(IReadOnlyList<string> folders, CancellationToken cancellationToken)
    {
        try
        {
            var available = folders.Where(IsAvailable).ToArray();
            if (available.Length != folders.Count)
            {
                _skillsNotice = "Skipped missing or linked skill folders. Check the paths in Skills & plugins or detach them.";
            }
            if (available.Length > 0)
            {
                await SetSkillFoldersAsync(available, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or TimeoutException or ArgumentException)
        {
            // Older servers can still start the tab with their native skills.
            _skillsNotice = $"Couldn't confirm the extra skill folders. {ex.Message}";
        }
    }

    private static bool IsAvailable(string path) => SkillFiles.Unlinked(path) && Directory.Exists(path);

    private async Task SetSkillFoldersAsync(IReadOnlyList<string> folders, CancellationToken cancellationToken)
    {
        var roots = new JsonArray();
        foreach (var folder in folders.Select(FolderHistory.Normalize).Distinct(ChangedFiles.PlatformPathComparer))
        {
            roots.Add(folder);
        }
        // Even an unanswered set may have taken effect. Detach must replace it with the empty list.
        _sentSkillFolders = true;
        await SkillRequestAsync("skills/extraRoots/set", new JsonObject { ["extraRoots"] = roots }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SkillCatalog> ListSkillsAsync(string folder, bool forceReload, CancellationToken cancellationToken)
    {
        var result = await SkillRequestAsync("skills/list", new JsonObject
        {
            ["cwds"] = new JsonArray(folder),
            ["forceReload"] = forceReload,
        }, cancellationToken).ConfigureAwait(false);
        if (result.GetArray("data") is not [JsonObject entry] || entry.GetString("cwd") is not { } cwd
            || !ChangedFiles.PlatformPathComparer.Equals(cwd, folder) || entry.GetArray("skills") is not { } skills)
        {
            throw new InvalidOperationException("Codex didn't report skills for this folder.");
        }

        var rows = new List<SkillEntry>();
        var notices = new List<string>();
        if (_skillsNotice is not null)
        {
            notices.Add(_skillsNotice);
        }
        foreach (var node in skills)
        {
            if (node is not JsonObject skill || skill.GetString("name") is not { Length: > 0 } name)
            {
                continue;
            }
            var scope = skill.GetString("scope");
            var source = scope switch
            {
                "user" => "User",
                "repo" => "Project",
                "admin" => "Admin",
                "system" => "System",
                _ => "Unknown scope",
            };
            var description = skill.GetString("description") ?? skill.GetObject("interface")?.GetString("shortDescription")
                ?? skill.GetString("shortDescription") ?? "";
            rows.Add(new(name, description, source, skill.GetString("path"), skill.GetString("pluginId"),
                skill.GetBool("enabled"), Project: scope == "repo"));
        }
        if (rows.Count != skills.Count)
        {
            notices.Add("Some skill entries couldn't be read.");
        }
        foreach (var error in entry.GetArray("errors")?.OfType<JsonObject>() ?? [])
        {
            notices.Add($"{error.GetString("path") ?? folder}: {error.GetString("message") ?? "Could not read skills."}");
        }
        return new(rows, Notice: notices.Count == 0 ? null : string.Join(Environment.NewLine, notices));
    }

    // Just the handshake, never model discovery, an account request, a thread or a prompt.
    internal async Task WritePersonalSkillAsync(string profile, string folder, string path, bool enabled, CancellationToken cancellationToken)
    {
        string? actual;
        try
        {
            actual = await InitializeAsync("0.0.0", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CodexRequestException or ClaudeSessionExitedException)
        {
            throw new InvalidOperationException("Couldn't initialize Codex to confirm the profile.", ex);
        }
        if (actual is null || !Path.IsPathFullyQualified(actual) || !RealPath.Same(actual, profile))
        {
            throw new InvalidOperationException("Codex didn't confirm the default profile.");
        }
        var list = await ListSkillsAsync(folder, forceReload: false, cancellationToken).ConfigureAwait(false);
        // Codex spells a skill reached through a link its own way.
        var matches = list.Skills.Where(s => s.Path is { } listed && RealPath.Same(listed, path)).ToArray();
        if (matches is not [{ Source: "User", Plugin: null, Enabled: not null }])
        {
            throw new InvalidOperationException("Codex couldn't confirm a single personal skill at this path.");
        }
        if (matches[0].Enabled == enabled)
        {
            return;
        }
        var result = await SkillRequestAsync("skills/config/write",
            new JsonObject { ["path"] = matches[0].Path, ["enabled"] = enabled }, cancellationToken).ConfigureAwait(false);
        if (result.GetBool("effectiveEnabled") != enabled)
        {
            throw new InvalidOperationException("Codex didn't confirm the requested skill setting.");
        }
    }

    private async Task<JsonObject> SkillRequestAsync(string method, JsonObject parameters, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await RequestAsync(method, parameters, DefaultTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (CodexRequestException ex) when (ex.IsUnknownMethod)
        {
            CanReloadSkills = false;
            throw new NotSupportedException($"This Codex doesn't support {method}. Check for an update.", ex);
        }
        catch (CodexRequestException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
        catch (ClaudeSessionExitedException ex)
        {
            throw new InvalidOperationException("Codex exited before confirming the request.", ex);
        }
    }
}
