---
title: Installing
parent: Getting started
nav_order: 3
summary: "Installing Deventry on Windows and macOS, and building it on Linux."
---

# Installing

Deventry installs like any other app. It doesn't matter whether your [agent](choosing-an-agent.md) is installed yet: Deventry finds the ones you have, and if there are none, its start screen helps you install one.

The [Downloads page](../downloads.md) lists the packages for the latest release, and says how to tell which one your computer needs.

## On Windows

Deventry comes as an MSIX package, one for x64 processors and one for Arm64.

1. Download the `.msix` for your processor from the [Downloads page](../downloads.md).
2. Open the file. Windows' App Installer shows the package.
3. Choose **Install**.
4. Start Deventry from the Start menu.

Windows installs only signed packages, so use the files from the Downloads page, not a build you made yourself.

{: .note }
Windows normally gives a packaged app a private copy of the files it writes under your profile. Deventry turns that off. Your agents and the tools they run read and write the same files as in your terminal, so your settings, sessions and sign-ins are shared between the two.

## On macOS

Deventry comes as a `.dmg`, one for Apple silicon and one for Intel. The app is signed and notarized.

1. Download the `.dmg` for your Mac from the [Downloads page](../downloads.md).
2. Open it. It holds `Deventry.app` and a link to your Applications folder.
3. Drag `Deventry.app` onto the Applications link.
4. Eject the disk image and open Deventry from Applications.

Open it from Applications, not from the disk image or from Downloads. macOS runs an app opened from Downloads from a temporary, read-only copy, and that copy can't update itself. If Deventry finds itself running from one, it asks you to move it to Applications.

### Privacy prompts

Your agents run as Deventry's children, so when one reads a project in Documents, Desktop, Downloads, a removable volume or a network volume, macOS asks whether Deventry may use it. Allow it, or the agent can't read that project. You can change your answer later in System Settings → Privacy & Security.

## On Linux

There is no package yet, so you build Deventry from its source, and it keeps itself current from there. Every change to Deventry is built and tested on Linux, as on Windows and macOS. [Installing on Linux](installing-on-linux.md) takes you through it: an agent, the source and .NET, then a launcher in your app menu.

## Upgrading from 0.1.0

0.1.0 came from before Deventry's repository moved. It announces later versions but can't install them, so install the new version by hand. On Windows the new MSIX installs beside 0.1.0's, so both stay installed until you remove 0.1.0.

## Next

[The first launch](the-first-launch.md) shows what Deventry does when it starts. Later versions arrive through Deventry's own updates: see [Deventry's updates](../updates/deventrys-updates.md).
