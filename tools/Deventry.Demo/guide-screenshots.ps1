<#
.SYNOPSIS
Takes the user guide's screenshots (Windows): the demo from deventry-demo in the Standard style, dark and light, each
picture cropped to the part of Deventry the page describes.

.DESCRIPTION
GUIDE.md ("Pictures") says what the pictures are. Each shot is a name (<chapter>/<picture>), the steps to it and the part of the window
to crop to, from the control's UI Automation bounds with a margin; it's saved as <Out>\<chapter>\<picture>-<theme>.png.
Each shot is taken in every theme at the same moment: Deventry's theme is switched between them (the command channel's
appearance), so the steps to it run once. It starts Deventry on the demo (fake-claude as Claude Code, so no account and
no tokens) four times:
- with no agent ready (every agent signed out, no Ollama account), for the start screen;
- as the demo is, after visiting every tab so each shows its model and any reviewed icon, for the shots that leave it
  alone: the new tab picker, the sidebar, a tab's info card, the command palette, a Tool calls card, the composer, the
  Changed files, Scratch pad, Media and Project tool windows, a Files tab, the Usage window, the Settings window on General,
  Appearance, Remote clients' Telegram, a search, Unreal Engine's page in Project tools, About and Accounts, a tab's Tab settings,
  and Privacy mode with a private tab;
- with a stand-in for the Unreal editor open on starfall (deventry-demo --stand-in-editor, run as UnrealEditor.exe),
  for its log under the tab and in the main area;
- and last, for the shots that change it by sending prompts: a usage limit (LIMIT), a turn that changed files (EDIT_FILE),
  a permission waiting (ASK_PERMISSION) and a process for the process monitor (SPAWN).
Deventry is closed by its window, as a user would, each time. Rather than pausing for a fixed time, a step waits for
what the next one needs, or for the window to stop changing (Wait-Settled), and so does each picture.

A run leaves you the focus, the keyboard and the pointer, so you can carry on working meanwhile, a fullscreen app
included (DESIGN.md §9, "Taking screenshots without the focus"). Deventry runs with DEVENTRY_UNFOCUSED=1, its windows
behind yours and never taking the focus, and is driven through its command channel (DEVENTRY_AUTOMATION_PIPE): its
controls are found through UI Automation, and clicked, typed in and so on by Deventry itself, which saves the pictures
too: the same ones on any display, whatever its scale, size, HDR or subpixels (GUIDE.md, "Pictures"). Each is checked before
it takes the old one's place; the run carries on past one that isn't right, says so at the end and fails. Screenshots.psm1
has the helpers.

.PARAMETER Projects
Where the demo's git repositories go. The conversation shows their paths, so choose a short one that says nothing
about you, such as C:\Demo. It must be empty, or one deventry-demo made.

.PARAMETER Only
The shots to take, by name (tabs/sidebar) or chapter (tabs). Every shot by default.

.PARAMETER Themes
The themes to take them in.

.EXAMPLE
tools\Deventry.Demo\guide-screenshots.ps1 -Projects C:\Demo

