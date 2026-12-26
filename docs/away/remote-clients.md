---
title: Remote clients
parent: Away from your desk
nav_order: 4
summary: "Your tabs from your phone, through a Telegram or Discord bot that Deventry runs itself: told when a tab needs you or finishes, its prompts answered with a tap, and messages, images and files sent by replying."
---

# Remote clients

Deventry can talk to you through a bot of your own, in Telegram or Discord, while you're away from the computer. The bot tells you when a tab needs you or finishes, shows what each tab is doing, and lets you answer its prompts with a tap, send it a message by replying, with a screenshot or a file if you like, or stop it. Claude, the tools and the files stay on your computer: the bot only carries what Deventry already shows.

Deventry talks to the bot itself, so listing your tabs, reading what they're doing and answering prompts cost no tokens. Only a message you send a tab does, as typing it at the desk would.

Each way in is a *remote client*: a Telegram bot, or a Discord bot on your own Discord account.

Settings has a group for them, **Remote clients**, at the end of its sidebar: **All clients** for what they all share, then a page for each: **Telegram** and **Discord**.

{% include shot.html name="guide/away/remote-clients" alt="Settings on Remote clients → Telegram, before a bot is set up: The bot, with Use a Telegram bot off and a note in yellow that Telegram can read bot chats; Bot, with No bot yet and Set token…; Paired with, with No account is paired yet and Pair an account… disabled; and below, Thinking, with Send Claude's thinking off and what it sends. The sidebar's last group, Remote clients, has All clients, then Telegram and Discord, each marked Off." %}

## Not the Claude app

[The Claude app](the-claude-app.md) is Claude Code's own link to one tab at a time, which needs a claude.ai subscription and keeps the connected tab's conversation on Anthropic's servers. Remote clients are Deventry's own: they cover every tab at once, whatever account it runs under, and nothing about your tabs goes to Anthropic. You can use either, or both.

## Setting up a Telegram bot

You make the bot in Telegram, once, and give Deventry its token.

