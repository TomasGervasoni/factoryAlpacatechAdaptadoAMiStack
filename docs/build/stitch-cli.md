# Stitch CLI Usage

## Commands

### Generate a design from a prompt
```bash
npx -y @google/stitch generate --prompt "Your design prompt here" --out-dir ./design
```

### Get help
```bash
npx -y @google/stitch --help
```

### Generate with specific options
```bash
npx -y @google/stitch generate \
  --prompt "Create a modern e-commerce product page" \
  --out-dir ./design \
  --format html \
  --screens 3
```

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