.EXAMPLE
tools\Deventry.Demo\guide-screenshots.ps1 -Projects C:\Demo -Only tabs/sidebar, usage -Themes dark
#>
param(
    [Parameter(Mandatory)] [string] $Projects,
    [string] $Out = (Join-Path $PSScriptRoot '..\..\docs\screenshots\guide'),
    [string] $Work = (Join-Path ([IO.Path]::GetTempPath()) 'deventry-demo'),
    [string[]] $Only = @(),
    [string[]] $Themes = @('dark', 'light'),
    # How long Deventry gets at most to start and restore its tabs, until its window stops changing, before the first click.
    [int] $SettleSeconds = 30
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path

Import-Module (Join-Path $PSScriptRoot 'Screenshots.psm1') -Force -DisableNameChecking
$build = Build-Deventry $repo
$failed = @()

# Whether any of the shots is one to take.
function Test-Wanted([string[]] $names) {
    foreach ($name in $names) {
        if ($Only.Count -eq 0) { return $true }
        foreach ($wanted in $Only) { if ($name -eq $wanted -or $name.StartsWith("$wanted/")) { return $true } }
    }
    $false
}

# Starts Deventry on the demo afresh in the first theme, runs $steps with $window and $deventry set, and closes it.
# $prepare runs between writing the demo and starting Deventry, such as to give a project a file of its own.
function Use-Deventry([hashtable] $environment, [scriptblock] $steps, [scriptblock] $prepare = $null) {
    New-DemoContent $build.Demo $Work $Projects 'standard' $Themes[0]
    if ($prepare) { & $prepare }
    $script:deventry = Start-Deventry $build.App $Work $environment
    Set-Themes $Themes $Themes[0]
    try {
        $script:window = $deventry.MainWindowHandle
        Wait-Settled $window 1000 $SettleSeconds
        & $steps
    }
    finally {
        Stop-Deventry $deventry
    }
}

# One shot: $steps gets the path to save the picture to, with {theme} for the theme it's taken in.
function Shot([string] $name, [scriptblock] $steps) {
    if (-not (Test-Wanted $name)) { return }
    $path = Join-Path $Out "$name-{theme}.png"
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    Write-Host "  $name"
    Set-Step $name
    try {
        & $steps $path
    }
    catch {
        Write-Warning "${name}: $_"
        $script:failed += $name
    }
}

# A tab loads its session when it's first shown: visit each, then come back to Grappling hook.
function Show-Tabs {
    Set-Step 'visiting the tabs'
    $tabs = 'Stamina drains twice on clients', 'Inventory loses items on save', 'Move to the Input System', 'UI on the Input System',
        'Gamepad rumble', 'Load older inventory saves', 'Pool particle emitters', 'Slow motion on near misses', 'Grappling hook'
    foreach ($text in $tabs) {
        Invoke-ByText $window $text
        Wait-Settled $window
    }
}

# Selects the tab, once it shows.
function Select-Tab([string] $tab) {
    Invoke-ByText $window $tab
    Wait-Settled $window
}

# Opens Settings, which is a window of its own, from the header's menu, and returns it.
function Open-Settings {
    Open-SettingsWindow $deventry $window
    $settings = Get-OtherWindow $deventry $window 'the Settings window' -size 920, 720
    Wait-Settled $settings
    $settings
}

# Closes a window of Deventry's other than the main one, such as Settings, and waits for it to go, so the next found is another.
function Close-Other([IntPtr] $other) {
    Close-Window $other
    Wait-Until { [WindowShot]::OtherWindow($deventry.Id, $window) -ne $other } 'the window to close' 20
}

# A tool window at the right (the top group's, or with -Below the split group's under it), down to the bottom of $last
# (a control in it) when that's given, or $height device-independent pixels from its top: a window's page is often much
# shorter than the window.
function Get-PanelRect($last = $null, [int] $height = 0, [switch] $Below) {
    $panel = Find-ByText $window $(if ($Below) { 'Tool window at the right, below' } else { 'Tool window at the right' })
    $rect = $panel.Current.BoundingRectangle
    $bottom = 0
    if ($last) { $bottom = $last.Current.BoundingRectangle.Bottom + 12 }
    elseif ($height) { $bottom = $rect.Top + $height }
    if ($bottom) { $rect = New-Object System.Windows.Rect($rect.Left, $rect.Top, $rect.Width, ($bottom - $rect.Top)) }
    $rect
}

# Shows a tool window by its icon on the strip (DESIGN.md §3, "Tool windows"), unless it shows already: its kind, such as
# ScratchPad, finds the icon, and its header's "Hide <title>" says it shows.
function Show-ToolWindow([string] $kind, [string] $title) {
    if (-not (Find-ByText $window "Hide $title" -Optional)) {
        Wait-Until { Find-ById $window "tool-$kind" } "the $title icon" 30
        Send-Click (Find-ById $window "tool-$kind")
        Wait-Until { Find-ByText $window "Hide $title" -Optional } "the $title tool window" 20
    }
    Wait-Settled $window
}

# Shows a tool window, such as Scratch pad, for the tab.
function Show-SidePage([string] $tab, [string] $kind, [string] $title) {
    Invoke-ByText $window $tab
    Show-ToolWindow $kind $title
}

Write-Host "standard $($Themes -join ', ')"

# No agent ready: the start screen, with Claude Code's sign-in (DESIGN.md §11, "The start screen"). Every agent starts
# signed out, and the demo's Ollama account would open the tabs without a sign-in, so it goes.
function Remove-ReadyAgents {
    $statePath = Join-Path $Work 'home\data\state.json'
    $state = Get-Content $statePath -Raw | ConvertFrom-Json
    $state.accounts = @($state.accounts | Where-Object { $_.kind -notin 'ollama', 'llamaCpp' })
    $state | ConvertTo-Json -Depth 64 | Set-Content $statePath -Encoding utf8
}

if (Test-Wanted 'getting-started/sign-in') {
    Use-Deventry @{ FAKE_CLAUDE_LOGGED_IN = '0'; FAKE_CODEX_LOGGED_IN = '0'; FAKE_COPILOT_LOGGED_IN = '0'; FAKE_AGY_LOGGED_IN = '0' } {
        Shot 'getting-started/sign-in' {
            param($path)
            Wait-Until { Find-ByText $window 'Choose an agent to start with' -Optional } 'the start screen' 30
            Wait-Until { Find-ByText $window 'Sign in' -Optional } "Claude Code's sign-in" 30
            Save-Window $window $path
        }
    } { Remove-ReadyAgents }
}

# As the demo is.
if (Test-Wanted 'getting-started/new-tab', 'tabs/sidebar', 'tabs/info-card', 'tabs/command-palette', 'conversation/tool-calls',
    'conversation/scratch-pad', 'conversation/media', 'conversation/media-cleared', 'composer/composer', 'changes/changed-files', 'project-tools/project-page', 'usage/usage-window', 'usage/usage-window-agents', 'usage/token-breakdown', 'usage/header-agents', 'usage/agent-details',
    'usage/tokens-window', 'settings/settings-window', 'settings/appearance', 'settings/search', 'settings/project-tools', 'settings/attachments', 'settings/about', 'settings/privacy-mode', 'accounts/settings-accounts', 'accounts/ollama-account', 'away/remote-clients', 'away/remote-clients-discord',
    'tabs/tab-settings', 'project-files/files-tab', 'project-files/markdown-preview') {
    Use-Deventry @{} {
        Show-Tabs

        # The picker, which has the older projects as recent folders.
        Shot 'getting-started/new-tab' {
            param($path)
            Invoke-ByText $window 'New tab'
            Wait-Until { Find-ById $window 'SearchBox' } 'the new tab picker' 20
            Wait-Settled $window
            Save-Element $window $path (Get-Parent (Find-ById $window 'SearchBox')) 12
            Invoke-ByText $window 'Cancel'
            Wait-Until { -not (Find-ById $window 'SearchBox') } 'the new tab picker to close' 20
        }

        # The sidebar's head, with New tab and History, down to its last group; the foot shows only with a badge.
        Shot 'tabs/sidebar' {
            param($path)
            Wait-Settled $window
            Save-Elements $window $path ((Find-ByText $window 'New tab'), (Find-ById $window 'GroupList')) 10
        }

        # The card has no control of its own: its tiles, with room around them for its header and edge.
        Shot 'conversation/tool-calls' {
            param($path)
            Select-Tab 'Grappling hook'
            $tiles = Get-Parent (Find-ByText $window ('Write ' + (Join-Path $Projects 'starfall\Source\Starfall\Abilities\GrappleComponent.h')))
            Show-Element $window $tiles (Find-ById $window 'ConversationScroll') 50
            Wait-Settled $window
            Save-Element $window $path $tiles @(19, 36, 12, 14)
        }

        # The bar, the message box and the status line under it.
        Shot 'composer/composer' {
            param($path)
            Select-Tab 'Grappling hook'
            # Room above for Deventry, who stands on its edge.
            Save-Element $window $path (Find-ById $window 'ComposerPanel') @(6, 46, 6, 6)
        }

        Shot 'changes/changed-files' {
            param($path)
            Show-SidePage 'Grappling hook' 'Files' 'Changed files'
            $rows = (Find-ById $window 'ChangedFilesList').FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
            Save-Rect $window $path (Get-PanelRect $rows[$rows.Count - 1]) 0
        }

        Shot 'project-tools/project-page' {
            param($path)
            Show-SidePage 'Grappling hook' 'Project' 'Project'
            Save-Rect $window $path (Get-PanelRect (Find-Lowest (Find-ByText $window 'Tool window at the right'))) 0
        }

        # The header's agents (DESIGN.md §6, "The header's agents"): Claude Code's line, marked as the selected tab's agent,
        # and Codex's under it.
        Shot 'usage/header-agents' {
            param($path)
            Invoke-ByText $window 'Grappling hook'
            Save-Element $window $path (Find-ById $window 'HeaderAgents') @(14, 10, 14, 10)
        }

        # Claude Code's details, from its line: its plan, limits, other accounts, tabs and version.
        Shot 'usage/agent-details' {
            param($path)
            Invoke-Element (Find-ByPrefix $window 'Claude Code:') "Claude Code's line"
            $details = Get-OtherWindow $deventry $window "Claude Code's details"
            Wait-Settled $details
            Save-Window $details $path
            Send-WindowKey $details 'Escape'
        }

        Shot 'usage/usage-window' {
            param($path)
            Invoke-ByText $window 'Usage details'
            $usage = Get-OtherWindow $deventry $window 'the Usage window' -size 760, 720
            Save-Window $usage $path
            Close-Other $usage
        }

        # All agents (DESIGN.md §6, "Each agent's usage"): a card for each agent and By agent. The list is above the
        # window's agent, so Up chooses it, without the list's popup, which would be a window of its own.
        Shot 'usage/usage-window-agents' {
            param($path)
            Invoke-ByText $window 'Usage details'
            $usage = Get-OtherWindow $deventry $window 'the Usage window' -size 760, 720
            Send-ElementCommand 'focus' (Find-ById $usage 'AgentChoice') | Out-Null
            Send-Keys $usage 'Up'
            Wait-Until { Find-ByText $usage "Every agent's limits" -Optional } 'All agents' 20
            Wait-Settled $usage
            Save-Window $usage $path
            Close-Other $usage
        }

        # The grappling hook's tab's breakdown, from its menu (DESIGN.md §18, "Token breakdown"): its third turn was sent
        # after the cache expired, with an Explore subagent, and its fourth compacted first.
        Shot 'usage/token-breakdown' {
            param($path)
            Send-RightClick (Find-ByText $window 'Grappling hook')
            $menu = Get-OtherWindow $deventry $window 'the tab menu'
            Send-Click (Find-ByText $menu "Token breakdown$([char] 0x2026)")
            $breakdown = Get-OtherWindow $deventry $window 'the Token breakdown window' -size 1180, 820
            Wait-Until { Find-ByText $breakdown 'What the tokens were' -Optional } 'the breakdown' 20
            Wait-Settled $breakdown
            Save-Window $breakdown $path
            Close-Other $breakdown
        }

        # The same tab's Tokens tool window (DESIGN.md §18, "The Tokens tool window"): its tiles and kinds, its latest
        # turns, the third's dot for its expired cache, and its costliest findings.
        Shot 'usage/tokens-window' {
            param($path)
            Hide-ToolWindows $window
            Show-SidePage 'Grappling hook' 'Tokens' 'Tokens'
            Wait-Until { Find-ByText $window 'Latest turns' -Optional } 'the latest turns' 20
            Wait-Settled $window 1000
            $panel = Find-ByText $window 'Tool window at the right'
            Save-Rect $window $path (Get-PanelRect (Find-Lowest $panel)) 0
        }

        Shot 'settings/settings-window' {
            param($path)
            $settings = Open-Settings
            Select-Page $settings 'General'
            Save-Window $settings $path
            Close-Other $settings
        }

        # Remote clients → Telegram, before a bot is set up: the switch, what Telegram can read, the bot and pairing. The
        # group is the sidebar's last: down to it.
        Shot 'away/remote-clients' {
            param($path)
            $settings = Open-Settings
            Send-ElementCommand 'scroll' (Find-ById $settings 'SidebarList') @{ lines = 40 } | Out-Null
            Wait-Until { Find-ByType $settings 'ListItem' 'Telegram' } 'Telegram in the sidebar' 10
            Select-Page $settings 'Telegram'
            Save-Window $settings $path
            # Settings opens where it was left: back on General, at the top, for the shots after.
            Send-ElementCommand 'scroll' (Find-ById $settings 'SidebarList') @{ lines = -40 } | Out-Null
            Wait-Until { Find-ByType $settings 'ListItem' 'General' } 'General in the sidebar' 10
            Select-Page $settings 'General'
            Close-Other $settings
        }

        # Remote clients → Discord, before a bot is set up: the switch, what Discord can read, the bot and pairing.
        Shot 'away/remote-clients-discord' {
            param($path)
            $settings = Open-Settings
            Send-ElementCommand 'scroll' (Find-ById $settings 'SidebarList') @{ lines = 40 } | Out-Null
            Wait-Until { Find-ByType $settings 'ListItem' 'Discord' } 'Discord in the sidebar' 10
            Select-Page $settings 'Discord'
            Save-Window $settings $path
            Send-ElementCommand 'scroll' (Find-ById $settings 'SidebarList') @{ lines = -40 } | Out-Null
            Wait-Until { Find-ByType $settings 'ListItem' 'General' } 'General in the sidebar' 10
            Select-Page $settings 'General'
            Close-Other $settings
        }

        Shot 'settings/appearance' {
            param($path)
            $settings = Open-Settings
            Select-Page $settings 'Appearance'
            Save-Window $settings $path
            Close-Other $settings
        }

        # What a search finds, with the page of the first result beside it.
        Shot 'settings/search' {
            param($path)
            $settings = Open-Settings
            Set-ElementText (Find-ById $settings 'SearchBox') 'font'
            Wait-Until { Find-ByType $settings 'ListItem' 'Code font' } 'the search results' 10
            Save-Window $settings $path
            Set-ElementText (Find-ById $settings 'SearchBox') ''
            Close-Other $settings
        }

        # Project tools' group in the sidebar, on Unreal Engine's page: its switches, then the defaults it declares.
        Shot 'settings/project-tools' {
            param($path)
            $settings = Open-Settings
            # The pages above the selected tab's project scroll, and only those in view are drawn: down to Project tools.
            Send-ElementCommand 'scroll' (Find-ById $settings 'SidebarList') @{ lines = 20 } | Out-Null
            Wait-Until { Find-ByType $settings 'ListItem' 'Unreal Engine' } 'Unreal Engine in the sidebar' 10
            Select-Page $settings 'Unreal Engine'
            Save-Window $settings $path
            Close-Other $settings
        }

        # Attachments, in Your work: making videos into frames, the ffmpeg found, and Keep attachments (DESIGN.md §18,
        # "Videos as frames").
        Shot 'settings/attachments' {
            param($path)
            $settings = Open-Settings
            Send-ElementCommand 'scroll' (Find-ById $settings 'SidebarList') @{ lines = 10 } | Out-Null
            Wait-Until { Find-ByType $settings 'ListItem' 'Attachments' } 'Attachments in the sidebar' 10
            Select-Page $settings 'Attachments'
            # Its check of ffmpeg runs as the page shows.
            Wait-Until { (Find-ByText $settings 'ffmpeg' -Optional) -or (Find-ByText $settings 'Get ffmpeg' -Optional) } 'the ffmpeg check' 20
            Wait-Settled $settings
            Save-Window $settings $path
            # Settings opens where it was left: back on General, at the top, for the shots after.
            Send-ElementCommand 'scroll' (Find-ById $settings 'SidebarList') @{ lines = -40 } | Out-Null
            Wait-Until { Find-ByType $settings 'ListItem' 'General' } 'General in the sidebar' 10
            Select-Page $settings 'General'
            Close-Other $settings
        }

        # About: the version, its links and license, and the trademarks.
        # About Deventry, a window of its own, from the header's menu.
        Shot 'settings/about' {
            param($path)
            $menu = Open-Menu $deventry $window (Find-ByText $window 'Menu') 'About Deventry'
            Send-Click (Find-ByText $menu 'About Deventry')
            # A menu in a window of its own closes first, so it isn't taken for About.
            if ($menu -ne $window) { Wait-Until { [WindowShot]::OtherWindow($deventry.Id, $window) -ne $menu } 'the menu to close' 20 }
            $about = Get-OtherWindow $deventry $window 'the About window' -size 720, 720
            Save-Window $about $path
            Close-Other $about
        }

        # Privacy mode (DESIGN.md §3) with a private tab (§4) beside it: the eye in the header, the folders in the
        # conversation's paths as dots, and a row that says nothing of its tab. Both are turned off again for the shots after.
        Shot 'settings/privacy-mode' {
            param($path)
            Hide-ToolWindows $window
            Select-Tab 'Grappling hook'
            Send-RightClick (Find-ByText $window 'Stamina drains twice on clients')
            $menu = Get-OtherWindow $deventry $window 'the tab menu'
            Send-Click (Find-ByText $menu 'Private tab')
            Wait-Until { -not (Find-ByText $window 'Stamina drains twice on clients' -Optional) } 'the tab to be covered' 20
            $menu = Open-Menu $deventry $window (Find-ByText $window 'Menu') 'Privacy mode'
            Send-Click (Find-ByText $menu 'Privacy mode')
            Wait-Until { Find-ByText $window 'Turn off Privacy mode' -Optional } 'the eye in the header' 20
            Wait-Settled $window 1000
            Save-Window $window $path
            Invoke-ByText $window 'Turn off Privacy mode'
            Send-RightClick (Find-ByText $window 'Private tab')
            $menu = Get-OtherWindow $deventry $window 'the tab menu'
            Send-Click (Find-ByText $menu 'Private tab')
            Wait-Until { Find-ByText $window 'Stamina drains twice on clients' -Optional } 'the tab to show again' 20
        }

        Shot 'accounts/settings-accounts' {
            param($path)
            $settings = Open-Settings
            Select-Page $settings 'Claude Code'
            Wait-Settled $settings
            # Claude Code's page, scrolled down to its Accounts: Default's Sign out… sits under the section's heading and
            # line, which a template draws and UI Automation doesn't see.
            $scroller = Find-ById $settings 'PageScroller'
            $default = Find-ByText $settings "Sign out$([char] 0x2026)"
            $gap = 100
            for ($step = 0; $step -lt 100 -and $default.Current.BoundingRectangle.Top - $scroller.Current.BoundingRectangle.Top -gt $gap; $step++) {
                Send-ElementCommand 'scroll' $scroller @{ lines = 1 } | Out-Null
            }
            Wait-Settled $settings
            Save-Window $settings $path
            Close-Other $settings
        }

        # The demo's Ollama account, Workstation, its Change settings… open in place (DESIGN.md §18, "Ollama and llama.cpp
        # accounts"): its line, what an Ollama account is, the address, the model and the window. Render farm's comes first.
        Shot 'accounts/ollama-account' {
            param($path)
            $settings = Open-Settings
            Select-Page $settings 'Claude Code'
            Wait-Settled $settings
            Invoke-Element (Find-ByText $settings "Change settings$([char] 0x2026)#2") 'Workstation''s Change settings'
            Wait-Until { Find-ByText $settings 'Check the window' -Optional } 'Workstation''s settings' 20
            # Its line at the top: what it is, beside its name, which its box holds.
            $scroller = Find-ById $settings 'PageScroller'
            $line = Find-ByPrefix $settings "Ollama $([char] 0x00B7) "
            $gap = 60
            for ($step = 0; $step -lt 200 -and $line.Current.BoundingRectangle.Top - $scroller.Current.BoundingRectangle.Top -gt $gap; $step++) {
                Send-ElementCommand 'scroll' $scroller @{ lines = 1 } | Out-Null
            }
            Wait-Settled $settings
            Save-Window $settings $path
            Close-Other $settings
        }

        # From the tab's menu: the dialog over the main window, the demo's model and effort its own.
        Shot 'tabs/tab-settings' {
            param($path)
            Select-Tab 'Grappling hook'
            Send-RightClick (Find-ByText $window 'Grappling hook')
            $menu = Get-OtherWindow $deventry $window 'the tab menu'
            Send-Click (Find-ByText $menu "Tab settings$([char] 0x2026)")
            Wait-Until { Find-ByPrefix $window 'Settings for ' } 'Tab settings' 20
            Wait-Settled $window
            # The dialog has no control of its own: its title and Done, with room for its padding and edge.
            Save-Elements $window $path ((Find-ByPrefix $window 'Settings for '), (Find-ByText $window 'Done')) @(25, 21, 25, 13)
            Invoke-ByText $window 'Done'
            Wait-Until { -not (Find-ByPrefix $window 'Settings for ') } 'Tab settings to close' 20
        }

        # The card over a tab's row, as when the pointer rests on it: a window of its own.
        Shot 'tabs/info-card' {
            param($path)
            $row = Find-ByText $window 'Grappling hook'
            Show-Tip $row
            try {
                Wait-Until { [WindowShot]::OtherWindow($deventry.Id, $window) -ne [IntPtr]::Zero } "the tab's info card" 20
                Save-Window ([WindowShot]::OtherWindow($deventry.Id, $window)) $path
            }
            finally {
                Hide-Tip $row
            }
            Wait-Until { [WindowShot]::OtherWindow($deventry.Id, $window) -eq [IntPtr]::Zero } 'the info card to go' 20
        }

        # Its shortcut opens it, and closes it again.
        Shot 'tabs/command-palette' {
            param($path)
            Send-Keys $window 'Ctrl+Shift+P'
            try {
                Wait-Until { Find-ByText $window 'Command palette' -Optional } 'the command palette' 20
                Wait-Settled $window
                Save-Element $window $path (Get-Parent (Find-ByText $window 'Command palette')) 12
            }
            finally {
                if (Find-ByText $window 'Command palette' -Optional) { Send-Keys $window 'Ctrl+Shift+P' }
            }
            Wait-Until { -not (Find-ByText $window 'Command palette' -Optional) } 'the command palette to close' 20
        }

        # The notes go in the project's pad, which every tab of it shares.
        Shot 'conversation/scratch-pad' {
            param($path)
            Show-SidePage 'Grappling hook' 'ScratchPad' 'Scratch pad'
            Set-ElementText (Find-ByType $window 'Edit' 'Scratch pad') "- Let go when the player jumps, or past Range`n- Try AirControl 0.6 with a gamepad: does the swing feel right?`n- Create IA_Grapple in the editor and assign it to Grapple Action`n- Ask Claude about a cooldown"
            Wait-Settled $window
            Save-Rect $window $path (Get-PanelRect -height 330 -Below) 0
        }

        # Pool particle emitters' media, on its own at the right: the screenshot and capture the user brought, and the
        # charts Claude read and the sound it named. Files named are found, and thumbnails made, off the UI thread.
        Shot 'conversation/media' {
            param($path)
            Hide-ToolWindows $window
            Show-SidePage 'Pool particle emitters' 'Media' 'Media'
            foreach ($tile in 'Open Attached image', 'Open wave-clear.mp4', 'Open burst.wav', 'Open frame-times-pooled.png', 'Open frame-times-before.png') {
                Wait-Until { Find-ByText $window $tile -Optional } "the $($tile.Substring(5)) tile" 30
            }
            Wait-Settled $window 1000
            $panel = Find-ByText $window 'Tool window at the right'
            Save-Rect $window $path (Get-PanelRect (Find-Lowest $panel)) 0
        }

        # The same with the sound cleared: under a line, Agent (Cleared) opened on it, and a chart's X showing, as it does
        # under the pointer or with the focus. Then the sound restored, as it was.
        Shot 'conversation/media-cleared' {
            param($path)
            Show-SidePage 'Pool particle emitters' 'Media' 'Media'
            Invoke-Element (Find-ByText $window 'Clear burst.wav') "burst.wav's X"
            Wait-Until { Find-ByText $window 'Expand Agent (Cleared)' -Optional } 'Agent (Cleared)' 20
            Invoke-ByText $window 'Expand Agent (Cleared)'
            Wait-Until { Find-ByText $window 'Restore burst.wav' -Optional } 'the cleared sound' 20
            Send-ElementCommand 'focus' (Find-ByText $window 'Clear frame-times-before.png') | Out-Null
            Wait-Settled $window 1000
            $panel = Find-ByText $window 'Tool window at the right'
            Save-Rect $window $path (Get-PanelRect (Find-Lowest $panel)) 0
            Invoke-ByText $window 'Restore burst.wav'
        }

        # Last, as it takes the layout with it: the group's Files tab, with a changed file open to show Claude's marks.
        Shot 'project-files/files-tab' {
            param($path)
            # Without the tool windows the earlier pictures showed, which would take the editor's width.
            Hide-ToolWindows $window
            Invoke-ByText $window 'Project files'
            Wait-Until { Find-ByText $window 'Find a file by name' -Optional } 'the Files tab' 20
            Invoke-ByText $window 'Find a file by name'
            Wait-Until { Find-ById $window 'FindBox' } 'the file finder' 20
            Set-ElementText (Find-ById $window 'FindBox') 'StarfallCharacter.cpp'
            Wait-Until { Find-ByText $window 'StarfallCharacter.cpp, in Source\Starfall\Player' -Optional } 'the file found' 20
            # A click on what it found opens it, as Enter does; a posted Enter can miss the box once Deventry has
            # come to the front.
            Send-Click (Find-ByText $window 'StarfallCharacter.cpp, in Source\Starfall\Player')
            Wait-Until { Find-ByText $window 'Close the file' -Optional } 'the file to open' 20
            # Its coloring comes off the UI thread, line by line.
            Wait-Settled $window 1000
            Save-Window $window $path
        }

        # Starfall's README with its preview beside it (DESIGN.md §18, "Markdown preview").
        Shot 'project-files/markdown-preview' {
            param($path)
            Hide-ToolWindows $window
            Invoke-ByText $window 'Project files'
            Wait-Until { Find-ByText $window 'Find a file by name' -Optional } 'the Files tab' 20
            Invoke-ByText $window 'Find a file by name'
            Wait-Until { Find-ById $window 'FindBox' } 'the file finder' 20
            Set-ElementText (Find-ById $window 'FindBox') 'README.md'
            Wait-Until { Find-ByText $window 'README.md' -Optional } 'the README found' 20
            Send-Click (Find-ByText $window 'README.md')
            Wait-Until { Find-ByText $window 'Edit and preview' -Optional } 'the README to open' 20
            # A mode is a radio button, which has no Invoke for Invoke-ByText to find.
            Send-Click (Find-ByText $window 'Edit and preview')
            # The preview parses and lays out in the background.
            Wait-Settled $window 1000
            Save-Window $window $path
        }
    }
}

# The Unreal editor open on starfall, for its log under the tab: a copy of deventry-demo named UnrealEditor stands in
# for it, writing the project's log, so Deventry sees an editor with the project on its command line.
if (Test-Wanted 'project-tools/editor-log') {
    Use-Deventry @{} {
        $standIn = Join-Path (Split-Path $build.Demo) 'UnrealEditor.exe'
        Copy-Item $build.Demo $standIn -Force
        $editor = Start-Process $standIn -ArgumentList '--stand-in-editor', ('"' + (Join-Path $Projects 'starfall\Starfall.uproject') + '"') -WindowStyle Hidden -PassThru
        try {
            Shot 'project-tools/editor-log' {
                param($path)
                Invoke-ByText $window 'Grappling hook'
                Wait-Until { Find-ByText $window 'Starfall.log' -Optional } "the editor's log under the tab" 30
                Invoke-ByText $window 'Starfall.log'
                Wait-Until { Find-ByText $window 'Open file' -Optional } 'the log in the main area' 20
                Save-Window $window $path
            }
        }
        finally {
            Stop-Process -Id $editor.Id -Force -ErrorAction SilentlyContinue
            $editor.WaitForExit(10000) | Out-Null
            Remove-Item $standIn -Force -ErrorAction SilentlyContinue
        }
    }
}

# Starfall's tickets (DESIGN.md §18, "Tickets", "The guide's pictures"): a source in its deventry.local.json, and
# DEVENTRY_DEMO_TICKETS, which has Deventry answer GitHub's API for that repository itself, so nothing reaches GitHub.
if (Test-Wanted 'project-tools/tickets', 'project-tools/tickets-work-on-it') {
    $source = '{ "tickets": [ { "provider": "github", "repository": "starfall-studio/starfall" } ] }'
    Use-Deventry @{ DEVENTRY_DEMO_TICKETS = '1' } {
        Hide-ToolWindows $window
        Shot 'project-tools/tickets' {
            param($path)
            # Starfall's group alone has a source, so its row alone has the button.
            Wait-Until { Find-ByText $window 'Tickets' -Optional } 'the Tickets button' 30
            Invoke-ByText $window 'Tickets'
            Wait-Until { Find-ByText $window '#142 Grappling hook detaches on slopes, open' -Optional } 'the tickets read' 30
            Send-Click (Find-ByText $window '#142 Grappling hook detaches on slopes, open')
            Wait-Until { Find-ByText $window 'Work on it' -Optional } 'the ticket read' 30
            # Its text and comments lay out in the background.
            Wait-Settled $window 1000
            Save-Window $window $path
        }
        Shot 'project-tools/tickets-work-on-it' {
            param($path)
            Wait-Until { Find-ByText $window 'Work on it' -Optional } 'the ticket read' 30
            Invoke-ByText $window 'Work on it'
            Wait-Until { Find-ByText $window '#142 Grappling hook detaches on slopes' -Optional } 'the new tab' 30
            Wait-Settled $window 1000
            Save-Window $window $path
        }
    } { Set-Content -Encoding utf8 (Join-Path $Projects 'starfall\deventry.local.json') $source }
}

# Sending prompts, which stay in the conversations: each in its own tab.
if (Test-Wanted 'usage/limit', 'conversation/turn-end', 'permissions/permission-card', 'tabs/processes') {
    Use-Deventry @{} {
        Show-Tabs

        # First, as Deventry says "Another tab needs you" over the composer once one does, which a limit shows beside.
        Shot 'usage/limit' {
            param($path)
            Select-Tab 'UI on the Input System'
            Send-Message $window 'LIMIT 30'
            Wait-Until { Find-ByText $window 'Play a game while you wait' -Optional } 'the limit' 30
            Wait-Settled $window
            Save-Elements $window $path ((Find-ByText $window 'LIMIT 30'), (Find-ById $window 'ComposerPanel')) @(6, 40, 12, 4)
        }

        # A turn that changed files ends with the Modified files card and the Turn card under it: an Edit on two files. The
        # Turn card's foot is its Breakdown ›, the only one in the tab: the cards restored with it have none.
        Shot 'conversation/turn-end' {
            param($path)
            Select-Tab 'Grappling hook'
            $source = Join-Path $Projects 'starfall\Source\Starfall'
            Send-Message $window ('EDIT_FILE ' + (Join-Path $source 'Player\StarfallCharacter.h') + ' | ' + (Join-Path $source 'Abilities\GrappleComponent.cpp'))
            Wait-Until { Find-ByPrefix $window 'What this turn changed in' } 'the Modified files card' 30
            Wait-Until { Find-ByPrefix $window '5.2k in' } 'the Turn card' 30
            Wait-Settled $window
            $tiles = Get-Parent (Find-ByPrefix $window 'What this turn changed in')
            Save-Elements $window $path @($tiles, (Find-ByText $window "Breakdown $([char] 0x203A)")) @(19, 36, 12, 8)
        }

        # The card's edge isn't a control's: its text and buttons, with room around them.
        Shot 'permissions/permission-card' {
            param($path)
            Select-Tab 'Gamepad rumble'
            Send-Message $window 'ASK_PERMISSION'
            Wait-Until { Find-ByText $window 'Allow this command?' -Optional } 'the permission card' 30
            Wait-Settled $window
            Save-Elements $window $path ((Find-ByText $window 'Allow this command?'), (Find-ByText $window 'Allow'), (Find-ByPrefix $window 'Deny with a message')) @(19, 32, 19, 10)
        }

        # The process monitor is off by default: turn it on in Settings, then start a process that outlasts the turn.
        Shot 'tabs/processes' {
            param($path)
            Select-Tab 'Inventory loses items on save'
            $settings = Open-Settings
            # Found by search, which scrolls Settings to it on the Tabs page.
            Set-ElementText (Find-ById $settings 'SearchBox') 'process monitor'
            Wait-Until { Find-ByType $settings 'ListItem' 'Show the process monitor' } 'the search result' 10
            Select-ListItem $settings 'Show the process monitor'
            Wait-Settled $settings
            Set-Toggle $settings 'Show the process monitor' $true
            Close-Other $settings
            Send-Message $window 'SPAWN 600'
            Show-ToolWindow 'Processes' 'Processes'
            Wait-Until { Find-ByText $window '--child 600' -Optional } 'the spawned process' 60
            Wait-Settled $window
            Save-Rect $window $path (Get-PanelRect (Find-ByText $window '--child 600') -Below) 0
        }
    }
}

# A timed message (DESIGN.md §18, "Timed messages"), made as starfall's group menu makes one: Settings opens on the
# editor, with the group's folder in it. Then the header's menu, whose Timed messages lists it.
if (Test-Wanted 'away/timed-messages', 'away/timed-messages-menu') {
    Use-Deventry @{} {
        Shot 'away/timed-messages' {
            param($path)
            Send-RightClick (Find-ByText $window 'starfall')
            $menu = Get-OtherWindow $deventry $window "the group's menu"
            Send-Click (Find-ByText $menu "Add a timed message$([char] 0x2026)")
            $settings = Get-OtherWindow $deventry $window 'the Settings window' -size 920, 720
            Wait-Until { Find-ByText $settings 'New timed message' -Optional } 'the editor' 20
            Set-ElementText (Find-ByType $settings 'Edit' 'Name') 'Morning triage'
            Set-ElementText (Find-ByType $settings 'Edit' 'Message') 'Triage the issues filed overnight: label each, and say which need me first.'
            Wait-Settled $settings
            Save-Window $settings $path
            # In view first: the editor is taller than the window, and a click on a button at its bottom edge can miss.
            Show-Element $settings (Find-ByText $settings 'Add')
            Wait-Settled $settings
            Invoke-ByText $settings 'Add'
            Wait-Until { -not (Find-ByText $settings 'New timed message' -Optional) } 'the message added' 20
            Close-Other $settings
        }

        Shot 'away/timed-messages-menu' {
            param($path)
            $add = "Add a timed message$([char] 0x2026)"
            $menu = Open-Menu $deventry $window (Find-ByText $window 'Menu') 'Timed messages'
            Send-Click (Find-ByText $menu 'Timed messages')
            $under = Get-OtherWindow $deventry $menu 'the timed messages'
            Wait-Until { Find-ByText $under $add -Optional } 'the timed messages in the menu' 20
            Wait-Settled $under
            Save-Window $under $path
            Send-WindowKey $under 'Escape'
            Send-WindowKey $window 'Escape'
        }
    }
}

# Codex (DESIGN.md §18, "Codex, a second agent"), with fake-codex as the demo's Codex: its tab in tidepool's group, with
# Codex's usage in the header and each row's agent's icon, a group's menu opening either agent's tab, and its page in
# Settings.
if (Test-Wanted 'codex/codex-tab', 'codex/new-codex-tab', 'codex/settings-codex') {
    Use-Deventry @{} {
        Shot 'codex/codex-tab' {
            param($path)
            Select-Tab 'Load older inventory saves'
            # Started as it's shown, which reads its conversation back from Codex and its usage into the header.
            Wait-Until { Find-ByText $window "Review the inventory save code for anything that would break a player's older save files." -Optional } 'its conversation' 30
            Wait-Settled $window
            Save-Window $window $path
        }

        Shot 'codex/new-codex-tab' {
            param($path)
            Send-RightClick (Find-ByText $window 'tidepool')
            $menu = Get-OtherWindow $deventry $window "the group's menu"
            Wait-Until { Find-ByText $menu 'New Codex tab here' -Optional } 'New Codex tab here' 20
            Wait-Settled $menu
            Save-Window $menu $path
            Send-WindowKey $menu 'Escape'
        }

        Shot 'codex/settings-codex' {
            param($path)
            $settings = Open-Settings
            Select-Page $settings 'Codex'
            Wait-Until { Find-ByText $settings 'Logged in using ChatGPT' -Optional } "Codex's sign-in" 20
            Wait-Settled $settings
            Save-Window $settings $path
            Close-Other $settings
        }
    }
}

# GitHub Copilot (DESIGN.md §18, "GitHub Copilot CLI, a third agent"), with fake-copilot as the demo's Copilot: its tab in
# orbit-game's group, with its month's premium requests in the header, and its page in Settings.
if (Test-Wanted 'copilot/copilot-tab', 'copilot/settings-copilot') {
    Use-Deventry @{} {
        Shot 'copilot/copilot-tab' {
            param($path)
            Select-Tab 'Slow motion on near misses'
            # Started as it's shown, which replays its conversation from Copilot and reads its premium requests into the header.
            Wait-Until { Find-ByText $window 'Premium requests' -Optional } "Copilot's premium requests" 30
            Wait-Settled $window
            Save-Window $window $path
        }

        Shot 'copilot/settings-copilot' {
            param($path)
            $settings = Open-Settings
            Select-Page $settings 'GitHub Copilot'
            Wait-Until { Find-ByPrefix $settings 'Signed in as orbit-studio' } "Copilot's sign-in" 20
            Wait-Settled $settings
            Save-Window $settings $path
            Close-Other $settings
        }
    }
}

# Google Antigravity (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"), with fake-agy as the demo's Antigravity: its
# tab in starfall's group, its plan's limits in its details, which opening them reads, and its page in Settings.
if (Test-Wanted 'antigravity/antigravity-tab', 'antigravity/limits', 'antigravity/settings-antigravity') {
    Use-Deventry @{} {
        Shot 'antigravity/antigravity-tab' {
            param($path)
            Select-Tab 'Camera shake on hard landings'
            # Started as it's shown, which replays its conversation from Antigravity.
            Wait-Until { Find-ByText $window 'Do that, and give players a way to turn it off.' -Optional } 'its conversation' 30
            Wait-Settled $window
            Save-Window $window $path
        }

        Shot 'antigravity/limits' {
            param($path)
            # While its own tab is selected, the header's left side is named as its line is.
            Select-Tab 'Grappling hook'
            Invoke-Element (Find-ByPrefix $window 'Google Antigravity:') "Antigravity's line"
            $details = Get-OtherWindow $deventry $window "Antigravity's details"
            Wait-Until { Find-ByText $details 'Claude/GPT week' -Optional } 'its limits' 20
            Wait-Settled $details
            Save-Window $details $path
            Send-WindowKey $details 'Escape'
        }

        Shot 'antigravity/settings-antigravity' {
            param($path)
            $settings = Open-Settings
            Select-Page $settings 'Google Antigravity'
            Wait-Until { Find-ByPrefix $settings 'Signed in as' } "Antigravity's sign-in" 20
            Wait-Settled $settings
            Save-Window $settings $path
            Close-Other $settings
        }
    }
}

if (Test-Wanted 'tabs/skills', 'tabs/skills-settings', 'tabs/tool-windows') {
    Use-Deventry @{} {
        Shot 'tabs/skills' {
            param($path)
            Show-SidePage 'Load older inventory saves' 'Skills' 'Skills'
            Wait-Until { Find-ByText $window 'Expand check-imports' -Optional } "the session's skills" 20
            Invoke-ByText $window 'Expand check-imports'
            Wait-Until { Find-ByText $window 'Collapse check-imports' -Optional } 'the expanded skill' 20
            Wait-Settled $window
            Save-Rect $window $path (Get-PanelRect (Find-Lowest (Find-ByText $window 'Tool window at the right'))) 0
        }
        Shot 'tabs/skills-settings' {
            param($path)
            Select-Tab 'Grappling hook'
            $settings = Open-Settings
            Select-Page $settings 'Claude Code'
            Wait-Until { Find-ByText $settings 'View skills and plugins' -Optional } 'Skills and plugins' 20
            Show-Element $settings (Find-ByText $settings 'View skills and plugins')
            Invoke-ByText $settings 'View skills and plugins'
            Wait-Until { Find-ByText $settings 'Expand playtest' -Optional } 'the project skill' 20
            # Viewing the list checks the plugin's marketplace, where fake-claude offers a newer level-tools.
            Wait-Until { Find-ByText $settings 'Update available: 1.3.0' -Optional } 'the plugin update check' 20
            $last = Find-ByText $settings 'Uninstall'
            Show-Element $settings $last
            $scroller = Find-ById $settings 'PageScroller'
            Send-ElementCommand 'scroll' $scroller @{ lines = 2 } | Out-Null
            Wait-Settled $settings
            $hint = Find-ByPrefix $settings 'Choose a Claude Code plugin folder'
            Save-Elements $settings $path @((Find-ByText $settings 'Hide skills and plugins'), $hint, $last) @(16, 100, 16, 16)
            Close-Other $settings
        }
        Shot 'tabs/tool-windows' {
            param($path)
            Select-Tab 'Grappling hook'
            # A restored Claude Code tab doesn't have a session to inspect until its first message.
            Send-Message $window 'Check the grappling hook.'
            Wait-Until { Find-ById $window 'tool-Skills' } 'the session on the strip' 30
            Show-ToolWindow 'Files' 'Changed files'
            Show-ToolWindow 'ScratchPad' 'Scratch pad'
            Save-Elements $window $path @((Find-ByText $window 'Tool window at the right'), (Find-ByText $window 'Tool window at the right, below'), (Find-ByText $window 'Tool windows')) @(8, 8, 0, 8)
        }
    } {
        $skill = Join-Path $Projects 'starfall\.claude\skills\playtest'
        New-Item -ItemType Directory -Force $skill | Out-Null
        Set-Content (Join-Path $skill 'SKILL.md') "---`nname: playtest`ndescription: Plan a playtest for the current level.`n---" -Encoding utf8
    }
}

Write-Host "Saved to $Out"
if ($failed) {
    Write-Warning "Not taken: $($failed -join ', ')."
    exit 1
}