1. In Telegram, open [@BotFather](https://t.me/BotFather) and send it `/newbot`.
2. Give the bot a name, then a username that ends in `bot`. BotFather answers with the bot's token, a line like `123456789:AAH…`.
3. In Deventry, open Settings → Remote clients → **Telegram** and turn on **Use a Telegram bot**. Until you do, the sidebar says *Off* after **Telegram**; once it's on, it says how the bot is doing: *Connected*, *Connecting…*, or *Not paired* or *Needs you* in the warning color.
4. Choose **Set token…**, paste the token and choose **Save token**.

Deventry keeps the token only in your computer's credential store (Credential Manager on Windows, the Keychain on macOS, the Secret Service on Linux): never in its settings, and it doesn't sync. Under **Bot**, Settings shows the bot's `@username` once Telegram has said it, and whether it's **Connected**.

There's no server to set up, and no port to open: Deventry asks Telegram for the bot's messages, so it works behind any router. Telegram lets only one program do that for a bot, so each computer needs a bot of its own. If another Deventry or another program already uses the bot, Settings says so, and Deventry tries again each minute.

If the bot already sends its messages to a web address (a *webhook*), Deventry can't listen to it, and Settings says so. **Use it for Deventry anyway** takes the web address away; Deventry never does that by itself.

To stop using the bot, turn **Use a Telegram bot** off. **Remove…** takes the token off this computer; the bot itself, and its chats, stay in Telegram.

## Setting up a Discord bot

You make the bot in Discord's Developer Portal, once, as an app that goes on your own Discord account rather than in a server, and give Deventry its token.

1. Open the [Developer Portal](https://discord.com/developers/applications), signed in to Discord, and choose **New Application**. Give it a name.
2. Under **Installation**, in **Installation Contexts**, tick **User Install** and untick **Guild Install**, so the bot can go on your account and in no server.
3. Under **Bot**, choose **Reset Token** and copy the token, three parts with dots between them.
4. In Deventry, open Settings → Remote clients → **Discord**, turn on **Use a Discord bot**, choose **Set token…**, paste the token and choose **Save token**.

Deventry keeps the token only in your computer's credential store, as it does Telegram's. Under **Bot**, Settings shows the bot's name and whether it's **Connected**. Discord itself shows the bot offline even then: it shows someone's status only to people who share a server with them, and the bot is in none.

{% include shot.html name="guide/away/remote-clients-discord" alt="Settings on Remote clients → Discord, before a bot is set up: The bot, with Use a Discord bot off and a note in yellow that Discord can read direct messages; Bot, with No bot yet, how to make one in the Developer Portal, and Set token…; Paired with, with Pair an account… disabled; and below, Thinking, with Send Claude's thinking off and what it sends." %}

### What the app needs

Nothing beyond going on your account. It's in no server, so it asks for no permissions, and Deventry asks Discord only for its direct messages. In the Developer Portal:

| Where | Setting | Why |
|---|---|---|
| **Installation** → **Installation Contexts** | **User Install** on, **Guild Install** off | It goes on your account, in no server. |
| **Installation** → **Default Install Settings** → **User Install** | The `applications.commands` scope, the only one there | It puts the bot's commands in your **/** menu. An install to an account takes no permissions. |
| **Installation** → **Install Link** | Either | Deventry's QR code is a link of its own. |
| **Bot** → **Privileged Gateway Intents** | All off | Deventry asks only for direct messages, which isn't a privileged intent, and Discord gives a direct message's text without **Message Content Intent**. |
| **Bot** → **Public Bot** | Either | It's about who can add the bot to a server. Anyone who adds it to their own account gets no answer unless you've paired them. |
| **Bot** → **Requires OAuth2 Code Grant** | Off | With it on, the link that adds the bot fails. |
| **General Information** → **Interactions Endpoint URL** | Empty | With an address there, the bot's commands and buttons go to it instead of to Deventry. |

There's no server to set up here either: Deventry keeps a connection open to Discord, as Discord's own bots do. Discord lets two programs use one bot, but only one can answer its buttons, so each computer needs an app of its own; if another Deventry or another program answers first, Settings says so.

If Settings says the app can't be added to a Discord account, tick **User Install** under **Installation**. If it says the app sends its commands to a web address, clear **Interactions Endpoint URL** under **General Information**. Then turn **Use a Discord bot** off and on again.

## Pairing your account

The bot answers only the accounts you pair with it. Anyone else who finds it gets no answer at all.

In Telegram:

1. In Settings → Remote clients → **Telegram**, choose **Pair an account…**. Deventry shows a QR code, and a code like `7KQ2-M9XD`.
2. Scan the QR code with your phone's camera. It opens the bot in Telegram; tap **Start**. Or send the bot `/start` and the code yourself.
3. The bot answers *Paired with Deventry on DESK.*, with your computer's name, and Settings lists your account under **Paired with**.

A code works once, for five minutes, and five wrong codes end it: choose **Pair an account…** again for a new one. To stop the bot answering an account, choose **Unpair…** beside it.

Only private chats with the bot count. Adding it to a group does nothing.

In Discord:

1. In Settings → Remote clients → **Discord**, choose **Pair an account…**. Deventry shows a QR code, **Open the link**, and a code like `7KQ2-M9XD`.
2. Scan the QR code with your phone's camera, or choose **Open the link** on this computer, and choose **Add to My Apps**. The bot is on your Discord account now.
3. In any chat in Discord, send `/pair` with the code. Only you see its answer.
4. Discord doesn't let a bot write to you before you've written to it, so the answer asks you to: open the bot's profile from the answer, choose **Message**, and send it `/help`. The bot answers in its direct messages, which is where it writes to you from then on.

If you've already written to the bot in its direct messages, send `/pair` there instead, and it welcomes you at once: *Paired with Deventry on DESK.*

## What the bot sends

Each message starts with the tab's name and its project.

- **A prompt.** *Allow this command?* with the command, *Allow editing Player.cs?*, Claude's question, or *Claude has a plan for you to review.* with the plan as a Markdown file; and the card's own answers as buttons: **Allow**, **Deny** and **Deny with a message…**; a question's options and **Answer in my own words**; a plan's **Approve, auto mode**, **Approve, accept edits**, **Approve, ask before edits** and **Keep planning…**. A button that takes words asks for them, and your next message is the answer; one where the words are optional also offers **Without a message**. A question with several parts comes a part at a time.
- **Thinking**, if you turn it on: each block of Claude's thinking as it's done, without a sound ([Claude's thinking](#claudes-thinking)).
- **A finished turn.** How long it took, where Claude's task list stands, the start of the reply, and the files it changed with their lines added and removed, with **Whole reply** and **Changed files**. A reply too long for a message comes as a Markdown file.
- **Images, videos and sounds**, if you turn them on: those Claude makes, as they show in the tab's Media window, without a sound ([Media Claude makes](#media-claude-makes)).
- **An error.** Why the tab stopped, *Claude Code stopped unexpectedly (exit code 3).*, with **Start it again**. If Claude Code needs you to sign in, the message says to do that at the desk.
- **Usage.** Usage alerts and your accounts' spend warnings, as the [notifications](notifications.md) say them.
- **Closing.** *Deventry on DESK is closing.* when you close Deventry, and, without a sound, that it's back when it starts again.

When a prompt is answered, anywhere, its message loses its buttons and says how: *Allowed from Telegram at 14:09*, *Answered at the desk at 14:31* or *No longer needed*. In Deventry, a card answered from your phone says where: *Answered from Telegram*, or *Answered from Discord*.

A prompt comes under whatever says its tab needs you. Pick a tab from `/tabs`, or send a message to a tab that's waiting on a prompt, and the prompt comes again under the tab's card or status, with its buttons; its message further up loses them and says *Asked again below.* While you're following a tab's status, its prompts always come to that chat, without a sound if they wouldn't have come otherwise.

Some cards can only be answered at the desk: an MCP server's form, whether to trust a folder, signing in and continuing under another account. Their messages say *Answer this at the desk.*

Buttons belong to the Deventry that sent them. After Deventry restarts, an old button says so and loses its buttons; `/tabs` gives you new ones.

## Claude's thinking

A bot can send you Claude's thinking while a turn works, so you can follow how Claude is going about it, and stop it or send it a message if it's going the wrong way, without going back to the desk. It's off for each bot until you turn it on: Settings → Remote clients → **Telegram** or **Discord** → **Thinking** → **Send Claude's thinking**.

- **What comes.** Each block of thinking as soon as Claude has finished it, not the pieces as they stream in, with the tab's name and how long Claude thought, *Thought for 12s*, as its row in the conversation says, then the thinking itself. Thinking too long for a message (4,096 characters in Telegram, 2,000 in Discord) comes as a Markdown file. Reply to it to send the tab a message, as with any of its messages.
- **Which.** The tab's own thinking, not its subagents', which would bury it when Claude fans out to several. A model that keeps its thinking to itself sends nothing to show, so nothing comes. A Codex tab's reasoning comes too.
- **When.** While the turn is still working: nothing waits for the turn to end. Whether it comes follows the same rules as a finished turn's message ([When messages come](#when-messages-come)), and it always comes without a sound of its own, since the turn's end makes the sound. Never while **What they say** is **Just what happened**, nor for a tab you keep from remote clients.

Claude's thinking can quote your code and the files it read, and the service sees it as it sees Claude's replies ([Privacy](#privacy)).

## Media Claude makes

A bot can send you the images, videos and sounds Claude makes as they show in the tab's [Media](../conversation/media.md) window, so you see the screenshot a browser tool took or the chart a script drew while the turn is still working, without going back to the desk. It's off for each bot until you turn it on: Settings → Remote clients → **Telegram** or **Discord** → **Media** → **Send the media Claude makes**.

Above the switch, a note in yellow says what turning it on means: the images, videos and sounds go to Telegram's or Discord's servers, which Deventry doesn't control, and stay in the chat; Deventry can't take them back. A screenshot or a recording shows whatever was on the screen or the page Claude captured, your code and anything private in it included.

- **Which.** Those Claude and its subagents make: a tool's screenshot or picture, and a file written during the turn, such as a PNG Claude wrote, a chart a command drew or a clip it recorded. Not one Claude only read or named that was already there, unless you turn on the switch under it (below). They're what the tab's Media window gains under **Agent**, less those. A file goes once: read again unchanged, it doesn't come again, but written again, it does.
- **What Claude reads.** Sometimes the picture you want is one Claude opened to look at: a render, a test's screenshot, or an image another program wrote. Turn on **Send the media Claude reads**, under **Send the media Claude makes**, and those come too, with *read* in the message: *The image Claude read*, *3 images Claude made or read*. It's off until you turn it on, and works on its own, so a bot can send what Claude reads without what it makes. Any image, video or sound on your computer that Claude reads goes, so think about what's in your projects before you turn it on.
- **When.** As they show in the Media window, while the turn works: what shows within a few seconds comes together, so the two screenshots Claude reads at once come as one album. Whether they come follows the same rules as a finished turn's message ([When messages come](#when-messages-come)), and they come without a sound of their own, since the turn's end makes the sound. What shows while you're at the desk doesn't come later. Never while **What they say** is **Just what happened**, nor for a tab you keep from remote clients.
- **How they come.** With the tab's name and its project, then what they are: *3 images Claude made*, *The video Claude made*. Images come as a photo, or several as an album in Telegram, or one message in Discord, up to ten at a time; past that, the message says how many more there are, and they're in the tab's Media window. Reply to them to send the tab a message, as with any of its messages.
- **What kinds.** PNG, JPEG, GIF (its first frame), WebP and BMP images, made smaller if they're more than 4,096 pixels across or 10 MB. Telegram sends a picture too tall or wide for a photo, such as a whole page's screenshot, as a file. Videos and sounds come as their files, which Telegram plays if they're MP4, MP3 or M4A, and Discord plays as it can; one larger than 10 MB is named instead, with where it is: *day.mp4 is 24 MB, too large to send here. It's in the tab's Media window.*

## Talking to a tab

- **Reply** to any of the bot's messages, with Telegram's or Discord's reply, to send your message to that message's tab.
- **`/to`** picks the tab your plain messages go to, from buttons, or by name: `/to grappling`. A tab's **Send my next messages here** does the same.
- A plain message with no tab picked gets the tabs as buttons, *Which tab is this for?*, and goes once you pick one.

The bot answers *Sent to Grappling hook.*, and that message then shows what the tab is doing and for how long, updated as it works, with **Stop**. The turn's end comes as a new message, which makes your phone buzz.

Your message reaches Claude as if you'd typed it at the desk: it waits its turn while Claude is working, and its card says *You, from Telegram* (or Discord). What's in the tab's message box at the desk is left alone.

## Sending images and files

Send a tab a screenshot, a log or a PDF with your message, as you'd attach it at the desk: to show Claude what's wrong, from wherever you are. In Telegram, send a photo or a file with a caption; in Discord, attach files to your message. It goes to the tab your message would, and the bot says what went with it: *Sent to Grappling hook, with 2 images.*

- **Images** (PNG, JPEG, GIF, WebP) go to Claude in the message, and show on its card and in the tab's [Media](../conversation/media.md) window. Telegram makes a photo smaller; send it as a file to keep its full quality.
- **Text files** up to 100 KB go in the message, as a large paste does at the desk.
- **PDFs and longer text files**, such as a long log, are saved in the project's `.deventry/attachments` folder and named in the message for Claude to read. Git ignores that folder by a file of its own, so your project's `.gitignore` is left alone.
- **Anything else**, such as a program, isn't sent: the bot says so, and the rest goes. A voice message, a sticker or a video isn't taken.
- Up to 20 files a message, each up to 20 MB.

**An image or file on its own** waits for your next message, with **Send now** and **Discard**, since you often send the picture first and type what it's about after. What you send next takes it along; if nothing follows in 10 minutes, it goes on its own. Turn off **Hold an image or file sent on its own**, in **Images and files from you** on the bot's page, to send it at once instead.

Files saved to `.deventry/attachments` are deleted after a month, or as Settings → Attachments → **Keep attachments** says, as a tab opens in the project. Sending images and files needs nothing more than sending messages does ([What remote clients can do](#what-remote-clients-can-do)).

## Commands

The bot's commands are in the **/** menu, in Telegram and in Discord. In Discord they work in the bot's direct messages, but for `/pair`, which works in any chat.

| Command | What it does |
|---|---|
| `/tabs` | The tabs, by project, with what each is doing; tap one for its card and buttons. |
| `/to` | Picks the tab your plain messages go to. |
| `/stop` | Stops Claude in a tab, asking which when several are working. |
| `/watch` | Watches a tab, `/watch Grappling`, so its messages come while **Notification** is **Only tabs I choose**; with no tab, it offers the ones not watched yet. See [Watching only some tabs](#watching-only-some-tabs). |
| `/unwatch` | Stops watching a tab: its messages stop coming, though you can still use it. |
| `/usage` | Your plan's usage and when it resets, and your accounts' spend today. |
| `/quiet` | No messages for an hour; `/quiet 30` for 30 minutes, `/quiet off` to end it. Answers to what you do from your phone still come, silently, and the prompts still waiting when it ends come then. It's the same as the header's **Quiet for an hour**. |
| `/new` | Opens a tab in a favorite or recent folder, when **Open new tabs** is on. With more than one agent set up, it then asks which, the folder's usual first. |
| `/help` | What the bot can do. |
| `/pair` | Pairs your Discord account, with the code Settings shows. In Telegram, it's `/start` and the code. |

## When messages come

By default, the bot sends messages **While I'm away**: when any of these is true.

- Deventry isn't the window in front.
- Your computer is locked.
- Its screen saver is on, or its display is asleep.
- Nobody has used its keyboard or mouse for five minutes, or what **Count me away after** says.

When you go away, the prompts already waiting are sent then, so walking off with one open still reaches your phone. So are those that came while messages were quiet, once they aren't. Settings says what your computer can tell: some Linux desktops say only whether Deventry is in front.

Choose **Always** to have every message come, silently while you're at the desk, so the chat keeps a record and your phone buzzes only when you're away.

A tab you sent a message to from your phone always answers, away or not, and a tab whose status you're following sends you its prompts.

## Watching only some tabs

{% include unreleased.html %}

When only a few tabs matter, have just theirs come. Set Settings → Remote clients → All clients → **Notification** to **Only tabs I choose**, and no tab sends messages until you choose it:

- **At the desk**, click the bell on the tab's composer, at the start of the counts beside **Send**. It takes the accent color while the tab is watched; click it again to stop.
- **From your phone**, send `/watch` and the tab's name, or tap **Watch** on its card in `/tabs`. `/unwatch`, or **Stop watching**, stops. `/tabs` marks a watched tab with 🔔.

A watched tab's prompts, finished turns and errors come with your phone's sound whether or not you're away, and its thinking and media, if you send them, come silently as ever: choosing it is asking for it. Every other tab sends nothing, though it's still in `/tabs`, and you can still send it a message, answer it and stop it from your phone; a tab you sent a message to answers you. When you watch a tab with a prompt already waiting, the prompt is sent then. The icon in the header takes the accent color while any tab is watched, and its tooltip says how many are.

The bell shows only while a bot is on and **Notification** is **Only tabs I choose**. Usage alerts, `/quiet` and **Quiet for an hour** work as before. A tab stays watched after Deventry restarts, but a new tab never starts watched, not even a copy of a watched one: you choose each tab yourself. A tab [kept from remote clients](#keeping-a-tab-from-them) has none. **Every tab**, the default, sends every tab's messages as **When** says.

## The icon in the header

While a remote client is on, the header has an icon for it beside the [cup](keeping-the-computer-awake.md): a dot with two arcs on each side. It's one icon however many clients are on, and it shows the state that most needs you:

- **Muted**: connected, and you're at the desk, so messages wait (or come silently, with **Always**). Also while messages are quiet.
- **In the accent color**: connected, and you're away, so messages go to your phone.
- **Dimmed**: a client is connecting, or trying again after a network problem.
- **In the warning color**: a client has stopped and needs you, for example because Telegram or Discord didn't accept its token or another program uses the bot, or no account is paired yet.

Its arcs light up outward when a client sends you a message or gets one from you. With motion reduced, they only take the accent color for a moment.

Point at it to see each client and what it's doing, such as *Telegram (@deventry_bot): connected, last sent 14:09*, and whether you count as away. Click it, or right-click it, for its menu:

- Each client that's on, with its state and its settings, such as **Telegram settings…**.
- **Quiet for an hour**, which holds messages from every client as `/quiet` does; while they're quiet, **Resume messages** ends it.
- **Remote clients settings…**, which opens **All clients**.

A click never turns a client off: do that on its page in Settings.

## What remote clients can do

Settings → Remote clients → All clients → **What they can do** sets it for every remote client:

- **Watch**: the tabs, Claude's replies, changed files and usage, and messages when things happen.
- **Watch and answer prompts**: and allow or deny, answer a question, approve a plan or keep planning.
- **Watch, answer, send messages and stop Claude**, the default: and send a tab a message, with images and files, stop it, and start a stopped tab again. Claude can then run what it could at the desk, in the tab's permission mode.

**Open new tabs**, off by default, lets `/new` open a tab in a favorite or recent folder.

Some things are only at the desk, whatever you choose: saving an **Always allow** rule, changing a tab's mode, model, account or settings, rewinding, closing a tab, and an MCP server's form.

## Keeping a tab from them

For a tab whose work shouldn't leave your computer, such as a client's project or a session with secrets in it, right-click it and check **Keep from remote clients**, in the menu's **Other devices** section. Your bots then hear nothing of it and can't reach it, as if it weren't open:

- None of its prompts, thinking, finished turns, errors or images are sent.
- It isn't in `/tabs`, `/to` or `/stop`.
- Anything you ask of it from your phone, such as replying to one of its old messages, is refused: *That tab is kept from remote clients: use it at the desk.*

When you check it, its messages already in the chat lose their buttons and say *Kept from remote clients now: use it at the desk.* Uncheck it to let your bots have it again; a prompt still waiting there is sent then.

The tab keeps the choice after Deventry restarts, and a copy of the tab has it too. It changes nothing at the desk, and it isn't the Claude app's [Remote Control](the-claude-app.md), which each tab turns on for itself.

## Privacy

Telegram can read bot chats, and Discord its direct messages: neither is end-to-end encrypted. So the service sees what the bot sends you: your tabs' and projects' names, Claude's replies, and the commands and files Claude asks about. It sees what you send the bot too, the images and files included. Settings says so beside each switch.

Claude's thinking goes only if you turn on a bot's **Send Claude's thinking** ([Claude's thinking](#claudes-thinking)), and images, videos and sounds only if you turn on its **Send the media Claude makes** or **Send the media Claude reads** ([Media Claude makes](#media-claude-makes)), and the service sees them too. A tab you keep from remote clients sends nothing at all ([Keeping a tab from them](#keeping-a-tab-from-them)).

To send less, set All clients → **What they say** to **Just what happened**: messages then say only the tab's name and what happened (*Grappling hook needs you.*), with no reply, command, path or file name. A prompt's message has **Show**, which sends that prompt's details and buttons when you ask. See [What leaves this computer](../privacy/what-leaves-this-computer.md).

## Keeping the computer awake

A sleeping computer can't answer your bots. While one is on, Deventry keeps the computer from sleeping, as long as Settings → General → **Also while a remote client is on** is on (the default). The screen can still turn off. See [Keeping the computer awake](keeping-the-computer-awake.md).

## Settings

All this computer's: none of them sync.

| Setting | Default | Where |
|---|---|---|
| **Use a Telegram bot** | Off | Settings → Remote clients → Telegram |
| **Use a Discord bot** | Off | Settings → Remote clients → Discord |
| **Send Claude's thinking** | Off | Settings → Remote clients → Telegram or Discord |
| **Send the media Claude makes** | Off | Settings → Remote clients → Telegram or Discord |
| **Send the media Claude reads** | Off | Settings → Remote clients → Telegram or Discord |
| **Hold an image or file sent on its own** | On | Settings → Remote clients → Telegram or Discord |
| **Keep attachments** | 1 month | Settings → Attachments |
| **Keep from remote clients** | Off, for each tab | The tab's menu |
| **Remote clients can** | Watch, answer, send messages and stop Claude | Settings → Remote clients → All clients |
| **Open new tabs** | Off | Settings → Remote clients → All clients |
| A tab needs permission or an answer; finishes its turn; its Claude Code stops with an error; usage alerts | On | Settings → Remote clients → All clients |
| A project action finishes | Off | Settings → Remote clients → All clients |
| **Notification** | Every tab | Settings → Remote clients → All clients |
| Watching a tab | Off, for each tab | The bell on the tab's composer, or `/watch` |
| **When** | While I'm away | Settings → Remote clients → All clients |
| **Count me away after (minutes)** | 5 | Settings → Remote clients → All clients |
| **What they say** | Everything | Settings → Remote clients → All clients |
| **Also while a remote client is on** | On | Settings → General |

## See also

- [The Claude app](the-claude-app.md), Claude Code's own way to one tab from your phone.
- [Notifications](notifications.md), the ones on this computer.
- [Keeping the computer awake](keeping-the-computer-awake.md), the cup beside the icon.
- [Permission cards](../permissions/permission-cards.md), the cards the bot's buttons answer.
