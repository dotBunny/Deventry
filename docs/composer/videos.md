---
title: Videos
parent: The composer
nav_order: 5
summary: "The agent can't watch video, so Deventry makes a video you attach into frames for it, with a summary it reads first."
---

# Videos

The agent can't watch video. When you attach one, Deventry makes it into frames with ffmpeg before the message goes, and the agent gets a summary of them to read first: how long the video is, how the frames were chosen, and where each one changed. The agent then looks at the frames it needs.

You attach a video as you attach anything else: drop it on the message box, paste it, or pick it with the paper clip ([Attachments and large pastes](attachments-and-large-pastes.md)). MP4, M4V, MOV, WebM, MKV, AVI, WMV, MPEG and OGV videos work.

## While its frames are made

A chip above the box shows the video, *clip.mp4 · making frames · 40%*, then *clip.mp4 · 0:42 · 24 frames* once they're made. Hover it to see where they are.

- **Send** waits until every video's frames are made.
- The chip's `×` stops ffmpeg, or deletes the frames once they're made.
- A video ffmpeg can't read leaves a note under the box that says why, such as *Couldn't make frames from clip.mp4: ffmpeg couldn't read it: Invalid data found when processing input.*

## What the agent gets

After what you typed, the message has a line for each video:

> Attached video clip.mp4 (0:42), as 24 frames described in @.deventry/attachments/20261210-143205-clip/frames.md

Claude Code reads the file the line names as the message goes, so the agent has the summary at once. Codex and GitHub Copilot get the same line and read the file themselves.

The frames are in a folder of the video's own in your project's `.deventry/attachments`, which git ignores. Inside your project, the agent reads them without asking. The folder has:

- **`frames.md`**, the summary, written for the agent: where the video is, its length, size, frame rate and whether it has sound (which the agent can't hear), how the frames were chosen, and a table of the frames, each with its time and what changed since the frame before, as a box in the frame's pixels (*310 × 180 at 640, 80*).
- **`sheet.png`**, the contact sheet: every frame small, in rows, each labeled with its number and time. The summary tells the agent to look at it first.
- **`frame-01.jpg`** and the rest, the frames themselves.

None of the pictures are sent with the message. The agent looks at the ones it needs, so a question that doesn't need them, such as the video's frame rate, costs only the summary. Looking at the contact sheet costs at most about 3,400 tokens, and 40 frames of a wide video take about 2,600; a 1280-pixel frame on its own about 1,200.

## How the frames are chosen

Deventry takes one frame every second, as **One frame every** says, then drops each frame that barely differs from the last one it kept, so a screen recording, which is mostly still, comes down to the moments something happened. Comparing them happens on your computer and costs no tokens. Past **At most** (40 frames), they're thinned evenly, keeping the first and the last. A long video's frames are spread further apart, so no more than five times **At most** are looked at.

Each frame is scaled to fit **Largest side** (1280 pixels). A smaller video isn't enlarged.

## ffmpeg

Deventry doesn't come with ffmpeg: it uses yours. Settings → Attachments → **Path to FFmpeg** finds it on your `PATH`, or where WinGet, Homebrew or a package manager put it, with `ffprobe` beside it, and says which it found and its version. The path shows as dots until you click **Show**, so sharing your screen doesn't share your user name ([Paths stay hidden until you ask](../settings/the-settings-window.md#paths-stay-hidden-until-you-ask)).

{% include shot.html name="guide/settings/attachments" alt="Settings → Attachments: Make frames from videos, Path to FFmpeg with the ffmpeg found and its version, its path hidden as dots behind Show, Look again and Get ffmpeg, then One frame every, At most, Largest side and Skip frames that barely change." %}

Without it, a video you attach is refused with *Claude can't watch video, and Deventry needs ffmpeg to make frames from clip.mp4 for it.*, and **Set up ffmpeg** opens the setting. There:

- **Install ffmpeg** installs it with WinGet on Windows (`winget install --id Gyan.FFmpeg …`) or Homebrew on macOS (`brew install ffmpeg`), showing the command first and its last line as it runs, then looks again.
- On Linux, installing needs `sudo`, so the page shows the command for your package manager, such as `sudo apt install ffmpeg`, with **Copy the command**.
- **Get ffmpeg** opens ffmpeg.org's downloads, for each system.
- **Look again** checks again after you've installed it yourself.

Deventry only gives ffmpeg a file whose first bytes are a video's, and lets it read only that file, so a file named `.mp4` that's something else can't have ffmpeg reach the network.

## Settings

| Setting | Default | Where |
|---|---|---|
| **Make frames from videos** | On | Settings → Attachments |
| **Path to FFmpeg** | Found by itself | Settings → Attachments |
| **One frame every** | 1 second (or 0.5, 2, 5 or 10 seconds) | Settings → Attachments |
| **At most** | 40 frames (or 10, 20, 60 or 100) | Settings → Attachments |
| **Largest side** | 1280 pixels (or 640, 960 or 1920) | Settings → Attachments |
| **Skip frames that barely change** | On | Settings → Attachments |
| **Keep attachments** | 1 month | Settings → Attachments |

With **Make frames from videos** off, a video you attach is refused with a note that says so, and **Open Settings**.

The frames are deleted with your project's other attachments once they're older than **Keep attachments**, as a tab opens in the project. A video whose frames are made stays with the tab's draft and in the stash, as long as its frames are still there ([Earlier prompts, drafts and the stash](earlier-prompts-drafts-and-the-stash.md)).

## See also

- [Media](../conversation/media.md), where the frames the agent looks at show.
- [Where Deventry keeps things](../privacy/where-deventry-keeps-things.md#in-your-projects).
