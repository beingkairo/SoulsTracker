# Contributing

Thank you for helping improve SoulsTracker.

## Before opening a pull request

1. Keep changes focused and include tests for changed behavior.
2. Do not commit build output, local databases, Overlay URLs, capabilities, protected state files, save files, game paths, or personal files.
3. Preserve the read-only game-memory boundary: no game memory writes, injection, input automation, save editing, or gameplay automation.
4. Run the project build and test checks before submitting.

## Pull requests

Explain the user-facing change, verification performed, and any limitations. Avoid unrelated formatting or generated-file changes.

## Issues

Use public issues for reproducible bugs and feature requests. Follow [SECURITY.md](SECURITY.md) for security-sensitive reports.

## Release notes

Release notes live in `docs/releases/v<version>.md`. Each note lists current compatible games and major user-facing changes under `## Compatible games` and `## Latest changes`. The release workflow uses the file as the GitHub release description.
