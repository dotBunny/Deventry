# Sourced by the Unix launchers. Hash the checkout and ref together: two worktrees, or two branches in one checkout,
# must not send their launches to one another. The hash is a path component, never the branch name.
set_source_profile() {
    local root="$1" profiles="$2" ref key
    [[ -e "$root/.git" && -z "${DEVENTRY_HOME:-}" && -z "${CLAUDETTE_HOME:-}" ]] || return 0
    ref="$(git -C "$root" rev-parse --symbolic-full-name HEAD)" || return 1
    case "$ref" in refs/heads/main|refs/heads/dev) return 0 ;; esac
    key="$(git -C "$root" rev-parse --show-toplevel --symbolic-full-name HEAD | git -C "$root" hash-object --stdin)" || return 1
    export DEVENTRY_HOME="$profiles/$key"
    printf 'Development profile: %s\n' "$DEVENTRY_HOME"
}
