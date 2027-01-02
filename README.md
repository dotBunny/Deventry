# Deventry

> This was made for our own usage, it's not meant for everyone and is opinionated. The core pillar is to minimize token usage by default.

**An agentic development environment (ADE) for your desktop**, formerly Claudette. Deventry runs the coding agents you already use, Anthropic's [Claude Code](https://deventry.app/getting-started/how-deventry-uses-claude-code/), OpenAI's [Codex](https://deventry.app/codex/), [GitHub Copilot CLI](https://deventry.app/copilot/), [Google Antigravity CLI](https://deventry.app/antigravity/) and SpaceXSI's [Grok Build](https://deventry.app/grok/), in a real desktop window: every session in its own tab, every change ready to review, and your usage on screen the whole time. Any one of them is enough, and tabs on different agents sit side by side. It's light on tokens out of the box: it asks your agent for little on its own, and whatever else would spend them waits for you to turn it on.

It isn't a reimplementation. Each tab runs the real `claude`, `codex`, `copilot` or `agy`, with your own sign-in, settings, instructions and MCP servers, and Deventry draws it as proper native UI instead of a terminal. It runs on Windows, macOS and Linux (from source for now), and every change is built and tested on all three. Built with .NET 10 and Avalonia.

**[deventry.app](https://deventry.app)** · [Download](https://deventry.app/downloads/) · [The user guide](https://deventry.app/guide/) · [Changelog](CHANGELOG.md)

![Deventry: ten tabs over three game projects, one each on Codex, GitHub Copilot and Google Antigravity, a C++ conversation with tool calls and a code block, the Changed files tool window, each agent's usage in the header, and Joulene, the mascot, standing on the message box](docs/screenshots/standard-dark.png)

## What it does

The [website](https://deventry.app) has the tour, and [the guide](https://deventry.app/guide/) shows how to use every part of it. In short:

### Your choice of agent and model

| Agent | Runs on | Signed in with |
|---|---|---|
| **[Claude Code](https://deventry.app/getting-started/how-deventry-uses-claude-code/)** | Claude's models, or one your own computer serves with [Ollama or llama.cpp](https://deventry.app/accounts/ollama-and-llama-cpp-accounts/) | Your Claude plan, an API key, or [Amazon Bedrock, Google Cloud or Microsoft Foundry](https://deventry.app/accounts/cloud-provider-accounts/) |
| **[Codex](https://deventry.app/codex/)** | OpenAI's GPT models | Your ChatGPT plan, or an OpenAI API key |
| **[GitHub Copilot](https://deventry.app/copilot/)** | The models your Copilot plan has, or Auto, which picks one for each turn | Your GitHub account |
| **[Google Antigravity](https://deventry.app/antigravity/)** | Google's Gemini models, and the others your plan has | Your Google account, or a Gemini API key |
| **[Grok Build](https://deventry.app/grok/)** | The models Grok Build offers | Your Grok account, or an xAI API key |

Each folder remembers its agent, a thread can hand work to tabs on any of them, and a tab stopped at one agent's limit can offer to carry on in another. Claude Code has the most features in Deventry so far: [what each agent can do →](https://deventry.app/getting-started/choosing-an-agent/)

### Run a dozen sessions without losing track of any

One tab per session, grouped by project, each showing at a glance whether it's busy, waiting for you or done, with its branch, model and a ring for its context. `Ctrl+J` jumps to the next tab waiting for you, tabs open side by side, and worktree tabs give parallel sessions in one repository a branch each. [Tabs and sessions →](https://deventry.app/tabs/)

### Plans, tasks and threads

The Tasks page follows your agent's plan as it writes it and every task it makes from it. Threads spread one job over several tabs: the thread's agent hands work to its sub-threads, whichever agents they run, and their results come back in one message. The agent map shows subagents as a tree while they fan out. [Plans, tasks and agents →](https://deventry.app/plans/) · [Threads →](https://deventry.app/threads/)

![A thread moving a Unity game to the Input System: its two sub-threads under it in the sidebar, the plan it approved (v2, with Changes from v1), its tasks two of seven done with who has each, and the SendMessage calls that handed work to the sub-threads](docs/screenshots/tasks-standard-dark.png)

### Know how fast you're burning your plan

Live meters for each agent's limits: Claude's and Codex's session and week, and Copilot's premium requests this month. With a projection: *"At this rate you'll hit the limit in 1h 05m"*. Open the header up for the charts, your burn rate and the tabs burning the most. Hit the limit mid-task, and the tab carries on by itself when it resets. And see where a tab's tokens went, turn by turn and call by call, what cost more than it needed to, and what your next message will cost. [Usage and limits →](https://deventry.app/usage/)

![The detailed usage header: the session chart heading for 90% just before the reset, the week with Fable's own line, the burn rate per hour, and the busiest tabs](docs/screenshots/header-standard-dark.png)

### Your plan for your projects, their API key for theirs

Run a project's tabs on an API key, Anthropic's or OpenAI's, kept in your OS's credential store, and see what it's spending. Or run them on a model your own computer serves, through Ollama or llama.cpp, for nothing and without an account. [Accounts →](https://deventry.app/accounts/)

### Review every change your agents make

Changed files, live, a real diff view with **Revert** for a hunk or a file, and ticks for what you've reviewed. Or send the diffs to your own tool. [Reviewing changes →](https://deventry.app/changes/)

![The diff view of StarfallCharacter.cpp: the include, the air control change and the grappling hook's component and bindings the agent added](docs/screenshots/diff-standard-dark.png)

### Your project's files, with your agents' changes marked

Open a project's files in a tab beside its sessions: an explorer, and an editor with your language's colors, find and replace, and a bar in the gutter beside every line an agent changed. Click one for the lines it replaced and **Revert**, or switch the file to a diff and back. It's for reading what an agent wrote and fixing a line of it, not an IDE. [Project files →](https://deventry.app/project-files/)

![starfall's Files tab: the explorer with the files the agent changed marked M, and StarfallCharacter.cpp open in the editor with bars in the gutter beside the include, the air control and the grappling hook's lines the agent added](docs/screenshots/files-standard-dark.png)

### Settings that say what they do

Each setting has a line saying what it does, and the search finds it by what you'd call it: "dark mode" finds **Theme**. Changes apply as you make them, each section has its own **Reset to defaults**, and Appearance shows your choices in a preview as you pick them. The window stays open beside your work, so you can see what a change does. [The Settings window →](https://deventry.app/settings/the-settings-window/)

![Settings on Appearance: its pages in groups down the left, and a preview of a message, thinking and a reply in the chosen style above the Look, Text, Accessibility and Deventry sections](docs/screenshots/settings-standard-dark.png)

### And the rest

- **A conversation built for code:** cards in their own colors, tool calls side by side as tiles, permission prompts and plans as cards, rewind and branch, find and export. [The conversation →](https://deventry.app/conversation/) · [The composer →](https://deventry.app/composer/)
- **Pick up anywhere:** History searches every agent's sessions, their replies too, the session library syncs Claude Code's and Codex's between your machines, and Remote Control carries a Claude Code tab on in the Claude app on your phone. [History and syncing →](https://deventry.app/history/)
- **Your tabs from Telegram or Discord:** a bot of your own tells you when a tab needs you or finishes, answers its prompts with a tap and passes on your replies, with your screenshots and files, at no cost in tokens. [Remote clients →](https://deventry.app/away/remote-clients/)
- **It knows your project:** tools for Unreal Engine, Unity and Godot, your own actions, Perforce, and GitHub, Jira and YouTrack tickets to start a tab on. [Project tools →](https://deventry.app/project-tools/)
- **It works while you don't:** timed messages start a tab at a time you choose, waking the computer for it, and it can shut down once your agents are done. [Away from your desk →](https://deventry.app/away/)
- **And more:** skills and plugins, videos made into frames, a scratch pad per project, split panes, a command palette. [Every feature →](https://deventry.app/guide/features/)
- **Three looks, light and dark:** Standard, dense and calm, Claude, after the Claude apps, and Codex, after the ChatGPT and Codex apps. [Styles and themes →](https://deventry.app/settings/styles-and-themes/)

<table>
  <tr>
    <td><img src="docs/screenshots/standard-light.png" alt="The Standard style, light"></td>
    <td><img src="docs/screenshots/claude-dark.png" alt="The Claude style, dark"></td>
  </tr>
  <tr>
    <td align="center">Standard, light</td>
    <td align="center">Claude, dark</td>
  </tr>
</table>

### Joulene keeps you company

![Joulene climbing up onto the message box, then dancing, tossing a ball, sitting on the edge, juggling, hammering, bursting into confetti, twirling, blowing a heart and falling off behind the box to climb back up](docs/screenshots/joulene.gif)

Joulene, the app's pixel mascot, stands on the message box while you work: she hammers while your agent edits, juggles a ball for each subagent, waves when it needs you and throws confetti when the task list is done. [Meet her →](https://deventry.app/joulene/)

## Getting started

You need one agent: Claude Code, Codex, GitHub Copilot CLI, Google Antigravity CLI or Grok Build. Deventry finds the ones you have on your `PATH`; with none, its start screen installs Claude Code, Codex or Grok Build for you, or gives you Copilot's or Antigravity's command, and signs you in. The guide's [Getting started](https://deventry.app/getting-started/) takes you through it.

- **Windows:** the MSIX from the [Downloads page](https://deventry.app/downloads/).
- **macOS:** the `.dmg` from the [Downloads page](https://deventry.app/downloads/).
- **Linux:** build it from source, as below. [Installing on Linux](https://deventry.app/getting-started/installing-on-linux/) goes step by step, from installing .NET to a launcher in your app menu.
- **From source** (Windows, macOS or Linux), with the .NET SDK that `global.json` names: run the script for your system, at the checkout's root. It builds Deventry in Release, again only where something has changed, and starts it. Anything after its name goes to Deventry, such as `--folder <path>` to open a tab there.

  ```sh
  run-windows.bat     # Windows, or double-click it
  ./run-macos.sh      # macOS
  ./run-linux.sh      # Linux
  ```

  `dotnet run --project src/Deventry.App` builds and starts it in Debug instead. [Running from source](https://deventry.app/getting-started/running-from-source/) has the details.

### Try it without an account

`tools/Deventry.Demo` builds a demo, the one in these screenshots: three game projects (Unreal in C++, Unity in C#, and Godot), ten tabs including a thread with two sub-threads, two on a studio's API key, and one each on Codex, GitHub Copilot and Google Antigravity, past sessions for History, and a usage history, with stand-ins for the agents. It needs no account and spends no tokens. An installed Deventry has it too: **Try the demo**, on its start screen.

```sh
dotnet run --project tools/Deventry.Demo -- <empty folder>
```

It prints the environment variables to start Deventry with. On Windows, `tools/Deventry.Demo/screenshots.ps1 -Projects C:\Demo` takes these screenshots again.

## Getting help

The [user guide](https://deventry.app/guide/) shows how to use every part of Deventry. Ask questions on [dotBunny's Discord](https://deventry.app/discord/), and report problems in [GitHub issues](https://github.com/dotBunny/Deventry/issues): **Report an issue**, at the foot of Deventry's Settings, starts one with the versions filled in.

## Contributing

[DESIGN.md](DESIGN.md) is the spec for every feature, and [CLAUDE.md](CLAUDE.md) covers the layout, rules and commands. The tests never touch a real account: they use stand-ins for the agents, a mock Messages API and recorded protocol fixtures.

```sh
dotnet build Deventry.slnx
dotnet test Deventry.slnx --filter "Category!=Live"
```

### Working with a coding agent

Open the repository root, or attach the repository to a cloud coding session. [AGENTS.md](AGENTS.md) is a short index to the contributor rules and the three project skills. Claude Code still uses [CLAUDE.md](CLAUDE.md), its original skills and its existing web setup.

| Client | Where to start |
|---|---|
| Claude Code | Use `/issues`, `/review-pr` or `/ci-failures` as before. |
| GitHub Copilot | The CLI and app can discover project skills. In Rider and other IDEs, [Copilot instructions](.github/copilot-instructions.md) point to the same rules. In the CLI, `copilot instruction list` and `copilot skill list` show what was found. |
| Codex | Use `/skills` or type `$` in the CLI or IDE extension. In a ChatGPT desktop coding project, use the skill picker where available. |
| Antigravity | Open the workspace or attach the repository to a remote agent. Look for `AGENTS.md` and the skills in `.agents/skills`. |
| Gemini CLI | In a trusted workspace, [project settings](.gemini/settings.json) include `AGENTS.md` alongside `GEMINI.md`. Check `/memory show` and request a skill by name. |

Review the workspace before granting trust. Discovery varies by client, version and cloud environment. If a skill isn't listed, ask the agent to read `AGENTS.md` and the original [issues](.claude/skills/issues/SKILL.md), [review-pr](.claude/skills/review-pr/SKILL.md) or [ci-failures](.claude/skills/ci-failures/SKILL.md) file. The `.agents/skills` entries point to those same workflows. Use just one entry per task. A chat without repository access needs the files supplied explicitly.

For a manual setup, run `dotnet --version` at the repository root to check the SDK against [global.json](global.json). If it's missing, stop and report it rather than changing the pin or installing tools without permission. Restore packages when needed, then build and test without an agent CLI:

```sh
dotnet restore Deventry.slnx --locked-mode
dotnet build Deventry.slnx --no-restore
dotnet test Deventry.slnx --no-build --filter "Category!=RealCli&Category!=Live"
```

If a cloud environment can't reach the package feed and lacks cached dependencies, report the blocked restore. No new startup hooks or automatic installs are required.

## License

[MIT](LICENSE)
