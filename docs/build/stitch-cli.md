# Stitch CLI Usage

## Commands

### Generate a design from a prompt (new project)
```bash
npx -y @google/stitch generate screen --new-project "Title" --prompt "Your design prompt here" --device DESKTOP
```

### Generate in an existing project
```bash
npx -y @google/stitch generate screen --project <id> --prompt "Your design prompt here" --device DESKTOP
```

### Get help
```bash
npx -y @google/stitch --help
```

`--format` accepts `json`, `ndjson`, `table` or `markdown` (not `html`). There are no `--out-dir` or `--screens` options in 0.14.1.

## Environment Variables

- `STITCH_API_KEY` - Required. Your Stitch API key from https://stitch.withgoogle.com

## Output

The CLI outputs generated files to stdout, one per line:
- HTML files (screens)
- Image files (PNG, JPG, WebP)

Example output:
```
screen1.html
screen2.html
hero-image.png
```

## Error Handling

Non-zero exit codes indicate failure. Error details are printed to stderr.

## Timeout

Recommended timeout: 10 minutes (600 seconds) for complex designs.

## Integration Notes

- The API key must be passed via `STITCH_API_KEY` environment variable, never as a command-line argument
- Use `npx -y` to ensure the latest version is used without permanent installation
- The `--out-dir` should be an absolute path or relative to the working directory
- Generated files are relative paths from the output directory
- StitchCliClient usa el flujo Canvas (verificado con una key real el 2026-12-15): `create project --title ... --json` y luego `create message "<prompt>" --wait --project <id> --json`; baja `screens[].htmlCode.downloadUrl` con el header `X-Goog-Api-Key`. `generate screen --new-project` está deshabilitado mientras el experimento canvas esté activo. En Windows node puede terminar con exit != 0 tras imprimir el JSON bueno: se confía en `success`.
