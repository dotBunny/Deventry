using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Transcripts;

namespace Deventry.Core.Copilot;

/// <summary>ACP replays messages as chunks. Join each message before giving it to the transcript view.</summary>
internal static class CopilotReplay
{
    public static IReadOnlyList<TranscriptItem> Read(ConcurrentQueue<JsonObject> updates, string? model, IReadOnlyCollection<string>? mcpServers = null)
    {
        var items = new List<TranscriptItem>();
        var text = new StringBuilder();
        var images = new List<MessageImage>();
        // A replay has no subagent.started: a subagent's words go to the one subagent call open, or are left out.
        var subagents = new CopilotSubagents();
        string? kind = null, id = null, parent = null;
        while (updates.TryDequeue(out var update))
        {
            var next = update.GetString("sessionUpdate");
            var agentId = CopilotSubagents.AgentOf(update);
            var nextParent = agentId is null ? null : subagents.ParentOf(agentId);
            if (next is "user_message_chunk" or "agent_message_chunk" or "agent_thought_chunk")
            {
                if (agentId is not null && nextParent is null)
                {
                    continue;
                }
                var nextId = update.GetString("messageId");
                if (next != kind || nextId != id || nextParent != parent)
                {
                    Flush();
                    kind = next;
                    id = nextId;
                    parent = nextParent;
                }
                var content = update.GetObject("content");
                if (content?.GetString("type") == "text")
                {
                    text.Append(content.GetString("text"));
                }
                else if (kind == "user_message_chunk" && content?.GetString("type") == "image"
                    && MessageImage.FromBase64(content.GetString("mimeType"), content.GetString("data")) is { } image)
                {
                    images.Add(image);
                }
            }
            else if (next == "tool_call")
            {
                Flush();
                var toolUse = CopilotSession.ToolUse(update, model, nextParent, mcpServers);
                if (toolUse.Content is [ToolUseBlock block])
                {
                    subagents.Called(block.Id, block.Call);
                }
                items.Add(new TranscriptMessage(toolUse));
            }
            else if (next == "tool_call_update" && CopilotSession.ToolResult(update, nextParent) is { } result)
            {
                Flush();
                subagents.Ended(update.GetString("toolCallId")!);
                items.Add(new TranscriptMessage(result));
            }
        }
        Flush();
        return items;

        void Flush()
        {
            if (text.Length == 0 && images.Count == 0)
            {
                return;
            }
            var message = text.ToString();
            if (kind == "user_message_chunk")
            {
                items.Add(new TranscriptPrompt(message) { Uuid = id, Images = [.. images] });
            }
            else
            {
                ContentBlock block = kind == "agent_thought_chunk" ? new ThinkingBlock(message, new JsonObject()) : new TextBlock(message, new JsonObject());
                items.Add(new TranscriptMessage(new AssistantMessage(id, model, [block], parent, null, new JsonObject())));
            }
            text.Clear();
            images.Clear();
        }
    }
}
