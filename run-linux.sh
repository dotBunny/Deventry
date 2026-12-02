#!/usr/bin/env bash
# Builds Deventry in Release and starts it (README, "Getting started"). Run it from anywhere. A build that's up to
# date takes a few seconds: only what's changed since the last one is built again. run-windows.bat and run-macos.sh do
# the same on Windows and macOS.
#
# Anything after the script's name goes to Deventry:
#   ./run-linux.sh --folder ~/Projects/game     opens a tab in that folder
#
# It builds with the .NET SDK that global.json names, with the first dotnet that has it: the one in DOTNET_ROOT, the
# one on PATH, then the one in ~/.dotnet. Deventry runs on that dotnet's .NET. The guide's Installing on Linux goes
# through installing it (docs/getting-started/installing-on-linux.md).
#
# The build is a source build: it runs from a copy of itself, so you can build again while it runs, and offers to
# restart into each new build (DESIGN.md §9, "Working on Deventry"). The script returns once the copy has started. If
# Deventry is already running, the launch goes to that one, as starting it a second time does.
set -euo pipefail
root="$(cd "$(dirname "$0")" && pwd)"
project="$root/src/Deventry.App/Deventry.App.csproj"
source "$root/tools/source-profile.sh"
set_source_profile "$root" "${XDG_DATA_HOME:-$HOME/.local/share}/deventry-branches"

# dotnet reads global.json from the folder it runs in, so it runs in the checkout. Deventry starts in the folder this
# was run from, so a relative --folder means what it did there.
in_checkout() { (cd "$root" && "$@"); }

# The first dotnet that has the SDK. found keeps the first that's there, to say what it has if none do.
dotnet=""
found=""
for candidate in ${DOTNET_ROOT:+"$DOTNET_ROOT/dotnet"} "$(command -v dotnet || true)" "$HOME/.dotnet/dotnet"; do
    [ -n "$candidate" ] && [ -x "$candidate" ] || continue
    found="${found:-$candidate}"
    if in_checkout "$candidate" --version >/dev/null 2>&1; then
        dotnet="$candidate"
        break
    fi
done

if [ -z "$dotnet" ]; then
    wanted="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$root/global.json")"
    wanted="${wanted:+the .NET SDK $wanted, which global.json names}"
    wanted="${wanted:-the .NET SDK that global.json names}"
    if [ -n "$found" ]; then
        echo "Deventry builds with $wanted, and $found doesn't have it. It has:" >&2
        "$found" --list-sdks >&2 || true
    else
        echo "Deventry builds with $wanted, and dotnet isn't installed." >&2
    fi
    echo "Your distribution's own .NET is usually an earlier SDK, which global.json doesn't accept. Install this one" >&2
    echo "for you alone, in ~/.dotnet, with Microsoft's install script:" >&2
    echo "  curl -fsSL https://dot.net/v1/dotnet-install.sh | bash -s -- --jsonfile \"$root/global.json\" --install-dir ~/.dotnet" >&2
    echo "Then run this again. https://deventry.app/getting-started/installing-on-linux/ goes through it." >&2
    exit 1
fi

in_checkout "$dotnet" build "$project" -c Release -nologo
# What dotnet run would start: the build's own Deventry.
app="$(in_checkout "$dotnet" msbuild "$project" -nologo -getProperty:RunCommand -p:Configuration=Release)"
if [ ! -x "$app" ]; then
    echo "The build succeeded, but Deventry isn't where it said: $app" >&2
    exit 1
fi

# Deventry's own program looks for .NET in DOTNET_ROOT before the folders it's installed in for every user, so it
# finds this one even when it's only in ~/.dotnet. The dotnet on PATH is often a link to it, so the folder is the one
# its SDKs are in.
version="$(in_checkout "$dotnet" --version)"
sdks="$("$dotnet" --list-sdks | sed -n "s/^$version \[\(.*\)]\$/\1/p")"
if [ -n "$sdks" ] && [ -x "${sdks%/sdk}/dotnet" ]; then
    export DOTNET_ROOT="${sdks%/sdk}"
fi
exec "$app" "$@"
