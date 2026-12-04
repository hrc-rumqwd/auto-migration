#!/usr/bin/env bash
set -euo pipefail

# Initializes `.agents/code-review-profile.md` in a target repository.
# Usage:
#   ./init-review-profile.sh [--target <repo-path>] [--force]

TARGET_REPO="$(pwd)"
FORCE="false"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --target|-t)
      TARGET_REPO="$2"
      shift 2
      ;;
    --force|-f)
      FORCE="true"
      shift
      ;;
    --help|-h)
      echo "Usage: $0 [--target <repo-path>] [--force]"
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 1
      ;;
  esac
done

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SKILL_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
TEMPLATE_PATH="$SKILL_ROOT/references/project-overlay-template.md"

if [[ ! -f "$TEMPLATE_PATH" ]]; then
  echo "Error: Template not found at $TEMPLATE_PATH" >&2
  exit 1
fi

if [[ ! -d "$TARGET_REPO" ]]; then
  echo "Error: Target repository does not exist: $TARGET_REPO" >&2
  exit 1
fi

RESOLVED_TARGET="$(cd "$TARGET_REPO" && pwd)"
PROJECT_NAME="$(basename "$RESOLVED_TARGET")"
AGENTS_DIR="$RESOLVED_TARGET/.agents"
DEST_PATH="$AGENTS_DIR/code-review-profile.md"

if [[ -f "$DEST_PATH" && "$FORCE" != "true" ]]; then
  echo "Error: Profile already exists at '$DEST_PATH'. Re-run with --force to overwrite." >&2
  exit 1
fi

STACKS=()
[[ -f "$RESOLVED_TARGET/package.json" ]] && STACKS+=("Node.js / TypeScript / JavaScript")
if compgen -G "$RESOLVED_TARGET/*.sln" >/dev/null || compgen -G "$RESOLVED_TARGET/*.csproj" >/dev/null; then
  STACKS+=(".NET / C#")
fi
if [[ -f "$RESOLVED_TARGET/pyproject.toml" || -f "$RESOLVED_TARGET/requirements.txt" ]]; then
  STACKS+=("Python")
fi
[[ -f "$RESOLVED_TARGET/go.mod" ]] && STACKS+=("Go")
if [[ -f "$RESOLVED_TARGET/pom.xml" || -f "$RESOLVED_TARGET/build.gradle" || -f "$RESOLVED_TARGET/build.gradle.kts" ]]; then
  STACKS+=("Java / JVM")
fi
[[ -f "$RESOLVED_TARGET/Cargo.toml" ]] && STACKS+=("Rust")
if [[ -f "$RESOLVED_TARGET/Dockerfile" || -f "$RESOLVED_TARGET/docker-compose.yml" || -f "$RESOLVED_TARGET/docker-compose.yaml" ]]; then
  STACKS+=("Docker / Containers")
fi

if [[ ${#STACKS[@]} -gt 0 ]]; then
  STACK_SUMMARY="$(IFS=', '; echo "${STACKS[*]}")"
else
  STACK_SUMMARY="<fill in your primary stack>"
fi

mkdir -p "$AGENTS_DIR"
sed \
  -e "s|<project-name>|${PROJECT_NAME}|g" \
  -e "s|<e.g., TypeScript / React / Node.js / PostgreSQL>|${STACK_SUMMARY}|g" \
  "$TEMPLATE_PATH" > "$DEST_PATH"

echo "Created code review profile: $DEST_PATH"
echo "Detected stack: $STACK_SUMMARY"
